using ECafe.Application.Common.Exceptions;
using ECafe.Application.Common.Pagination;
using ECafe.Application.DTOs.Order;
using ECafe.Application.Repositories.Order;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Domain.Services;
using ECafe.Domain.Policies;

namespace ECafe.Application.Services.Orders;

public static class WorkspaceOrderFilterFactory
{
    public const int MaxPageSize = 50;
    public const int MaxSearchLength = 100;
    public const int MaxPeriodDays = 92;
    public const int DefaultPeriodDays = 30;
    public const string Active = "active";
    public const string Completed = "completed";
    public const string Cancelled = "cancelled";

    /// <summary>Tarixleri restoranin yerli gunleri kimi serh edir; sorgu ve sehife limitlerini SQL-den evvel yoxlayir.</summary>
    public static WorkspaceOrderFilter Create(WorkspaceOrderRequest request, string timeZone, DateTimeOffset now)
    {
        var search = string.IsNullOrWhiteSpace(request.Search) ? null : request.Search.Trim();
        if (request.From.HasValue != request.To.HasValue || search?.Length > MaxSearchLength || request.TableId is <= 0 ||
            request.StatusGroup is not (null or Active or Completed or Cancelled) ||
            request.SourceId.HasValue && !OrderCreationCapabilities.SupportsSource(request.SourceId.Value) ||
            request.StatusId.HasValue && !Enum.GetValues<OrderStatus>().Any(status =>
                StatusIds.Build(StatusType.Order, (int)status) == request.StatusId.Value))
            throw new BadRequestException(ErrorCode.InvalidOrderRequest);
        var today = DateOnly.FromDateTime(RestaurantTimeZoneConverter.ToRestaurantLocalTime(now, timeZone).DateTime);
        var to = request.To ?? today;
        var from = request.From ?? to.AddDays(1 - DefaultPeriodDays);
        if (from > to || to.DayNumber - from.DayNumber >= MaxPeriodDays || to == DateOnly.MaxValue)
            throw new BadRequestException(ErrorCode.InvalidOrderRequest);
        try
        {
            return new(RestaurantTimeZoneConverter.GetUtcDayRange(from, timeZone).StartUtc,
                RestaurantTimeZoneConverter.GetUtcDayRange(to, timeZone).EndUtc,
                PaginationFilterNormalizer.NormalizePageNumber(request.PageNumber),
                PaginationFilterNormalizer.NormalizePageSize(request.PageSize, 20, MaxPageSize),
                request.StatusId, request.SourceId, request.TableId, search, request.StatusGroup);
        }
        catch (ArgumentException)
        {
            throw new BadRequestException(ErrorCode.InvalidOrderRequest);
        }
    }
}

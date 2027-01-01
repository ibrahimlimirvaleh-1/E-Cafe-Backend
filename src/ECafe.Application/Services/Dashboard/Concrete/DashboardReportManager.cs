using AutoMapper;
using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.Dashboard;
using ECafe.Application.Mappings;
using ECafe.Application.Repositories.Dashboard;
using ECafe.Application.Services.Dashboard.Abstract;
using ECafe.Application.Services.Packages;
using ECafe.Domain.Enums;
using ECafe.Domain.Constants;
using ECafe.Domain.Exceptions;
using ECafe.Domain.Policies;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;

namespace ECafe.Application.Services.Dashboard.Concrete;

public sealed class DashboardReportManager(IHttpContextAccessor accessor, IMapper mapper, IConfiguration configuration,
    IDashboardRepository accessRepository, IDashboardReportRepository reports, TimeProvider clock, IPackageReportPeriodAccess packagePeriods)
    : BaseManager(accessor, mapper, configuration), IDashboardReportService
{
    /// <summary>Cari rolun canlı icazəsi ilə filtrli hesabat səhifəsini gətirir; bütün yekunları tam filtr üzrə saxlayır.</summary>
    public Task<DashboardReportResponse> GetAsync(RoleCode role, DashboardReportRequest request, CancellationToken cancellationToken)
        => ReadAsync(role, request, false, cancellationToken);

    /// <summary>Eyni səlahiyyət və filtrlərlə məhdud tam ixrac yaradır; cədvəlin yalnız cari səhifəsini tam hesabat kimi təqdim etmir.</summary>
    public async Task<DashboardReportFile> ExportAsync(RoleCode role, DashboardReportRequest request, CancellationToken cancellationToken)
        => DashboardReportCsvMapper.Map(await ReadAsync(role, request, true, cancellationToken),
            includeEffectiveWindow: request.WindowStartUtc.HasValue);

    /// <summary>Seçilmiş hesabatı oxuyur və cavabdan əvvəl canlı restoran təyinatını və sahibkarın paket aralığını yoxlayır.</summary>
    private async Task<DashboardReportResponse> ReadAsync(RoleCode role, DashboardReportRequest request, bool export,
        CancellationToken cancellationToken)
    {
        DashboardScopePolicy.Validate(role, IsCurrentUserSuperAdmin(), request.RestaurantId, request.PageIndex, request.PaymentMode);
        var kind = DashboardReportPolicy.Resolve(role, request.Kind, request.StatusId, request.PaymentEvent);
        var definition = DashboardReportCatalog.Get(kind);
        if (role == RoleCode.SuperAdmin && !request.RestaurantId.HasValue && definition.RequiresFinanceQuery)
            throw new BadRequestException(ErrorCode.RestaurantContextRequired);
        var hasFilters = ValidateFinanceFilters(request, definition);
        ValidateDetailFilters(request, definition);
        var scope = new DashboardScope(GetCurrentUserId(), role, request.RestaurantId, request.PaymentMode == DashboardFilterCodes.PaymentMode.Test);
        var access = await accessRepository.ResolveAccessAsync(scope, cancellationToken)
            ?? throw new ForbiddenException(ErrorCode.AccessDenied);
        var now = clock.GetUtcNow();
        var effectiveHour = request.DayStartHour ?? access.ReportDayStartHour;
        var calendar = SettlementReportPeriodPolicy.Resolve(request.Period, request.From, request.To, access.TimeZone, now, effectiveHour);
        var selection = ResolveWindow(role, request, calendar);
        // Bərpa cavabı ilkin təqvimi saxlayır, hüquq intervalları isə yalnız seçilmiş UTC hədləri ilə kəsişir.
        var requested = selection is null ? calendar : calendar with { StartUtc = selection.StartUtc, EndUtc = selection.EndUtc };
        var period = await packagePeriods.ConstrainAsync(scope, requested, effectiveHour, cancellationToken);
        if (selection is not null)
        {
            if (period.StartUtc != selection.StartUtc || period.EndUtc != selection.EndUtc)
                throw new ForbiddenException(ErrorCode.PackageModuleUnavailable);
            if (!period.IsPackageRestricted)
                period = PackageReportPeriodAccess.Slice(period, effectiveHour, selection);
        }
        scope = scope with { RestrictReportHistoryToPackage = period.IsPackageRestricted };
        // Repository və mapper eyni effektiv saatı alır; client sorğusunun obyektinə mutasiya edilmir.
        request = CopyWithHour(request, effectiveHour);
        var data = definition.RequiresFinanceQuery || hasFilters
            ? await reports.GetFinanceReportAsync(scope, period, kind, request, export, cancellationToken)
            : await reports.GetReportAsync(scope, period, kind, request.StatusId, request.PaymentEvent, request.PageIndex, export, cancellationToken);
        if (await accessRepository.ResolveAccessAsync(scope, cancellationToken) == null)
            throw new ForbiddenException(ErrorCode.AccessDenied);
        var options = await ReadFilterOptionsAsync(scope, definition, cancellationToken);
        if (options != null && await accessRepository.ResolveAccessAsync(scope, cancellationToken) == null)
            throw new ForbiddenException(ErrorCode.AccessDenied);
        if (role == RoleCode.Owner)
        {
            var current = await packagePeriods.ConstrainAsync(scope, requested, effectiveHour, cancellationToken);
            if (period.IsPackageRestricted != current.IsPackageRestricted || period.StartUtc != current.StartUtc || period.EndUtc != current.EndUtc)
                throw new ForbiddenException(ErrorCode.PackageModuleUnavailable);
        }
        return DashboardReportResponseMapper.Map(role, request, period, now.UtcDateTime, kind, data, export,
            hasExplicitWindow: selection is not null) with { FilterOptions = options };
    }

    /// <summary>Dəqiq seçimin yalnız sahibkarın seçdiyi restoran və təsdiqlənmiş təqvim aralığı daxilində olmasını tələb edir.</summary>
    private static DashboardReportWindow? ResolveWindow(RoleCode role, DashboardReportRequest request, DashboardPeriod calendar)
    {
        if (request.WindowStartUtc is null && request.WindowEndUtc is null) return null;
        if (role != RoleCode.Owner || !request.RestaurantId.HasValue ||
            request.WindowStartUtc is not { } start || request.WindowEndUtc is not { } end ||
            start.Offset != TimeSpan.Zero || end.Offset != TimeSpan.Zero ||
            start.Ticks % TimeSpan.TicksPerMicrosecond != 0 || end.Ticks % TimeSpan.TicksPerMicrosecond != 0 ||
            start >= end || start.UtcDateTime < calendar.StartUtc || end.UtcDateTime > calendar.EndUtc)
            throw new BadRequestException(ErrorCode.DashboardFilterInvalid);
        return new(start.UtcDateTime, end.UtcDateTime);
    }

    /// <summary>Maliyyə filtrlərini yoxlayır və verilmiş filtrlərin sorğunu maliyyə repository-sinə yönləndirməsini bildirir.</summary>
    private static bool ValidateFinanceFilters(DashboardReportRequest request, DashboardReportDefinition definition)
    {
        var hasReceiptFilters = request.PaymentMethodId.HasValue || request.PaymentRecorderId.HasValue;
        var hasWaiterFilter = request.SalesWaiterId.HasValue;
        if (!DashboardReceiptFilterPolicy.AllowsPaymentMethod(request.PaymentMethodId) ||
            request.SalesWaiterId is <= 0 || request.PaymentRecorderId is <= 0 ||
            hasReceiptFilters && !definition.SupportsReceiptFilters ||
            hasWaiterFilter && !definition.SupportsWaiterFilter ||
            definition.RequiresRealPayments && request.PaymentMode != DashboardFilterCodes.PaymentMode.Real)
            throw new BadRequestException(ErrorCode.DashboardFilterInvalid);
        return hasReceiptFilters || hasWaiterFilter;
    }

    /// <summary>Detalın hansı hesabat növündə istifadə edilə bildiyini və məhsul seçimini ayrıca yoxlayır.</summary>
    private static void ValidateDetailFilters(DashboardReportRequest request, DashboardReportDefinition definition)
    {
        var hasSource = request.DataRestaurantId.HasValue || request.TableSessionId.HasValue || request.OrderId.HasValue;
        if (request.DataRestaurantId is <= 0 || request.TableSessionId is <= 0 || request.OrderId is <= 0 || request.ItemId is <= 0 ||
            hasSource && !definition.SupportsSourceDrilldown || request.ItemId.HasValue && !definition.SupportsItemDrilldown ||
            request.ProductView is not (DashboardFilterCodes.ProductView.Sales or DashboardFilterCodes.ProductView.NeverSold) ||
            definition.Kind != DashboardReportKind.ProductSales && request.ProductView != DashboardFilterCodes.ProductView.Sales)
            throw new BadRequestException(ErrorCode.DashboardFilterInvalid);
    }

    /// <summary>Hesabatın dəstəklədiyi canlı filtr seçimlərini qaytarır; faiz hesabatında yalnız ofisiant seçimi qalır.</summary>
    private async Task<DashboardFinanceFilterOptions?> ReadFilterOptionsAsync(DashboardScope scope, DashboardReportDefinition definition,
        CancellationToken token)
    {
        if (definition.SupportsReceiptFilters) return await reports.GetFinanceFilterOptionsAsync(scope, token);
        return definition.SupportsWaiterFilter ? await reports.GetWaiterCommissionFilterOptionsAsync(scope, token) : null;
    }

    /// <summary>İstifadəçinin tarix filtrini dəyişmədən saxlanmış restoran saatını bu oxuma üçün sabitləşdirir.</summary>
    private static DashboardReportRequest CopyWithHour(DashboardReportRequest request, int hour)
        => new() { RestaurantId = request.RestaurantId, Period = request.Period, From = request.From, To = request.To,
            PageIndex = request.PageIndex, PaymentMode = request.PaymentMode, DayStartHour = hour, Kind = request.Kind,
            StatusId = request.StatusId, PaymentEvent = request.PaymentEvent, PaymentMethodId = request.PaymentMethodId,
            SalesWaiterId = request.SalesWaiterId, PaymentRecorderId = request.PaymentRecorderId, ProductView = request.ProductView,
            TableSessionId = request.TableSessionId, DataRestaurantId = request.DataRestaurantId, OrderId = request.OrderId, ItemId = request.ItemId };
}

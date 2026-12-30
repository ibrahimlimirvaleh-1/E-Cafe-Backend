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
        => DashboardReportCsvMapper.Map(await ReadAsync(role, request, true, cancellationToken));

    /// <summary>İcmalla ortaq rol/tarix siyasətini və bazadakı canlı restoran təyinatını yoxlayıb yalnız seçilmiş hesabatı yükləyir.</summary>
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
        var period = SettlementReportPeriodPolicy.Resolve(request.Period, request.From, request.To, access.TimeZone, now, effectiveHour);
        period = await packagePeriods.ConstrainAsync(scope, period, effectiveHour, cancellationToken);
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
        return DashboardReportResponseMapper.Map(role, request, period, now.UtcDateTime, kind, data, export) with { FilterOptions = options };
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

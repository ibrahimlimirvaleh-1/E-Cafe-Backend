using AutoMapper;
using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.Dashboard;
using ECafe.Application.Mappings;
using ECafe.Application.Repositories.Dashboard;
using ECafe.Application.Services.Dashboard.Abstract;
using ECafe.Domain.Enums;
using ECafe.Domain.Constants;
using ECafe.Domain.Exceptions;
using ECafe.Domain.Policies;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;

namespace ECafe.Application.Services.Dashboard.Concrete;

public sealed class DashboardReportManager(IHttpContextAccessor accessor, IMapper mapper, IConfiguration configuration,
    IDashboardRepository accessRepository, IDashboardReportRepository reports, TimeProvider clock)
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
        if (role == RoleCode.SuperAdmin && !request.RestaurantId.HasValue &&
            kind is DashboardReportKind.Sales or DashboardReportKind.Purchases or DashboardReportKind.Production or DashboardReportKind.ProductSales)
            throw new BadRequestException(ErrorCode.RestaurantContextRequired);
        var hasFilters = request.PaymentMethodId.HasValue || request.SalesWaiterId.HasValue || request.PaymentRecorderId.HasValue;
        if (request.PaymentMethodId is not (null or 4001 or 4002 or 4003 or 4004) ||
            request.SalesWaiterId is <= 0 || request.PaymentRecorderId is <= 0 ||
            hasFilters && kind is not (DashboardReportKind.Sales or DashboardReportKind.Payments) ||
            request.ProductView is not (DashboardFilterCodes.ProductView.Sales or DashboardFilterCodes.ProductView.NeverSold) ||
            kind != DashboardReportKind.ProductSales && request.ProductView != DashboardFilterCodes.ProductView.Sales)
            throw new BadRequestException(ErrorCode.DashboardFilterInvalid);
        var scope = new DashboardScope(GetCurrentUserId(), role, request.RestaurantId, request.PaymentMode == DashboardFilterCodes.PaymentMode.Test);
        var access = await accessRepository.ResolveAccessAsync(scope, cancellationToken)
            ?? throw new ForbiddenException(ErrorCode.AccessDenied);
        var now = clock.GetUtcNow();
        var extended = kind is DashboardReportKind.Sales or DashboardReportKind.Purchases or DashboardReportKind.Production or DashboardReportKind.ProductSales;
        var period = extended || kind == DashboardReportKind.Payments
            ? SettlementReportPeriodPolicy.Resolve(request.Period, request.From, request.To, access.TimeZone, now, request.DayStartHour)
            : DashboardReportPeriodPolicy.Resolve(request.Period, request.From, request.To, access.TimeZone, now, request.DayStartHour);
        var data = extended || hasFilters
            ? await reports.GetFinanceReportAsync(scope, period, kind, request, export, cancellationToken)
            : await reports.GetReportAsync(scope, period, kind, request.StatusId, request.PaymentEvent, request.PageIndex, export, cancellationToken);
        if ((extended || hasFilters) && await accessRepository.ResolveAccessAsync(scope, cancellationToken) == null)
            throw new ForbiddenException(ErrorCode.AccessDenied);
        var options = kind is DashboardReportKind.Sales or DashboardReportKind.Payments
            ? await reports.GetFinanceFilterOptionsAsync(scope, cancellationToken) : null;
        if (options != null && await accessRepository.ResolveAccessAsync(scope, cancellationToken) == null)
            throw new ForbiddenException(ErrorCode.AccessDenied);
        return DashboardReportResponseMapper.Map(role, request, period, now.UtcDateTime, kind, data, export) with { FilterOptions = options };
    }
}

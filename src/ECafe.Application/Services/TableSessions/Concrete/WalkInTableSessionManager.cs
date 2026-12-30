using System.Data;
using AutoMapper;
using ECafe.Application.Common.Audit;
using ECafe.Application.Common.Exceptions;
using ECafe.Application.Common.Pagination;
using ECafe.Application.DTOs.TableSession;
using ECafe.Application.Repositories.Restaurant;
using ECafe.Application.Repositories.Table;
using ECafe.Application.Repositories.TableSession;
using ECafe.Application.Repositories.UserRestaurant;
using ECafe.Application.Repository;
using ECafe.Application.Services.AuditLog.Abstract;
using ECafe.Application.Services.Packages;
using ECafe.Application.Services.TableSessions.Abstract;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Domain.Policies;
using ECafe.Shared.DTOs;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace ECafe.Application.Services.TableSessions.Concrete;

public sealed class WalkInTableSessionManager(IHttpContextAccessor accessor, IMapper mapper, IConfiguration configuration,
    IRestaurantRepository restaurants, ITableRepository tables, ITableSessionRepository sessions,
    IUserRestaurantRepository assignments, IApplicationDbTransactionFactory transactions, IAuditLogService audit, TimeProvider clock,
    RestaurantPackageAccess packageAccess)
    : BaseManager(accessor, mapper, configuration), IWalkInTableSessionService
{
    public async Task<PaginatedList<WalkInTableOptionResponse>> GetTablesAsync(int restaurantId, int peopleCount,
        PaginationFilter pagination, CancellationToken cancellationToken = default)
    {
        await RequireStaffAsync(restaurantId, true);
        ValidatePeopleCount(peopleCount);
        await RequireRestaurantAsync(restaurantId, cancellationToken);
        await packageAccess.RequireOrdersAsync(restaurantId, cancellationToken);
        return await tables.GetWalkInTablesAsync(restaurantId, peopleCount, Now(),
            PaginationFilterNormalizer.Normalize(pagination), cancellationToken: cancellationToken);
    }

    /// <summary>Cədvəl və masa kilidlərində şərtləri təkrar yoxlayır; sessiyanı bir dəfə saxlayır və opsional bildirmə xanasının faktiki dəyərini auditə yazır.</summary>
    public async Task<WaiterTableSessionResponse> OpenAsync(int restaurantId, OpenWalkInTableSessionRequest request,
        CancellationToken cancellationToken = default)
    {
        await RequireStaffAsync(restaurantId, true);
        if (request == null || request.RequestId == Guid.Empty || request.TableId <= 0 || request.ExpectedMustVacateAt == default)
            throw new BadRequestException(ErrorCode.WalkInRequestInvalid);
        ValidatePeopleCount(request.PeopleCount);
        await using var transaction = await transactions.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        await restaurants.AcquireScheduleLockAsync(restaurantId, cancellationToken);
        await tables.AcquireReservationLockAsync(restaurantId, request.TableId, cancellationToken);
        await RequireStaffAsync(restaurantId, true);
        var existing = await sessions.QueryTracked(row => row.RestaurantId == restaurantId && row.OpeningRequestId == request.RequestId)
            .IgnoreQueryFilters().Include(row => row.Table).Include(row => row.Restaurant).ThenInclude(row => row.WorkingHours)
            .SingleOrDefaultAsync(cancellationToken);
        if (existing != null)
        {
            if (existing.IsDeleted || existing.ReservationId.HasValue || existing.WaiterUserId != GetCurrentUserId() ||
                existing.TableId != request.TableId || existing.PeopleCount != request.PeopleCount ||
                existing.MustVacateAt != request.ExpectedMustVacateAt.UtcDateTime)
                throw new BusinessRuleException(ErrorCode.WalkInRequestConflict);
            await transaction.CommitAsync(cancellationToken);
            return TableSessionViewMapper.Map(existing, Now());
        }
        await RequireRestaurantAsync(restaurantId, cancellationToken);
        await packageAccess.RequireOrdersAsync(restaurantId, cancellationToken);
        var now = Now();
        var options = await tables.GetWalkInTablesAsync(restaurantId, request.PeopleCount, now,
            new PaginationFilter { PageNumber = 1, PageSize = 1 }, request.TableId, cancellationToken);
        var option = options.Items.SingleOrDefault() ?? throw new BusinessRuleException(ErrorCode.TableAlreadyReserved);
        if (option.MustVacateAt.UtcDateTime != request.ExpectedMustVacateAt.UtcDateTime)
            throw new BusinessRuleException(ErrorCode.WalkInTermsChanged);
        var session = new TableSession
        {
            RestaurantId = restaurantId, TableId = request.TableId, WaiterUserId = GetCurrentUserId(),
            OpeningRequestId = request.RequestId, PeopleCount = request.PeopleCount, MustVacateAt = option.MustVacateAt.UtcDateTime,
            StatusId = StatusIds.TableSession(TableSessionStatus.Open), OpenedAt = now
        };
        await sessions.Add(session);
        await sessions.SaveChangesAsync();
        await audit.RecordRestaurantActionAsync(restaurantId, AuditActions.WalkInTableOpened,
            new { tableSessionId = session.Id, session.TableId, session.PeopleCount, session.MustVacateAt, customerConsent = request.CustomerConsent }, AuditEntityTypes.TableSession, session.Id);
        await transaction.CommitAsync(cancellationToken);
        return await sessions.GetOpenByIdForWaiterAsync(restaurantId, GetCurrentUserId(), session.Id, cancellationToken)
            ?? throw new NotFoundException(ErrorCode.TableSessionNotFound);
    }

    /// <summary>Yalnız rezervasiyasız sessiyanı öz ofisiantı və ya rəhbərlik bağlayır; xidmət və ödəniş bütövlüyü mövcud hesab siyasəti ilə eyni masa kilidində yoxlanılır.</summary>
    public async Task<WaiterTableSessionResponse> CompleteAsync(int restaurantId, int tableSessionId, CancellationToken cancellationToken = default)
    {
        var role = await RequireStaffAsync(restaurantId, false);
        var snapshot = await FindForCompletionAsync(restaurantId, tableSessionId, role, false, cancellationToken);
        await using var transaction = await transactions.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        await tables.AcquireReservationLockAsync(restaurantId, snapshot.TableId, cancellationToken);
        role = await RequireStaffAsync(restaurantId, false);
        var session = await FindForCompletionAsync(restaurantId, tableSessionId, role, true, cancellationToken);
        if (session.TableId != snapshot.TableId) throw new BusinessRuleException(ErrorCode.OrderSessionChanged);
        if (session.StatusId == StatusIds.TableSession(TableSessionStatus.Closed) && session.ClosedAt.HasValue)
        {
            await transaction.CommitAsync(cancellationToken);
            return TableSessionViewMapper.Map(session, Now());
        }
        if (session.StatusId != StatusIds.TableSession(TableSessionStatus.Open) || session.ClosedAt.HasValue)
            throw new BusinessRuleException(ErrorCode.WalkInRequestConflict);
        var bill = await sessions.GetForBillingAsync(session.Id, true, cancellationToken)
            ?? throw new NotFoundException(ErrorCode.TableSessionNotFound);
        var closedAt = Now();
        ServiceCommissionPolicy.AccrueAtClose(bill, closedAt);
        var cancelledTestPaymentIds = TableSessionBillingPolicy.CancelPendingSimulations(bill);
        session.ClosedAt = closedAt;
        session.StatusId = StatusIds.TableSession(TableSessionStatus.Closed);
        await sessions.SaveChangesAsync();
        await audit.RecordRestaurantActionAsync(restaurantId, AuditActions.WalkInTableCompleted,
            new { tableSessionId, session.TableId, session.ClosedAt, cancelledTestPaymentIds }, AuditEntityTypes.TableSession, session.Id);
        await transaction.CommitAsync(cancellationToken);
        return TableSessionViewMapper.Map(session, session.ClosedAt.Value);
    }

    /// <summary>Başqa restoran/ofisiant və rezervasiyalı sessiyanı eyni 404 ilə gizlədir; izlənən sessiya yalnız masa kilidindən sonra oxunur.</summary>
    private Task<TableSession?> CompletionQueryAsync(int restaurantId, int id, RoleCode role, bool tracked, CancellationToken token)
    {
        var query = tracked ? sessions.QueryTracked() : sessions.Query();
        return query.Where(row => row.Id == id && row.RestaurantId == restaurantId && row.ReservationId == null &&
                row.Table.RestaurantId == restaurantId && (role != RoleCode.Waiter || row.WaiterUserId == GetCurrentUserId()))
            .Include(row => row.Table).Include(row => row.Restaurant).ThenInclude(row => row.WorkingHours).SingleOrDefaultAsync(token);
    }

    /// <summary>Sessiya ID-sini yoxlayır və səlahiyyətli bağlanış nüsxəsi olmadıqda vahid tapılmadı xətası qaytarır.</summary>
    private async Task<TableSession> FindForCompletionAsync(int restaurantId, int id, RoleCode role, bool tracked, CancellationToken token)
        => id <= 0 ? throw new BadRequestException(ErrorCode.InvalidTableSessionId) :
            await CompletionQueryAsync(restaurantId, id, role, tracked, token) ?? throw new NotFoundException(ErrorCode.TableSessionNotFound);

    /// <summary>Token restoranını və bazadakı aktiv istifadəçi/profil rolunu yoxlayır; açılma yalnız ofisiant, bağlanma isə rəhbərlik üçün də mümkündür.</summary>
    private async Task<RoleCode> RequireStaffAsync(int restaurantId, bool waiterOnly)
    {
        if (restaurantId <= 0) throw new BadRequestException(ErrorCode.InvalidRestaurantId);
        EnsureCurrentUserCanAccessRestaurant(restaurantId);
        var role = (RoleCode?)await assignments.GetActiveRoleIdAsync(GetCurrentUserId(), restaurantId);
        if (role != RoleCode.Waiter && (waiterOnly || role is not (RoleCode.Manager or RoleCode.Owner)))
            throw new ForbiddenException(ErrorCode.RestaurantServiceActionForbidden);
        return role!.Value;
    }

    /// <summary>Yeni gəliş üçün restoranın aktivliyini və qüvvədə olan müqaviləsini serverdə təsdiqləyir.</summary>
    private async Task RequireRestaurantAsync(int restaurantId, CancellationToken token)
    {
        if (!await restaurants.Query(row => row.Id == restaurantId && row.IsActive).AnyAsync(token))
            throw new NotFoundException(ErrorCode.RestaurantNotFound);
        if (!await restaurants.HasRestaurantActiveContractAsync(restaurantId))
            throw new BusinessRuleException(ErrorCode.RestaurantActiveContractRequired);
    }

    /// <summary>Qonaq sayını rezervasiya ilə eyni qəbul edilən aralıqda saxlayır; masa tutumu ayrıca bazada süzülür.</summary>
    private static void ValidatePeopleCount(int count)
    {
        if (count is < 1 or > 100) throw new BadRequestException(ErrorCode.WalkInRequestInvalid);
    }

    /// <summary>Açılma və bağlanma vaxtını PostgreSQL mikrosaniyə dəqiqliyində UTC-yə sabitləyir.</summary>
    private DateTime Now()
    {
        var now = clock.GetUtcNow().UtcDateTime;
        return new DateTime(now.Ticks - now.Ticks % TimeSpan.TicksPerMicrosecond, DateTimeKind.Utc);
    }
}

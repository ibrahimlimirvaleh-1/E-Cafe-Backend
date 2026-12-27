using System.Data;
using System.Text.Json;
using AutoMapper;
using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.Payment;
using ECafe.Application.Repositories.Table;
using ECafe.Application.Repositories.TableSession;
using ECafe.Application.Repositories.User;
using ECafe.Application.Repositories.UserRestaurant;
using ECafe.Application.Repositories.UserRefreshToken;
using ECafe.Application.Repository;
using ECafe.Application.Services.AuditLog.Abstract;
using ECafe.Application.Services.Payments.Abstract;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Domain.Policies;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using StatusType = ECafe.Domain.Enums.StatusType;

namespace ECafe.Application.Services.Payments.Concrete;

public sealed partial class ManualSettlementManager(IHttpContextAccessor http, IMapper mapper, IConfiguration config,
    ITableSessionRepository tableSessions, IBaseRepository<Payment> payments,
    IBaseRepository<ManualSettlementOperation> operations, ITableRepository tables,
    IUserRepository users, IUserRestaurantRepository assignments, IUserRefreshTokenRepository authSessions,
    IBaseRepository<RolePermission> permissions, IApplicationDbTransactionFactory transactions,
    TimeProvider clock, IAuditLogService audit) : BaseManager(http, mapper, config), IManualSettlementService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Məsul ofisiant və öz menecerinə dəqiq qalıq və faktiki saxlanmış fiziki ödənişləri qaytarır.</summary>
    public async Task<ManualPaymentContext> ContextAsync(int tableSessionId, CancellationToken token)
    {
        var session = await FindAsync(tableSessionId, false, token);
        await RequireAccessAsync(session, token);
        var bill = TableSessionBillingPolicy.Calculate(session);
        var rows = session.Payments.Where(payment => !payment.IsDeleted && ManualPaymentPolicy.IsRecorded(payment))
            .OrderByDescending(payment => payment.PaidAt).ThenByDescending(payment => payment.Id)
            .Select(payment => new ManualPaymentRow(payment.Id,
                payment.PaymentMethodId == ManualPaymentPolicy.CashMethodId ? "cash" : "card",
                ManualPaymentPolicy.Format(payment.Amount), payment.CashReceivedAmount is { } cash ? ManualPaymentPolicy.Format(cash) : null,
                ManualPaymentPolicy.Format((payment.CashReceivedAmount ?? payment.Amount) - payment.Amount),
                payment.CreatedByUserId!.Value, payment.PaidAt!.Value)).ToArray();
        await RequireAccessAsync(session, token);
        return new(session.RestaurantId, session.Id, TableSessionBillingPolicy.Currency, bill.Fingerprint,
            ManualPaymentPolicy.Format(bill.TotalAmount), ManualPaymentPolicy.Format(bill.DepositCreditAmount),
            ManualPaymentPolicy.Format(bill.PaidAmount), ManualPaymentPolicy.Format(bill.RemainingAmount),
            bill.IsOpen && !bill.HasUnservedOrders && !bill.HasBlockingSettlementPayment && !bill.RequiresReview && bill.RemainingAmount > 0 &&
                !ManualPaymentPolicy.HasTestFunds(session, bill.DepositCreditAmount), rows);
    }

    /// <summary>İstifadəçi-sonra-masa kilidində təsdiqlənmiş hissələri, audit və eyni UUID nəticəsini atomik saxlayır.</summary>
    public async Task<ManualPaymentReceipt> RecordAsync(int tableSessionId, RecordManualPaymentRequest request, CancellationToken token)
    {
        if (request is null || request.RequestId == Guid.Empty || request.BillFingerprint?.Length != 64)
            throw new BadRequestException(ErrorCode.ManualPaymentInvalid);
        var cash = ManualPaymentPolicy.ParseAmount(request.CashAmount);
        var card = ManualPaymentPolicy.ParseAmount(request.CardAmount);
        var received = request.CashReceivedAmount is null ? (decimal?)null : ManualPaymentPolicy.ParseAmount(request.CashReceivedAmount);
        var remaining = ManualPaymentPolicy.ParseAmount(request.ExpectedRemainingAmount);
        var snapshot = await FindAsync(tableSessionId, false, token);
        await RequireAccessAsync(snapshot, token);
        var body = JsonSerializer.Serialize(request, Json);
        await using var transaction = await transactions.BeginTransactionAsync(IsolationLevel.ReadCommitted, token);
        await authSessions.AcquireUserLockAsync(GetCurrentUserId());
        await tables.AcquireReservationLockAsync(snapshot.RestaurantId, snapshot.TableId, token);
        var session = await FindAsync(tableSessionId, true, token);
        await RequireAccessAsync(session, token);
        if (session.RestaurantId != snapshot.RestaurantId || session.TableId != snapshot.TableId)
            throw new BusinessRuleException(ErrorCode.ManualPaymentChanged);
        var existing = await operations.Query(row => row.ActorUserId == GetCurrentUserId() && row.RequestId == request.RequestId)
            .SingleOrDefaultAsync(token);
        if (existing != null)
        {
            if (existing.TableSessionId != session.Id || existing.RestaurantId != session.RestaurantId ||
                !JsonBodyEquals(existing.Body, body))
                throw new BusinessRuleException(ErrorCode.ManualPaymentRequestConflict);
            await transaction.CommitAsync(token);
            return ReadReceipt(existing);
        }
        var bill = TableSessionBillingPolicy.Calculate(session);
        if (ManualPaymentPolicy.HasTestFunds(session, bill.DepositCreditAmount))
            throw new BusinessRuleException(ErrorCode.SessionBillInvalid);
        ManualPaymentPolicy.Validate(bill, request.BillFingerprint, remaining, cash, card, received, request.CashConfirmed, request.CardConfirmed);
        var cancelledTestPaymentIds = TableSessionBillingPolicy.CancelPendingSimulations(session);
        var now = Now();
        var recorded = new List<Payment>();
        if (cash > 0) recorded.Add(NewPayment(session, request.RequestId, ManualPaymentPolicy.CashMethodId, cash, received, bill.Fingerprint, now));
        if (card > 0) recorded.Add(NewPayment(session, request.RequestId, ManualPaymentPolicy.CardMethodId, card, null, bill.Fingerprint, now));
        await payments.AddRangeAsync(recorded);
        await payments.SaveChangesAsync();
        var receipt = new ManualPaymentReceipt(request.RequestId, session.Id, ManualPaymentPolicy.Format(cash), ManualPaymentPolicy.Format(card),
            received.HasValue ? ManualPaymentPolicy.Format(received.Value) : null, ManualPaymentPolicy.Format((received ?? cash) - cash),
            ManualPaymentPolicy.Format(cash + card), ManualPaymentPolicy.Format(bill.RemainingAmount - cash - card), now, recorded.Select(row => row.Id).ToArray());
        await operations.Add(new ManualSettlementOperation { ActorUserId = GetCurrentUserId(), RequestId = request.RequestId,
            RestaurantId = session.RestaurantId, TableSessionId = session.Id, Body = body,
            Result = JsonSerializer.Serialize(receipt, Json), RecordedAtUtc = now });
        await audit.RecordRestaurantActionAsync(session.RestaurantId, Common.Audit.AuditActions.ManualPaymentRecorded,
            new { tableSessionId, request.RequestId, cashAmount = cash, cardAmount = card, cashReceivedAmount = received,
                paymentIds = receipt.PaymentIds, cancelledTestPaymentIds }, Common.Audit.AuditEntityTypes.TableSession, session.Id);
        await operations.SaveChangesAsync();
        await RequireAccessAsync(session, token);
        await transaction.CommitAsync(token);
        return receipt;
    }

    /// <summary>Naməlum cavabdan sonra yalnız həmin müəllif və cari səlahiyyət daxilində əvvəl tətbiq olunmuş nəticəni oxuyur.</summary>
    public async Task<ManualPaymentReceipt> ByRequestAsync(int tableSessionId, Guid requestId, CancellationToken token)
    {
        if (requestId == Guid.Empty) throw new BadRequestException(ErrorCode.ManualPaymentInvalid);
        var session = await FindAsync(tableSessionId, false, token);
        await RequireAccessAsync(session, token);
        var operation = await operations.Query(row => row.ActorUserId == GetCurrentUserId() && row.RequestId == requestId &&
            row.TableSessionId == tableSessionId && row.RestaurantId == session.RestaurantId).SingleOrDefaultAsync(token)
            ?? throw new NotFoundException(ErrorCode.ManualPaymentRequestNotFound);
        await RequireAccessAsync(session, token);
        return ReadReceipt(operation);
    }

    /// <summary>Qismən əməliyyatın hər uğurlu üsulunu ilkin qiymətlərlə ayrıca, provaydersiz payment kimi qurur.</summary>
    private Payment NewPayment(TableSession session, Guid requestId, int method, decimal amount, decimal? received, string fingerprint, DateTime now)
        => new() { RestaurantId = session.RestaurantId, TableSessionId = session.Id, IsManual = true, ManualRequestId = requestId,
            CreatedByUserId = GetCurrentUserId(), Amount = amount, CashReceivedAmount = received, BillFingerprint = fingerprint,
            CurrencyCode = TableSessionBillingPolicy.Currency, PaymentMethodId = method,
            PaymentStatusId = StatusIds.Build(StatusType.PaymentStatus, (int)PaymentStatus.Paid), PaidAt = now };

    /// <summary>Masa/restoran bağlamasını SQL-də yoxlayıb mövcud hesab projection-unu yükləyir; yad və tapılmayan ID-ni gizlədir.</summary>
    private async Task<TableSession> FindAsync(int id, bool tracked, CancellationToken token)
    {
        if (id <= 0) throw new BadRequestException(ErrorCode.InvalidTableSessionId);
        if (!await tableSessions.Query(row => row.Id == id && row.Table.RestaurantId == row.RestaurantId).AnyAsync(token))
            throw new NotFoundException(ErrorCode.TableSessionNotFound);
        return await tableSessions.GetForBillingAsync(id, tracked, token) ?? throw new NotFoundException(ErrorCode.TableSessionNotFound);
    }

    /// <summary>JSONB sırasından asılı olmadan orijinal UUID-ni tam eyni typed payload-a bağlayır.</summary>
    private static bool JsonBodyEquals(string stored, string body)
        => JsonSerializer.Deserialize<RecordManualPaymentRequest>(stored, Json) == JsonSerializer.Deserialize<RecordManualPaymentRequest>(body, Json);

    /// <summary>Tarixi nəticəni cari borc kimi yenidən hesablamadan saxlanmış qəbzdən oxuyur.</summary>
    private static ManualPaymentReceipt ReadReceipt(ManualSettlementOperation operation)
        => JsonSerializer.Deserialize<ManualPaymentReceipt>(operation.Result, Json)
            ?? throw new BusinessRuleException(ErrorCode.SessionBillInvalid);

    /// <summary>Qəbul və qəbz vaxtını PostgreSQL mikrosaniyə dəqiqliyinə eyniləşdirir ki, readback vaxtı da dəyişməsin.</summary>
    private DateTime Now()
    {
        var now = clock.GetUtcNow().UtcDateTime;
        return new DateTime(now.Ticks - now.Ticks % TimeSpan.TicksPerMicrosecond, DateTimeKind.Utc);
    }
}

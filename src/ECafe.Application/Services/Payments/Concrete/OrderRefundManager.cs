using AutoMapper;
using ECafe.Application.Mappings;
using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.Payment;
using ECafe.Application.Repository;
using ECafe.Application.Repositories.Order;
using ECafe.Application.Repositories.Table;
using ECafe.Application.Repositories.TableSession;
using ECafe.Application.Services.AuditLog.Abstract;
using ECafe.Application.Services.Payments.Abstract;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Domain.Policies;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using StatusType = ECafe.Domain.Enums.StatusType;

namespace ECafe.Application.Services.Payments.Concrete;

public sealed partial class OrderRefundManager(IHttpContextAccessor accessor, IMapper mapper, IConfiguration configuration,
    IWorkspaceOrderRepository orders, ITableSessionRepository sessions, IOrderRefundRepository refunds,
    ITableRepository tables, IApplicationDbTransactionFactory transactions, IOrderRefundGateway gateway,
    PaymentRuntime runtime, TimeProvider clock, IAuditLogService audit)
    : BaseManager(accessor, mapper, configuration), IOrderRefundService
{
    

    public async Task<OrderRefundContextResponse> GetContextAsync(int restaurantId, int orderId, CancellationToken token)
    {
        var scope = await LoadScopeAsync(restaurantId, orderId, token);
        var ledger = await LoadLedgerAsync(scope, token);
        var payments = SourcePayments(scope).Select(payment => OrderRefundMapper.MapPayment(payment, AssessPayment(scope.Order.Id, payment, ledger))).ToList();
        var history = ledger.Where(row => row.OrderId == orderId).OrderByDescending(row => row.Id).Take(50)
            .Select(row => MapOperation(scope, row, ledger)).ToList();
        var canCreate = payments.Any(payment => payment.CanCreate);
        var blocked = canCreate ? null : payments.FirstOrDefault()?.BlockedCode ?? OrderRefundCodes.NoPaidPayment;
        await RequireLiveAccessAsync(scope.Access, token);
        return new(restaurantId, orderId, scope.Session?.Id,
            new(canCreate, true, runtime.SimulationEnabled ? "Simulation" : "Disabled", blocked,
                OrderRefundRequestPolicy.MinimumTextLength, OrderRefundRequestPolicy.MaximumTextLength,
                OrderRefundRequestPolicy.MinimumTextLength, OrderRefundRequestPolicy.MaximumTextLength, ["online"], runtime.SimulationEnabled),
            payments, history);
    }

    public async Task<OrderRefundQuoteResponse> QuoteAsync(int restaurantId, int orderId, OrderRefundQuoteRequest request, CancellationToken token)
    {
        var scope = await LoadScopeAsync(restaurantId, orderId, token);
        var ledger = await LoadLedgerAsync(scope, token);
        var quote = BuildQuote(scope, request, ledger);
        await RequireLiveAccessAsync(scope.Access, token);
        return quote;
    }

    public Task<OrderRefundOperationResponse> GetAsync(int restaurantId, int orderId, int refundId, CancellationToken token)
        => ReadOperationAsync(restaurantId, orderId, refundId, null, token);

    public Task<OrderRefundOperationResponse> GetByRequestAsync(int restaurantId, int orderId, Guid requestId, CancellationToken token)
        => ReadOperationAsync(restaurantId, orderId, null, requestId, token);

    /// <summary>Yalniz canli menecer profili ve secilmis filial ucun sifaris/sessiya aidiyyetini yoxlayir; tarixceye aktiv muqavile serti elave etmir.</summary>
    private async Task<OrderRefundScope> LoadScopeAsync(int restaurantId, int orderId, CancellationToken token)
    {
        if (restaurantId <= 0 || orderId <= 0) throw new BadRequestException(ErrorCode.OrderRefundRequestInvalid);
        EnsureCurrentUserCanAccessRestaurant(restaurantId);
        if (GetCurrentRoleId() != (int)RoleCode.Manager || GetCurrentRoleId(restaurantId) != (int)RoleCode.Manager)
            throw new ForbiddenException(ErrorCode.AccessDenied);
        var access = new WorkspaceOrderScope(GetCurrentUserId(), RoleCode.Manager, restaurantId);
        await RequireLiveAccessAsync(access, token);
        var order = await orders.GetByIdAsync(access, orderId, token) ?? throw new NotFoundException(ErrorCode.OrderNotFound);
        TableSession? session = null;
        if (order.TableSessionId.HasValue)
        {
            session = await sessions.GetForBillingAsync(order.TableSessionId.Value, false, token);
            if (session == null || session.IsDeleted || session.RestaurantId != restaurantId ||
                session.TableId != order.TableId || session.ReservationId != order.ReservationId)
                throw new NotFoundException(ErrorCode.OrderNotFound);
        }
        return new(access, order, session);
    }

    /// <summary>Uzun oxunusdan ve kilid gozlemesinden sonra deaktiv hesab/filial teyinati ile maliyye melumatinin qaytarilmasini dayandirir.</summary>
    private async Task RequireLiveAccessAsync(WorkspaceOrderScope access, CancellationToken token)
    {
        if (await orders.GetTimeZoneAsync(access, token) == null) throw new ForbiddenException(ErrorCode.AccessDenied);
    }

    /// <summary>Soft-delete olunmus refund da maliyye limitinde qalir; butun ilkin odenislerin ledgerini tek sorguda oxuyur.</summary>
    private async Task<List<OrderRefund>> LoadLedgerAsync(OrderRefundScope scope, CancellationToken token)
    {
        if (scope.Session == null) return [];
        var paymentIds = SourcePayments(scope).Select(payment => payment.Id).ToArray();
        return await refunds.GetLedgerAsync(paymentIds, token);
    }

    /// <summary>Depozit ve sifarise birbasa bagli odenisleri yeni masa-hesab refunduna qarisdirmir.</summary>
    private static IEnumerable<Payment> SourcePayments(OrderRefundScope scope)
        => scope.Session?.Payments.Where(payment => !payment.IsDeleted && payment.RestaurantId == scope.Access.RestaurantId &&
            payment.TableSessionId == scope.Session.Id && payment.OrderId == null && payment.ReservationId == null &&
            payment.PaymentStatusId == StatusIds.Build(StatusType.PaymentStatus, (int)PaymentStatus.Paid) && payment.PaidAt.HasValue)
            .OrderByDescending(payment => payment.Id) ?? Enumerable.Empty<Payment>();

    /// <summary>Marshrutdaki sifaris ve filialdan kenar refundun ID/UUID ile oxunmasina icaze vermir.</summary>
    private async Task<OrderRefundOperationResponse> ReadOperationAsync(int restaurantId, int orderId, int? id, Guid? key, CancellationToken token)
    {
        if (id is <= 0 || key == Guid.Empty) throw new BadRequestException(ErrorCode.OrderRefundRequestInvalid);
        var scope = await LoadScopeAsync(restaurantId, orderId, token);
        var ledger = await LoadLedgerAsync(scope, token);
        var row = ledger.SingleOrDefault(row => row.OrderId == orderId && (id.HasValue ? row.Id == id : row.RequestId == key))
            ?? throw new NotFoundException(ErrorCode.OrderRefundNotFound);
        var result = MapOperation(scope, row, ledger);
        await RequireLiveAccessAsync(scope.Access, token);
        return result;
    }

    /// <summary>Ilkin odenisin ozunu deyismeden ugurlu ve rezerv meblegleri ayri projeksiya edir.</summary>
    private OrderRefundOperationResponse MapOperation(OrderRefundScope scope, OrderRefund row, IReadOnlyList<OrderRefund> ledger)
    {
        var payment = SourcePayments(scope).SingleOrDefault(payment => payment.Id == row.SourcePaymentId)
            ?? throw new BusinessRuleException(ErrorCode.OrderRefundUnavailable);
        var balance = OrderRefundPolicy.Balance(payment, ledger);
        return OrderRefundMapper.MapOperation(payment, row, balance,
            OrderRefundPolicy.IsActive(row.State) && runtime.SimulationEnabled && payment.IsTest);
    }

    /// <summary>İcazəsi yoxlanmış axının cari adapter/rejim məlumatını saf uyğunluq policy-sinə ötürür; DTO yaratmır.</summary>
    private OrderRefundPaymentAssessment AssessPayment(int orderId, Payment payment, IReadOnlyList<OrderRefund> ledger)
        => OrderRefundEligibilityPolicy.Assess(orderId, payment, ledger, runtime.SimulationEnabled, gateway.IsTest, gateway.Name);
}

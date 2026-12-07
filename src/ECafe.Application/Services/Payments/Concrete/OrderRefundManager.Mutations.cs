using System.Data;
using ECafe.Application.Common.Audit;
using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.Payment;
using ECafe.Application.Services.Payments.Abstract;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Domain.Policies;

namespace ECafe.Application.Services.Payments.Concrete;

public sealed partial class OrderRefundManager
{
    public async Task<OrderRefundOperationResponse> CreateAsync(int restaurantId, int orderId, CreateOrderRefundRequest request, CancellationToken token)
    {
        request = OrderRefundRequestPolicy.Normalize(request);
        var scope = await LoadScopeAsync(restaurantId, orderId, token);
        var hash = OrderRefundFingerprint.ForRequest(restaurantId, orderId, GetCurrentUserId(), request);
        OrderRefund row;
        Payment payment;
        await using (var transaction = await transactions.BeginTransactionAsync(IsolationLevel.ReadCommitted, token))
        {
            scope = await LockScopeAsync(scope, token);
            var existing = await refunds.FindByRequestAsync(restaurantId, request.RequestId, token);
            var ledger = await LoadLedgerAsync(scope, token);
            if (existing != null)
            {
                await refunds.ReloadAsync(existing, token);
                if (existing.RequestHash != hash || existing.OrderId != orderId || existing.ActorUserId != GetCurrentUserId())
                    throw new BusinessRuleException(ErrorCode.OrderRefundKeyConflict);
                var replay = MapOperation(scope, existing, ledger);
                await transaction.CommitAsync(token);
                return replay;
            }
            var quote = BuildQuote(scope, new(request.SourcePaymentId, request.Items), ledger);
            if (quote.Amount != request.ExpectedAmount || quote.QuoteFingerprint != request.QuoteFingerprint)
                throw new BusinessRuleException(ErrorCode.OrderRefundQuoteChanged);
            payment = SourcePayments(scope).Single(item => item.Id == request.SourcePaymentId);
            row = CreatePendingRefund(scope, payment, request, quote, hash);
            await refunds.Add(row);
            await refunds.SaveRefundChangesAsync();
            await RecordAsync(row, OrderRefundAuditActions.Requested);
            await RequireLiveAccessAsync(scope.Access, token);
            await transaction.CommitAsync(token);
        }
        // Davamli Pending evvel yazilir: cavab itende eyni UUID tapilir, adaptere ikinci submit edilmir.
        var result = await InvokeGatewayAsync(dispatchToken => gateway.SubmitAsync(payment, row, dispatchToken), token);
        using var recovery = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        return await ApplyResultAsync(restaurantId, orderId, row.Id, result, recovery.Token);
    }

    public Task<OrderRefundOperationResponse> RefreshAsync(int restaurantId, int orderId, int refundId, CancellationToken token)
        => ReconcileAsync(restaurantId, orderId, refundId, null, token);

    public Task<OrderRefundOperationResponse> SimulateAsync(int restaurantId, int orderId, int refundId, string status, CancellationToken token)
    {
        var state = status switch
        {
            "pending" => OrderRefundState.Pending,
            "unknown" => OrderRefundState.Unknown,
            "succeeded" => OrderRefundState.Succeeded,
            "failed" => OrderRefundState.Failed,
            _ => throw new BadRequestException(ErrorCode.OrderRefundRequestInvalid)
        };
        return ReconcileAsync(restaurantId, orderId, refundId, state, token);
    }

    /// <summary>Yalniz eyni refundun statusunu yoxlayir; terminal neticeni tekrar submit ve ya ferqli terminal netice ile deyismir.</summary>
    private async Task<OrderRefundOperationResponse> ReconcileAsync(int restaurantId, int orderId, int refundId,
        OrderRefundState? simulated, CancellationToken token)
    {
        var scope = await LoadScopeAsync(restaurantId, orderId, token);
        var ledger = await LoadLedgerAsync(scope, token);
        var row = ledger.SingleOrDefault(row => row.Id == refundId && row.OrderId == orderId)
            ?? throw new NotFoundException(ErrorCode.OrderRefundNotFound);
        var payment = SourcePayments(scope).SingleOrDefault(item => item.Id == row.SourcePaymentId)
            ?? throw new BusinessRuleException(ErrorCode.OrderRefundUnavailable);
        runtime.EnsureSimulation(payment.IsTest && gateway.IsTest && row.IsTest);
        if (payment.ProviderName != gateway.Name) throw new BusinessRuleException(ErrorCode.OrderRefundUnavailable);
        if (!OrderRefundPolicy.IsActive(row.State))
        {
            await RequireLiveAccessAsync(scope.Access, token);
            return MapOperation(scope, row, ledger);
        }
        var result = simulated.HasValue
            ? new OrderRefundGatewayResult(payment.ProviderRef!, row.ProviderReference, row.Amount, row.CurrencyCode, true, simulated.Value)
            : await InvokeGatewayAsync(dispatchToken => gateway.VerifyAsync(payment, row, dispatchToken), token);
        using var recovery = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        return await ApplyResultAsync(restaurantId, orderId, refundId, result, recovery.Token);
    }

    /// <summary>Checkout/sifaris ile ortaq masa kilidini alir ve kilidden sonra canli aidiyyeti yeniden oxuyur.</summary>
    private async Task<OrderRefundScope> LockScopeAsync(OrderRefundScope before, CancellationToken token)
    {
        if (before.Session == null) throw new BusinessRuleException(ErrorCode.OrderRefundUnavailable);
        await tables.AcquireReservationLockAsync(before.Access.RestaurantId, before.Order.TableId, token);
        var after = await LoadScopeAsync(before.Access.RestaurantId, before.Order.Id, token);
        if (after.Session?.Id != before.Session.Id || after.Order.TableId != before.Order.TableId)
            throw new BusinessRuleException(ErrorCode.OrderSessionChanged);
        return after;
    }

    /// <summary>Adapterin mebleg/istinad/rejim neticesini ikinci transactionda yoxlayir; sehv ve namelum netice pulu qaytarilmis saymir.</summary>
    private async Task<OrderRefundOperationResponse> ApplyResultAsync(int restaurantId, int orderId, int refundId,
        OrderRefundGatewayResult? result, CancellationToken token)
    {
        var scope = await LoadScopeAsync(restaurantId, orderId, token);
        await using var transaction = await transactions.BeginTransactionAsync(IsolationLevel.ReadCommitted, token);
        scope = await LockScopeAsync(scope, token);
        var ledger = await LoadLedgerAsync(scope, token);
        var row = await refunds.FindForUpdateAsync(restaurantId, orderId, refundId, token)
            ?? throw new NotFoundException(ErrorCode.OrderRefundNotFound);
        await refunds.ReloadAsync(row, token);
        var index = ledger.FindIndex(item => item.Id == row.Id);
        if (index < 0) throw new NotFoundException(ErrorCode.OrderRefundNotFound);
        ledger[index] = row;
        if (OrderRefundPolicy.IsActive(row.State))
        {
            var payment = SourcePayments(scope).Single(item => item.Id == row.SourcePaymentId);
            var state = ResolveGatewayState(payment, row, result);
            var changed = row.State != state;
            row.State = state;
            row.LastCheckedAt = clock.GetUtcNow().UtcDateTime;
            row.CompletedAt = OrderRefundPolicy.IsActive(state) ? null : row.LastCheckedAt;
            OrderRefundPolicy.Balance(payment, ledger);
            var snapshot = OrderPaymentSnapshotPolicy.Read(payment) ?? throw new BusinessRuleException(ErrorCode.OrderRefundUnavailable);
            OrderRefundPolicy.Lines(payment, snapshot, ledger);
            await refunds.SaveRefundChangesAsync();
            if (changed) await RecordAsync(row, OrderRefundAuditActions.Updated);
        }
        await RequireLiveAccessAsync(scope.Access, token);
        var response = MapOperation(scope, row, ledger);
        await transaction.CommitAsync(token);
        return response;
    }

    /// <summary>Yoxlanmış quote-dan davamlı Pending qeydini qurur; DB-yə yazmır və ilkin ödənişi dəyişmir.</summary>
    private OrderRefund CreatePendingRefund(OrderRefundScope scope, Payment payment, CreateOrderRefundRequest request,
        OrderRefundQuoteResponse quote, string hash)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        return new OrderRefund
        {
            RestaurantId = scope.Access.RestaurantId,
            OrderId = scope.Order.Id,
            TableSessionId = scope.Session!.Id,
            SourcePaymentId = payment.Id,
            ActorUserId = GetCurrentUserId(),
            RequestId = request.RequestId,
            RequestHash = hash,
            QuoteFingerprint = quote.QuoteFingerprint,
            Reason = request.Reason,
            ManagerNote = request.ManagerNote,
            Amount = quote.Amount,
            CurrencyCode = quote.CurrencyCode,
            IsTest = true,
            State = OrderRefundState.Pending,
            RequestedAt = now,
            LastCheckedAt = now,
            ProviderReference = $"sim_order_refund_{scope.Access.RestaurantId}_{payment.Id}_{request.RequestId:N}",
            Lines = quote.Items.Select(item => new OrderRefundLine
            {
                OrderItemId = item.OrderItemId,
                NameSnapshot = item.Name,
                Quantity = item.Quantity,
                Amount = item.Amount
            }).ToList()
        };
    }

    /// <summary>Adapter çağırışının 15 saniyəlik həddini və qeyri-müəyyən nəticəsini bütün refund axınlarında eyni saxlayır.</summary>
    private static async Task<OrderRefundGatewayResult?> InvokeGatewayAsync(
        Func<CancellationToken, Task<OrderRefundGatewayResult>> invoke, CancellationToken token)
    {
        using var dispatch = CancellationTokenSource.CreateLinkedTokenSource(token);
        dispatch.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            return await invoke(dispatch.Token).WaitAsync(dispatch.Token);
        }
        catch (Exception exception) when (exception is HttpRequestException or TimeoutException or OperationCanceledException)
        {
            return null;
        }
    }

    /// <summary>Adapterin məbləğ, istinad və test rejimini doğrulayır; gecikmiş Pending nəticəsi Unknown-u zəiflətmir.</summary>
    private OrderRefundState ResolveGatewayState(Payment payment, OrderRefund row, OrderRefundGatewayResult? result)
    {
        var valid = result != null && result.SourcePaymentReference == payment.ProviderRef &&
            result.RefundReference == row.ProviderReference && result.Amount == row.Amount &&
            result.CurrencyCode == row.CurrencyCode && result.IsTest == row.IsTest && result.IsTest &&
            Enum.IsDefined(result.State) && payment.ProviderName == gateway.Name && gateway.IsTest;
        var state = valid ? result!.State : OrderRefundState.Unknown;
        // Gecikmis Pending cavabi evvelki Unknown-u deqiqlesmis saymir.
        if (row.State == OrderRefundState.Unknown && state == OrderRefundState.Pending) state = OrderRefundState.Unknown;
        return state;
    }

    /// <summary>Auditde yalniz maliyye ID, mebleg ve veziyyet saxlayir; provider sirri, body ve kart melumati yazmir.</summary>
    private Task RecordAsync(OrderRefund row, string action)
        => audit.RecordRestaurantActionAsync(row.RestaurantId, action,
            new { refundId = row.Id, row.OrderId, row.SourcePaymentId, row.Amount, state = row.State.ToString(), row.IsTest },
            OrderRefundAuditActions.EntityType, row.Id);
}

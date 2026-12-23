using ECafe.Application.DTOs.Payment;

namespace ECafe.Application.Services.Payments.Abstract;

public interface IManualSettlementService
{
    Task<ManualPaymentContext> ContextAsync(int tableSessionId, CancellationToken token);
    Task<ManualPaymentReceipt> RecordAsync(int tableSessionId, RecordManualPaymentRequest request, CancellationToken token);
    Task<ManualPaymentReceipt> ByRequestAsync(int tableSessionId, Guid requestId, CancellationToken token);
}

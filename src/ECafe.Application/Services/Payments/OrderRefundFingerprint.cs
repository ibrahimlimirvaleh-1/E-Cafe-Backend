using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ECafe.Application.DTOs.Payment;
using ECafe.Domain.Entities;

namespace ECafe.Application.Services.Payments;

public static class OrderRefundFingerprint
{
    /// <summary>Normallaşdırılmış body-ni actor və marşrutla bağlayır; əvvəlki UUID replay qeydlərinin kanonik formatını saxlayır.</summary>
    public static string ForRequest(int restaurantId, int orderId, int actorUserId, CreateOrderRefundRequest request)
        => Hash(new { restaurantId, orderId, ActorUserId = actorUserId, request.SourcePaymentId,
            request.RequestId, Items = request.Items.OrderBy(item => item.OrderItemId), request.Reason,
            request.ManagerNote, request.ExpectedAmount, request.QuoteFingerprint });

    /// <summary>Ödəniş snapshotu, ledger revisionu və seçilmiş məbləğlər üçün əvvəlki quote formatına uyğun dəyişiklik izi yaradır.</summary>
    public static string ForQuote(int restaurantId, int orderId, Payment payment, IReadOnlyList<OrderRefund> ledger,
        IReadOnlyList<OrderRefundQuoteLine> items)
        => Hash(new { RestaurantId = restaurantId, OrderId = orderId, payment.Id,
            payment.Amount, payment.CurrencyCode, payment.OrderLineSnapshotJson,
            Ledger = ledger.Where(row => row.SourcePaymentId == payment.Id).OrderBy(row => row.Id)
                .Select(row => new { row.Id, row.State, row.Amount }), Items = items });

    /// <summary>Deterministik JSON-un UTF-8 baytlarından SHA256 hesablayır; sorğu məzmununu loga çıxarmır.</summary>
    private static string Hash<T>(T value)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(value))));
}

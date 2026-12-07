using ECafe.Application.DTOs.Payment;
using ECafe.Application.Common.Exceptions;
using ECafe.Domain.Exceptions;

namespace ECafe.Application.Services.Payments;

public static class OrderRefundRequestPolicy
{
    public const int MinimumTextLength = 3;
    public const int MaximumTextLength = 500;

    /// <summary>Unikal musbet setirleri teleb edir; menfi/tekrar say ve hedden boyuk body maliyye hesabina catmir.</summary>
    public static void ValidateItems(IReadOnlyList<OrderRefundItemRequest>? items)
    {
        if (items == null || items.Count is < 1 or > 100 || items.Any(line => line == null || line.OrderItemId <= 0 || line.Quantity <= 0) ||
            items.Select(line => line.OrderItemId).Distinct().Count() != items.Count)
            throw new BadRequestException(ErrorCode.OrderRefundRequestInvalid);
    }

    /// <summary>İdempotent create üçün mətnləri normallaşdırır, UUID, sətir, məbləğ və fingerprint formatını yoxlayır; quote uyğunluğu axında ayrıca yoxlanır.</summary>
    public static CreateOrderRefundRequest Normalize(CreateOrderRefundRequest request)
    {
        ValidateItems(request.Items);
        if (request.RequestId == Guid.Empty || request.SourcePaymentId <= 0 || request.ExpectedAmount <= 0 ||
            decimal.Round(request.ExpectedAmount, 2) != request.ExpectedAmount || request.QuoteFingerprint?.Length != 64 ||
            !request.QuoteFingerprint.All(Uri.IsHexDigit)) throw new BadRequestException(ErrorCode.OrderRefundRequestInvalid);
        return request with
        {
            Reason = NormalizeText(request.Reason),
            ManagerNote = NormalizeText(request.ManagerNote)
        };
    }

    /// <summary>Audit səbəbi və menecer qeydini eyni sərhədlə yoxlayır; şəxsi məlumatı xəta mətninə çıxarmır.</summary>
    private static string NormalizeText(string? text)
    {
        var value = text?.Trim() ?? "";
        if (value.Length is < MinimumTextLength or > MaximumTextLength)
            throw new BadRequestException(ErrorCode.OrderRefundRequestInvalid);
        return value;
    }
}

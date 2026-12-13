using System.Security.Cryptography;
using System.Text.Json;
using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.Reservation.ArrivalOffer;
using ECafe.Application.DTOs.Reservation.Conversion;
using ECafe.Application.Services.Orders;
using ECafe.Domain.Entities;
using ECafe.Domain.Exceptions;

namespace ECafe.Application.Services.Reservation.Concrete;

public static class ReservationOrderConversionPolicy
{
    public const string AlreadyExists = "ConversionAlreadyExists";
    private const decimal MaxStoredAmount = 99999999.99m;

    /// <summary>Client yalniz exact server baseline-i gonderir; qiymet, say ve qeyd burada qebul edilmir.</summary>
    public static string Fingerprint(CreateReservationOrderConversionRequest body)
    {
        if (body is null || body.RequestId == Guid.Empty || body.ExpectedTableSessionId <= 0 || body.ExpectedSelectionRevision <= 0 ||
            body.OfferId <= 0 || body.ExpectedOfferRevision <= 0 || body.ConsentId <= 0)
            throw new BadRequestException(ErrorCode.ConversionRequestInvalid);
        return Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
            { body.ExpectedTableSessionId, body.ExpectedSelectionRevision, body.OfferId, body.ExpectedOfferRevision, body.ConsentId })));
    }

    /// <summary>Movcud ordinary Order saxlama/yaratma limitlerini qorumus accepted seti yoxlayir; pulsuz nonempty seti bos saymir.</summary>
    public static bool CanMaterialize(ReservationProductConsentResponse consent, OrderCreationOptions limits)
        => consent.Items.Count > 0 && consent.Items.Count <= limits.MaxLines &&
           consent.Items.Select(row => row.ItemId).Distinct().Count() == consent.Items.Count &&
           consent.Items.All(row => row.ItemId > 0 && row.Quantity > 0 && row.Quantity <= limits.MaxQuantityPerItem &&
               !string.IsNullOrWhiteSpace(row.Name) && row.Name.Length <= 200 && (row.Note?.Length ?? 0) <= limits.MaxLineNoteLength &&
               row.UnitPrice >= 0 && row.UnitPrice <= MaxStoredAmount && decimal.Round(row.UnitPrice, 2) == row.UnitPrice &&
               row.LineAmount == row.UnitPrice * row.Quantity && row.LineAmount <= MaxStoredAmount) &&
           consent.Total == consent.Items.Sum(row => row.LineAmount);

    /// <summary>Cari menyu ile repricing etmeden qebul edilmis B setrini ordinary Order snapshot-una cevirir.</summary>
    public static List<OrderItem> Lines(ReservationProductConsentResponse consent, OrderCreationOptions limits)
    {
        if (!CanMaterialize(consent, limits)) throw new BusinessRuleException(ErrorCode.ConversionUnavailable);
        return consent.Items.Select(row => new OrderItem { ItemId = row.ItemId, NameSnapshot = row.Name, Quantity = row.Quantity,
            UnitPrice = row.UnitPrice, UnitPriceSnapshot = row.UnitPrice, LineTotal = row.LineAmount, Note = row.Note }).ToList();
    }
}

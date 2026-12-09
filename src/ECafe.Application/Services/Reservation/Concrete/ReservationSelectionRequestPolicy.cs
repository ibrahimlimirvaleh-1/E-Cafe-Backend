using System.Security.Cryptography;
using System.Globalization;
using System.Text.Json;
using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.Reservation;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;

namespace ECafe.Application.Services.Reservation.Concrete;

public static class ReservationSelectionRequestPolicy
{
    public const int MaxNoteLength = 500;

    /// <summary>Movcud sifaris setri qeydinin texniki heddini saxlayir; eyni mehsulu iki setre ayirib baseline-den kecmeye qoymur.</summary>
    public static IReadOnlyList<ReservationPreselectionItemRequest> Normalize(IReadOnlyList<ReservationPreselectionItemRequest>? items)
    {
        if (items is null || items.Any(line => line is null || line.ItemId <= 0 || line.Quantity <= 0 || line.Note?.Length > MaxNoteLength) ||
            items.Select(line => line.ItemId).Distinct().Count() != items.Count)
            throw new BadRequestException(ErrorCode.PreselectionRequestInvalid);
        return items.OrderBy(line => line.ItemId).Select(line => line with { Note = string.IsNullOrWhiteSpace(line.Note) ? null : line.Note.Trim() }).ToArray();
    }

    /// <summary>Sira ve JSON field tertibinden asili olmayan eyni niyyeti muqayise edir; hash log ve API-ye cixmir.</summary>
    public static string Fingerprint(long expectedRevision, IReadOnlyList<ReservationPreselectionItemRequest> items)
        => Hash(new { expectedRevision, items });

    /// <summary>Ilkin rezervasiyanin butun tesirli sahelerini UUID-ye baglayir; ferqli rezervasiyani eyni acar ile yaratmir.</summary>
    public static string CreationFingerprint(CreateReservationRequest request)
        => Hash(new { request.TableId, ReservedAt = request.ReservedAt.UtcDateTime, request.PeopleCount,
            Note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim(), request.AcceptsLimitedSeating,
            ExpectedDepositAmount = request.ExpectedDepositAmount?.ToString("G29", CultureInfo.InvariantCulture),
            Items = Normalize(request.PreselectionItems ?? []) });

    /// <summary>Gelis ve movcud rezervasiya statusu esasdir; yeni no-show vaxt qaydasi yaratmir.</summary>
    public static bool IsActive(Domain.Entities.Reservation reservation)
        => reservation.CancelledAt is null && reservation.NoShowAt is null && reservation.RejectedAt is null && reservation.CompletedAt is null &&
          (reservation.StatusId == StatusIds.Reservation(ReservationStatus.PendingPayment) ||
           reservation.StatusId == StatusIds.Reservation(ReservationStatus.Confirmed) ||
           reservation.StatusId == StatusIds.Reservation(ReservationStatus.PaymentSubmitted) ||
           reservation.StatusId == StatusIds.Reservation(ReservationStatus.AwaitingPaymentInstruction));

    /// <summary>Gelisden ve muddeti bitmis movcud hold/deadline-dan sonra save-ni baglayir; depozit qaydasini deyismir.</summary>
    public static bool IsEditable(Domain.Entities.Reservation reservation, DateTime now)
        => IsActive(reservation) && reservation.ArrivedAt is null && reservation.SeatedAt is null &&
           reservation.CancelledAt is null && reservation.NoShowAt is null && reservation.RejectedAt is null &&
           reservation.CompletedAt is null && reservation.NoShowDeadlineAt > now &&
           (reservation.MustVacateAt is null || reservation.MustVacateAt > now) &&
           (reservation.StatusId != StatusIds.Reservation(ReservationStatus.PendingPayment) || reservation.HoldExpiresAt is null || reservation.HoldExpiresAt > now) &&
           (reservation.StatusId != StatusIds.Reservation(ReservationStatus.AwaitingPaymentInstruction) || reservation.RestaurantResponseExpiresAt > now);

    /// <summary>Bagli/readiness bagli ayarda yalniz son saxlanmis sayin azalmasina ve explicit silmeye icaze verir.</summary>
    public static void EnsureReduction(IReadOnlyList<ReservationSelectionLine> baseline, IReadOnlyList<ReservationPreselectionItemRequest> desired)
    {
        var previous = baseline.ToDictionary(line => line.ItemId);
        foreach (var line in desired)
            if (!previous.TryGetValue(line.ItemId, out var old) || line.Quantity > old.Quantity || line.Note != old.Note)
                throw new BusinessRuleException(ErrorCode.PreselectionDisabled);
    }

    /// <summary>Istifadeci metnini loglamadan sabit SHA-256 niyyet izi yaradir.</summary>
    private static string Hash<T>(T value) => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));
}

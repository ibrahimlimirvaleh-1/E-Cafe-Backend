using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.Reservation.ArrivalOffer;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;

namespace ECafe.Application.Services.Reservation.Concrete;

public static class ReservationProductOfferPolicy
{
    public const string Available = "available";
    public const string Unavailable = "unavailable";
    public const string NotOnSale = "notOnSale";

    /// <summary>Altsecimi yalniz serverdeki ID-lerle muqayise ucun sabitlesdirir; client say/qiymet/qeyd qebul etmir.</summary>
    public static int[] Exclusions(CreateReservationProductQuoteRequest request)
    {
        if (request is null || request.RequestId == Guid.Empty || request.ExpectedSelectionRevision <= 0 ||
            request.ExpectedOfferRevision < 0 || request.ExpectedOfferRevision == long.MaxValue || request.ExcludedItemIds is null ||
            request.ExcludedItemIds.Any(id => id <= 0) || request.ExcludedItemIds.Distinct().Count() != request.ExcludedItemIds.Count)
            throw new BadRequestException(ErrorCode.ProductOfferRequestInvalid);
        return request.ExcludedItemIds.Order().ToArray();
    }

    /// <summary>Quote UUID-ni duzelmis secim versiyasi, teklif baseline-i ve cixarilan mehsullara baglayir.</summary>
    public static string QuoteHash(CreateReservationProductQuoteRequest request, int[] exclusions)
        => Hash(new { request.ExpectedSelectionRevision, request.ExpectedOfferRevision, ExcludedItemIds = exclusions });

    /// <summary>Checkbox yerinde staff tesdiqi deyil, musteriye aid konkret teklifin aciq qebulunu teleb edir.</summary>
    public static string ConsentHash(AcceptReservationProductOfferRequest request)
    {
        if (request is null || request.RequestId == Guid.Empty || request.OfferId <= 0 || request.ExpectedOfferRevision <= 0 || !request.Accepted)
            throw new BadRequestException(ErrorCode.ProductOfferRequestInvalid);
        return Hash(new { request.OfferId, request.ExpectedOfferRevision, request.Accepted });
    }

    /// <summary>Gelisden sonra A setirlerini deyismeden cari teklifden yalniz cixarma edir; cixarilani geri elave etmir.</summary>
    public static void EnsureSubset(ReservationSelectionRevision selection, ReservationProductOffer? latest, int[] exclusions)
    {
        var ids = selection.Lines.Select(row => row.ItemId).ToHashSet();
        if (exclusions.Any(id => !ids.Contains(id)) || latest?.Lines.Any(row => row.ExcludedByCustomer &&
                ids.Contains(row.ItemId) && !exclusions.Contains(row.ItemId)) == true)
            throw new BadRequestException(ErrorCode.ProductOfferRequestInvalid);
    }

    /// <summary>Movcud gelis, masa ve sessiya serhedlerini saxlayir; gelmis musteriye yeni no-show deadline tetbiq etmir.</summary>
    public static bool LifecycleOpen(Domain.Entities.Reservation row, DateTime now)
        => row.ArrivedAt.HasValue && row.CancelledAt is null && row.NoShowAt is null && row.RejectedAt is null && row.CompletedAt is null &&
           (row.StatusId == StatusIds.Reservation(ReservationStatus.Confirmed) || row.StatusId == StatusIds.Reservation(ReservationStatus.Seated)) &&
           (row.MustVacateAt is null || row.MustVacateAt > now) && row.Table is { IsActive: true, IsDeleted: false } &&
           row.Table.RestaurantId == row.RestaurantId &&
           (row.StatusId != StatusIds.Reservation(ReservationStatus.Seated) || row.TableSessions.Any(session =>
               !session.IsDeleted && session.ReservationId == row.Id && session.RestaurantId == row.RestaurantId &&
               session.TableId == row.TableId && session.CustomerUserId == row.CustomerUserId && session.ClosedAt is null &&
               session.StatusId == StatusIds.TableSession(TableSessionStatus.Open)));

    /// <summary>Qiymet, movcudluq ve katalogun deyisme izini exact A versiyasina baglayir; geri donen qiymet kohne raziligi diriltmir.</summary>
    public static string TermsHash(long selectionRevision, IEnumerable<ReservationProductOfferLine> lines)
        => Hash(new { SelectionRevision = selectionRevision, Items = lines.OrderBy(row => row.ItemId).Select(row => new
        {
            row.ItemId, row.Name, row.CurrentName, row.Quantity, row.Note,
            InitialUnitPrice = Money(row.InitialUnitPrice), CurrentUnitPrice = row.CurrentUnitPrice.HasValue ? Money(row.CurrentUnitPrice.Value) : null,
            row.Availability, row.ExcludedByCustomer, row.Included, row.CatalogVersion
        }) });

    /// <summary>Hem actual deyerleri, hem EF audit tarixlerini qorumus izi qurur; kataloq redaktesi konservativ yeniden baxisa sebeb ola biler.</summary>
    public static string CatalogVersion(Domain.Entities.Item row)
        => Hash(new { row.Id, row.RestaurantId, row.CategoryId, row.Name, Price = Money(row.BasePrice), row.IsActive,
            row.IsAvailable, row.IsDeleted, row.StatusId, row.CreatedAt, row.UpdatedAt, Category = row.Category is null ? null : new
            { row.Category.Id, row.Category.RestaurantId, row.Category.IsActive, row.Category.IsDeleted, row.Category.CreatedAt, row.Category.UpdatedAt } });

    /// <summary>Decimal miqyasini hash-de biznes ferqi kimi saymir.</summary>
    private static string Money(decimal value) => value.ToString("G29", CultureInfo.InvariantCulture);

    /// <summary>Istifadeci metnini loglamadan sabit niyyet/terms izi yaradir.</summary>
    private static string Hash<T>(T value) => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));
}

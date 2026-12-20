using System.Text.Json;
using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.Feedback;
using ECafe.Application.DTOs.File;
using ECafe.Application.Routes;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Domain.Policies;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;

namespace ECafe.Application.Services.Feedback;

public sealed partial class CustomerFeedbackManager
{
    public async Task<FeedbackCapabilities> CapabilitiesAsync(FeedbackScope scope, CancellationToken token)
    {
        await access.RequireAsync(scope, token);
        return new(scope.Audience, scope.RestaurantId, scope.Audience == CustomerFeedbackPolicy.Customer, true,
            CustomerFeedbackPolicy.MaximumRequestBytes, CustomerFeedbackPolicy.PageSize, await media.PolicyAsync(token));
    }

    public async Task<FeedbackThreadPage> ListAsync(FeedbackScope scope, string? status, bool unreadOnly, string? cursor, CancellationToken token)
    {
        var actor = await access.RequireAsync(scope, token);
        if (!CustomerFeedbackPolicy.ValidStatus(status) || unreadOnly && scope.Audience == CustomerFeedbackPolicy.Oversight) throw Invalid();
        var staff = scope.Audience != CustomerFeedbackPolicy.Customer;
        var oversight = scope.Audience == CustomerFeedbackPolicy.Oversight;
        var query = Scoped(scope, actor).Where(row => status == null || row.Status == status)
            .Select(row => new { Row = row, Unread = oversight ? 0 : row.Entries.Count(entry =>
                entry.Sequence > (row.Reads.Where(read => read.UserId == actor && read.Audience == scope.Audience)
                    .Select(read => (int?)read.LastReadSequence).FirstOrDefault() ?? 0) &&
                (staff ? entry.AuthorKind == CustomerFeedbackPolicy.Customer : entry.AuthorKind != CustomerFeedbackPolicy.Customer)) });
        if (unreadOnly) query = query.Where(row => row.Unread > 0);
        var position = Cursor(cursor);
        if (position != null) query = query.Where(row => row.Row.UpdatedAtUtc < position.UpdatedAtUtc ||
            row.Row.UpdatedAtUtc == position.UpdatedAtUtc && row.Row.Id < position.Id);
        var items = await query.OrderByDescending(row => row.Row.UpdatedAtUtc).ThenByDescending(row => row.Row.Id)
            .Select(value => new FeedbackThreadSummary(value.Row.Id, value.Row.Destination, value.Row.RestaurantId,
                value.Row.Restaurant == null ? null : value.Row.Restaurant.Name, value.Row.Status, value.Row.Version,
                value.Row.LastSequence, value.Row.Entries.OrderByDescending(entry => entry.Sequence).Select(entry =>
                    entry.Body.Substring(0, Math.Min(120, entry.Body.Length))).FirstOrDefault() ?? "",
                Offset(value.Row.UpdatedAtUtc), value.Unread))
            .Take(CustomerFeedbackPolicy.PageSize + 1).ToListAsync(token);
        var more = items.Count > CustomerFeedbackPolicy.PageSize;
        if (more) items.RemoveAt(items.Count - 1);
        return new(items, more, more ? WebEncoders.Base64UrlEncode(JsonSerializer.SerializeToUtf8Bytes(
            new FeedbackListCursor(items[^1].UpdatedAtUtc.UtcDateTime, items[^1].Id))) : null);
    }

    public async Task<FeedbackThreadInfo> GetAsync(FeedbackScope scope, int id, CancellationToken token)
    {
        var actor = await access.RequireAsync(scope, token);
        var row = await RequireThreadAsync(scope, id, actor, false, token);
        var baseline = await reads.Query(value => value.ThreadId == id && value.UserId == actor && value.Audience == scope.Audience)
            .Select(value => (int?)value.LastReadSequence).SingleOrDefaultAsync(token) ?? 0;
        var unread = scope.Audience == CustomerFeedbackPolicy.Oversight ? 0 : await entries.Query(value =>
            value.ThreadId == id && value.Sequence > baseline && (scope.Audience == CustomerFeedbackPolicy.Customer
                ? value.AuthorKind != CustomerFeedbackPolicy.Customer : value.AuthorKind == CustomerFeedbackPolicy.Customer)).CountAsync(token);
        var writable = scope.Audience != CustomerFeedbackPolicy.Oversight && row.Status != CustomerFeedbackPolicy.Resolved;
        return new(row.Id, row.Destination, row.RestaurantId, row.Restaurant?.Name, row.Status, row.Version, row.LastSequence,
            Offset(row.CreatedAtUtc), Offset(row.UpdatedAtUtc), row.ReservationId.HasValue ? "reservation" : row.OrderId.HasValue ? "order" : null,
            row.ReservationId ?? row.OrderId, unread, new(writable, writable && scope.Audience is CustomerFeedbackPolicy.Manager or CustomerFeedbackPolicy.Support,
                scope.Audience == CustomerFeedbackPolicy.Customer && row.Status == CustomerFeedbackPolicy.Resolved, scope.Audience != CustomerFeedbackPolicy.Oversight));
    }

    public async Task<FeedbackEntryPage> EntriesAsync(FeedbackScope scope, int id, int afterSequence, CancellationToken token)
    {
        var actor = await access.RequireAsync(scope, token);
        await RequireThreadAsync(scope, id, actor, false, token);
        if (afterSequence < 0) throw Invalid();
        var rows = await entries.Query(row => row.ThreadId == id && row.Sequence > afterSequence).OrderBy(row => row.Sequence)
            .Take(CustomerFeedbackPolicy.PageSize + 1).ToListAsync(token);
        var more = rows.Count > CustomerFeedbackPolicy.PageSize;
        if (more) rows.RemoveAt(rows.Count - 1);
        return new(rows.Select(row => new FeedbackEntryResponse(row.Id, row.Sequence, row.Kind, row.AuthorKind,
            row.ActorUserId == actor, row.Body, row.ImageFileId.HasValue ? ImageUrl(scope, id, row.Id) : null, Offset(row.CreatedAtUtc))).ToArray(),
            more, more ? rows[^1].Sequence : null);
    }

    public async Task<GetFileResponse> ImageAsync(FeedbackScope scope, int id, int entryId, CancellationToken token)
    {
        var actor = await access.RequireAsync(scope, token);
        await RequireThreadAsync(scope, id, actor, false, token);
        var image = await entries.Query(row => row.ThreadId == id && row.Id == entryId && row.ImageFileId != null)
            .Select(row => row.ImageFileId).SingleOrDefaultAsync(token) ?? throw new NotFoundException(ErrorCode.FeedbackNotFound);
        var result = await media.ReadAsync(image, token);
        await access.RequireAsync(scope, token);
        await RequireThreadAsync(scope, id, actor, false, token);
        if (!await entries.Query(row => row.ThreadId == id && row.Id == entryId && row.ImageFileId == image).AnyAsync(token))
            throw new NotFoundException(ErrorCode.FeedbackNotFound);
        await media.RecheckAsync(image, token);
        return result;
    }

    public async Task<FeedbackRestaurantPage> RestaurantsAsync(string? search, int? afterId, CancellationToken token)
    {
        await access.RequireAsync(new(CustomerFeedbackPolicy.Customer), token);
        if (afterId is <= 0) throw Invalid();
        var query = EligibleRestaurants().Where(row => !afterId.HasValue || row.Id > afterId);
        if (!string.IsNullOrWhiteSpace(search)) query = query.Where(row => row.Name.Contains(search.Trim()));
        var rows = await query.OrderBy(row => row.Id).Select(row => new FeedbackRestaurant(row.Id, row.Name))
            .Take(CustomerFeedbackPolicy.PageSize + 1).ToListAsync(token);
        var more = rows.Count > CustomerFeedbackPolicy.PageSize;
        if (more) rows.RemoveAt(rows.Count - 1);
        return new(rows, more, more ? rows[^1].Id : null);
    }

    public async Task<FeedbackRecordPage> RecordsAsync(string kind, int? restaurantId, int? beforeId, CancellationToken token)
    {
        var actor = await access.RequireAsync(new(CustomerFeedbackPolicy.Customer), token);
        if (kind is not "reservation" and not "order" || restaurantId is <= 0 || beforeId is <= 0) throw Invalid();
        var query = kind == "reservation"
            ? reservations.Query(row => row.CustomerUserId == actor && (!restaurantId.HasValue || row.RestaurantId == restaurantId) &&
                (!beforeId.HasValue || row.Id < beforeId)).Select(row => new { row.Id, row.RestaurantId, Created = row.CreatedAt })
            : OwnOrders(actor).Where(row => (!restaurantId.HasValue || row.RestaurantId == restaurantId) &&
                (!beforeId.HasValue || row.Id < beforeId)).Select(row => new { row.Id, row.RestaurantId, Created = row.OpenedAt });
        var rows = await query.OrderByDescending(row => row.Id).Take(CustomerFeedbackPolicy.PageSize + 1).ToListAsync(token);
        var more = rows.Count > CustomerFeedbackPolicy.PageSize;
        if (more) rows.RemoveAt(rows.Count - 1);
        return new(rows.Select(row => new FeedbackRecord(kind, row.Id, row.RestaurantId, Offset(row.Created))).ToArray(), more, more ? rows[^1].Id : null);
    }

    /// <summary>Yeni restoran təyinatını mövcud ictimai profilin aktiv restoran/müqavilə sərhədindən seçir; tarixçəyə bu filtri tətbiq etmir.</summary>
    private IQueryable<Domain.Entities.Restaurant> EligibleRestaurants()
        => restaurants.Query(row => row.IsActive && row.Contracts.Any(contract => contract.StatusId == StatusIds.Contract(ContractStatus.Active)));

    /// <summary>Opaque kursor yalnız mövcud scope-un sırasını daraldır; access vermir və malformed timestamp/ID-ni qəbul etmir.</summary>
    private static FeedbackListCursor? Cursor(string? cursor)
    {
        if (cursor == null) return null;
        try
        {
            if (cursor.Length > 256) throw Invalid();
            var result = JsonSerializer.Deserialize<FeedbackListCursor>(WebEncoders.Base64UrlDecode(cursor));
            return result is { Id: > 0, UpdatedAtUtc.Kind: DateTimeKind.Utc } ? result : throw Invalid();
        }
        catch (Exception exception) when (exception is FormatException or JsonException or ArgumentException) { throw Invalid(); }
    }

    /// <summary>Yalnız cari authorization səthinə aid image yolu verir; storage URL/tokeni yoxdur.</summary>
    private static string ImageUrl(FeedbackScope scope, int id, int entry)
    {
        var template = scope.Audience switch
        {
            CustomerFeedbackPolicy.Customer => FeedbackRoutes.CustomerImage,
            CustomerFeedbackPolicy.Manager => FeedbackRoutes.ManagerImage.Replace("{restaurantId:int}", scope.RestaurantId!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            CustomerFeedbackPolicy.Support => FeedbackRoutes.SupportImage,
            _ => FeedbackRoutes.OversightImage
        };
        return "/" + template.Replace("{id:int}", id.ToString(System.Globalization.CultureInfo.InvariantCulture))
            .Replace("{entryId:int}", entry.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }
}

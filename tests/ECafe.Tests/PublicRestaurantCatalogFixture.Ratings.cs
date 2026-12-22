using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace ECafe.Tests;

internal sealed partial class PublicRestaurantCatalogFixture
{
    /// <summary>Yalnız sintetik kanonik ziyarət rəylərini qurur; kartın köhnə bal sütunlarını qəsdən yanlış saxlayır.</summary>
    internal async Task SeedRatingsAsync()
    {
        foreach (var id in Enumerable.Range(2001, 7))
            Db.Tables.Add(new Table { Id = 15000 + id, RestaurantId = id, TableNo = 1, Capacity = 2, IsActive = true });
        var sequence = 0;
        AddRating(2001, 4.4m, ++sequence);
        AddRating(2001, 4.6m, ++sequence);
        AddRating(2002, 4.4m, ++sequence);
        for (var i = 0; i < 9; i++) AddRating(2002, 4.5m, ++sequence);
        AddRating(2003, 4m, ++sequence);
        AddRating(2005, 3.9m, ++sequence);
        AddRating(2005, 4m, ++sequence);
        AddRating(2006, 5m, ++sequence);
        AddRating(2007, 5m, ++sequence);
        AddRating(2004, 5m, ++sequence, restricted: true);
        AddRating(2004, 5m, ++sequence, deleted: true);
        AddRating(2004, 5m, ++sequence, authorDeleted: true);
        AddRating(2004, 5m, ++sequence, missingCustomer: true);
        AddRating(2004, 5m, ++sequence, legacy: true);
        var old = await Db.Restaurants.SingleAsync(row => row.Id == 2004);
        old.RatingAverage = 5m;
        old.RatingCount = 500;
        await Db.SaveChangesAsync();
        Db.ChangeTracker.Clear();
    }

    /// <summary>Hər bala ayrıca ziyarət yaradır; gizli, silinmiş və aidiyyətsiz halları eyni görünürlük predicate-i ilə yoxlamağa imkan verir.</summary>
    private void AddRating(int restaurantId, decimal rating, int sequence, bool restricted = false,
        bool deleted = false, bool authorDeleted = false, bool missingCustomer = false, bool legacy = false)
    {
        var user = new User { Id = 14000 + sequence, Name = "Synthetic", Surname = "PRIVATE_SURNAME",
            Email = "catalog-rating-" + sequence + "@example.test", Phone = "rating-" + sequence,
            Password = "synthetic-not-a-real-password", RoleId = 5, IsActive = true, IsDeleted = authorDeleted };
        Db.Users.Add(user);
        ReviewVisitState? visit = null;
        if (!legacy)
        {
            var session = new TableSession { Id = 16000 + sequence, RestaurantId = restaurantId,
                TableId = 15000 + restaurantId, CustomerUserId = missingCustomer ? null : user.Id,
                OpenedAt = Now.UtcDateTime.AddHours(-2), ClosedAt = Now.UtcDateTime.AddHours(-1),
                StatusId = StatusIds.TableSession(TableSessionStatus.Closed) };
            visit = new ReviewVisitState { Id = session.Id, Session = session, Version = 1, IsRestricted = restricted };
        }
        Db.Reviews.Add(new Review { RestaurantId = restaurantId, UserId = user.Id, Rating = rating,
            Comment = "PRIVATE_REVIEW_CONTENT", IsDeleted = deleted, TableSessionId = visit?.Id, VisitState = visit });
    }
}

namespace ECafe.Application.DTOs.RestaurantReviews;

public sealed record ReviewPage<T>(IReadOnlyList<T> Items, int? NextBeforeId);

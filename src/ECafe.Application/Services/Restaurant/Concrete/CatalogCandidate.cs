using ECafe.Domain.Entities;

namespace ECafe.Application.Services.Restaurant.Concrete;

/// <summary>Qlobal filtr üçün şəkil/menyu əvəzinə yalnız zəruri restoran metadatasını daşıyır.</summary>
internal sealed class CatalogCandidate
{
    public int Id { get; init; }
    public string? TimeZone { get; init; }
    public List<RestaurantWorkingHour> WorkingHours { get; init; } = [];
}

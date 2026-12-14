namespace ECafe.Tests;

internal sealed class PublicRestaurantCatalogClock(DateTimeOffset instant) : TimeProvider
{
    /// <summary>Kataloq testlərində bütün restoranlara eyni sabit anı verir; lokal bu gün/gecəyarısı sərhədini təkrarladır.</summary>
    public override DateTimeOffset GetUtcNow() => instant;
}

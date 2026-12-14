namespace ECafe.Application.Services.Restaurant.Concrete;

/// <summary>Kartın məbləğini filtrin istifadə etdiyi eyni effektiv tarixlə birləşdirir.</summary>
internal readonly record struct CatalogDeposit(DateOnly Date, decimal Amount);

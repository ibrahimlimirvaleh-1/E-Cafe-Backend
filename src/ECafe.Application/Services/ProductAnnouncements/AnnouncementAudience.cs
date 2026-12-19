namespace ECafe.Application.Services.ProductAnnouncements;

/// <summary>Elanın göstərilməsi və təsdiqi üçün canlı bazadan yoxlanmış aktor profilini daşıyır.</summary>
internal sealed record AnnouncementAudience(int UserId, int RoleId, int? RestaurantId, string[] Destinations);

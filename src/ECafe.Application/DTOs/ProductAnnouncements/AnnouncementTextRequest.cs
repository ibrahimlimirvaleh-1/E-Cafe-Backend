using System.Text.Json.Serialization;

namespace ECafe.Application.DTOs.ProductAnnouncements;

public sealed record AnnouncementTextRequest(string Language, string Title, string Body)
{
    private string? buttonLabel;
    [JsonIgnore] public bool HasButtonLabel { get; private set; }
    public string? ButtonLabel { get => buttonLabel; init { buttonLabel = value; HasButtonLabel = true; } }
}

using ECafe.Domain.Exceptions;
using ECafe.Application.Common.Exceptions;

namespace ECafe.Domain.Policies;

public static class RestaurantCampaignPolicy
{
    public const int MaximumTitleLength = 120;
    public const int MaximumBodyLength = 600;
    public const int PageSize = 30;

    /// <summary>Mövcud elanların texniki mətn ölçülərini tətbiq edir; boş mətn və idarə simvollarını saxlamır.</summary>
    public static (string Title, string Body) Normalize(string? title, string? body)
    {
        title = title?.Trim();
        body = body?.Trim();
        if (string.IsNullOrWhiteSpace(title) || title.Length > MaximumTitleLength ||
            string.IsNullOrWhiteSpace(body) || body.Length > MaximumBodyLength ||
            title.Any(char.IsControl) || body.Any(c => char.IsControl(c) && c is not '\r' and not '\n' and not '\t'))
            throw new BadRequestException(ErrorCode.CampaignInvalid);
        return (title, body);
    }

    /// <summary>Əlavə dilin boş sahəsini fallback üçün null saxlayır, əsas mətnin eyni ölçü və idarə simvolu hədlərini tətbiq edir.</summary>
    public static (string? Title, string? Body) NormalizeTranslation(string? title, string? body)
    {
        title = string.IsNullOrWhiteSpace(title) ? null : title.Trim();
        body = string.IsNullOrWhiteSpace(body) ? null : body.Trim();
        if (title != null && (title.Length > MaximumTitleLength || title.Any(char.IsControl)) ||
            body != null && (body.Length > MaximumBodyLength || body.Any(c => char.IsControl(c) && c is not '\r' and not '\n' and not '\t')))
            throw new BadRequestException(ErrorCode.CampaignInvalid);
        return (title, body);
    }
}

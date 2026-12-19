using System.Text.RegularExpressions;

namespace ECafe.Domain.Policies;

public static partial class AnnouncementInternalPath
{
    public const int MaximumLength = 2048;

    /// <summary>Admin yolunu eyni sayt daxilində saxlayır; brauzer kimi açıq və kodlaşdırılmış BOM simvolunu da rədd edir.</summary>
    public static bool IsValid(string? value)
    {
        if (string.IsNullOrEmpty(value) || value.Length > MaximumLength || value[0] != '/' || value.StartsWith("//", StringComparison.Ordinal) ||
            value.Any(character => char.IsWhiteSpace(character) || char.IsControl(character) || character is '\\' or '\uFEFF') ||
            InvalidEscape().IsMatch(value)) return false;
        var decoded = Uri.UnescapeDataString(value);
        if (decoded.Any(character => char.IsWhiteSpace(character) || char.IsControl(character) || character is '\\' or '%' or '\uFEFF') ||
            decoded.StartsWith("//", StringComparison.Ordinal) || NestedScheme().IsMatch(decoded)) return false;
        var path = decoded.Split('?', '#')[0];
        if (path.Split('/').Any(segment => segment is "." or "..")) return false;
        return Uri.TryCreate(new Uri("https://ecafe.invalid"), value, out var target) &&
            target.Scheme == "https" && target.Host == "ecafe.invalid" && target.Port == 443 && target.UserInfo.Length == 0;
    }

    /// <summary>Yarımçıq faiz kodlaşdırmasının fərqli URL parserlərində fərqli yozulmasının qarşısını alır.</summary>
    [GeneratedRegex("%(?![0-9a-fA-F]{2})", RegexOptions.CultureInvariant)]
    private static partial Regex InvalidEscape();

    /// <summary>Query və fragment içində xarici ünvan/sxem daşıyan yönləndirmələri bağlayır.</summary>
    [GeneratedRegex("(?:[?&#=])(?:[a-z][a-z0-9+.-]*:|//)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NestedScheme();
}

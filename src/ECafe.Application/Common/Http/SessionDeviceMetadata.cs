using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Microsoft.Net.Http.Headers;

namespace ECafe.Application.Common.Http;

public static partial class SessionDeviceMetadata
{
    private const int MaxUserAgentLength = 500;
    private const int MaxClientHintsLength = 2048;
    private const string ClientHintsHeader = "Sec-CH-UA";
    private const string BraveMarker = " Brave/1";

    /// <summary>Sessiya etiketi ucun Brave brandini saxlayir; bu metadata kimlik ve ya icaze subutu deyil.</summary>
    public static string? Capture(HttpRequest? request)
    {
        if (request == null) return null;
        var userAgent = request.Headers[HeaderNames.UserAgent].ToString();
        var hints = request.Headers[ClientHintsHeader].ToString();
        var appendBrave = !IsBrave(userAgent) && hints.Length <= MaxClientHintsLength && BraveBrand().IsMatch(hints);
        var maxLength = MaxUserAgentLength - (appendBrave ? BraveMarker.Length : 0);
        if (userAgent.Length > maxLength) userAgent = userAgent[..maxLength];
        return appendBrave ? userAgent + BraveMarker : userAgent;
    }

    /// <summary>Yalniz aciq Brave tokenini taniyir; adi Chrome user-agentinden Brave oldugunu texmin etmir.</summary>
    public static bool IsBrave(string? userAgent)
        => !string.IsNullOrWhiteSpace(userAgent) && BraveProduct().IsMatch(userAgent);

    /// <summary>Brand siyahisinda tam Brave adini ve reqemli versiyani secir; oxsar ve yanlis parametrleri qebul etmir.</summary>
    [GeneratedRegex("(?:^|,)[ \\t]*\"Brave\"[ \\t]*;[ \\t]*v[ \\t]*=[ \\t]*\"[0-9]+(?:\\.[0-9]+)*\"[ \\t]*(?:,|$)", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex BraveBrand();

    /// <summary>Saxlanmis Brave markerini ve iOS Brave product tokenini diger brauzer sozlerinden ayirir.</summary>
    [GeneratedRegex("(?:^|[ \\t(])Brave/[0-9]", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex BraveProduct();
}

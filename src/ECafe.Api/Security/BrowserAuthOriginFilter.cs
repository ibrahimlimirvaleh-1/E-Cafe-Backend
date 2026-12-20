using ECafe.Application.Common.Exceptions;
using ECafe.Domain.Exceptions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Net.Http.Headers;

namespace ECafe.Api.Security;

/// <summary>Web auth əməliyyatlarını yalnız serverdə etibarlı sayılmış sayt mənbələrindən qəbul edir.</summary>
public sealed class BrowserAuthOriginFilter(IConfiguration configuration, IWebHostEnvironment environment)
    : IAsyncResourceFilter
{
    public async Task OnResourceExecutionAsync(ResourceExecutingContext context, ResourceExecutionDelegate next)
    {
        var request = context.HttpContext.Request;
        if (HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method)
            || HttpMethods.IsOptions(request.Method) || HttpMethods.IsTrace(request.Method))
        {
            await next();
            return;
        }

        var origin = ReadSourceOrigin(request);
        if (origin is null || !TrustedOrigins().Contains(origin))
            throw new ForbiddenException(ErrorCode.AccessDenied);

        await next();
    }

    /// <summary>Origin varsa yalnız onu yoxlayır; olmadıqda Referer-in origin-ini götürür, hər ikisi yoxdursa icazə vermir.</summary>
    private static string? ReadSourceOrigin(HttpRequest request)
    {
        if (request.Headers.TryGetValue(HeaderNames.Origin, out var origins))
            return origins.Count == 1 ? Normalize(origins[0], allowPath: false) : null;
        if (request.Headers.TryGetValue(HeaderNames.Referer, out var referers))
            return referers.Count == 1 ? Normalize(referers[0], allowPath: true) : null;
        return null;
    }

    /// <summary>Mənbə siyahısını konfiqurasiyadan qurur; sorğunun Host və forwarded başlıqları hüquq yaratmır.</summary>
    private HashSet<string> TrustedOrigins()
    {
        var configured = configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
        var frontend = configuration["Frontend:BaseUrl"];
        var trusted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var candidate in configured.Append(frontend))
        {
            var normalized = Normalize(candidate, allowPath: false);
            if (normalized is not null && (normalized.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                || environment.IsDevelopment() || environment.IsEnvironment("Local")))
                trusted.Add(normalized);
        }
        return trusted;
    }

    /// <summary>Yalnız HTTP(S) origin-in scheme/host/port hissəsini normallaşdırır; null, wildcard, userinfo və qeyri-origin dəyərləri rədd edir.</summary>
    private static string? Normalize(string? value, bool allowPath)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 4096
            || !Uri.TryCreate(value, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp)
            || !string.IsNullOrEmpty(uri.UserInfo) || string.IsNullOrEmpty(uri.Host)
            || uri.Host.Contains('*') || (!allowPath && (uri.AbsolutePath != "/"
                || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment))))
            return null;
        return uri.GetLeftPart(UriPartial.Authority);
    }
}

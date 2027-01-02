using System.Security.Claims;
using System.Net.Mime;
using ECafe.Shared.Security;
using System.Globalization;
using System.Threading.RateLimiting;
using ECafe.Domain.Exceptions;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Net.Http.Headers;

namespace ECafe.Api.Security;

public static class RateLimitingServiceCollectionExtensions
{
    /// <summary>Mövcud sorğu limitlərini qeydiyyata alır; limit cavabını biznes xəta kodunu dəyişmədən seçilmiş dildə qaytarır.</summary>
    public static IServiceCollection AddEcafeRateLimiting(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var publicWindow = configuration.GetValue("RateLimiting:PublicRead:WindowSeconds", 60);
        var aggregatePublicLimit = configuration.GetValue<int?>("RateLimiting:PublicRead:AggregateIpPermitLimit")
            ?? configuration.GetValue("RateLimiting:PublicRead:PermitLimit", 60);
        var concurrentDownloads = configuration.GetValue("RateLimiting:FileDownload:MaxConcurrentRequests", 8);
        var queuedDownloads = configuration.GetValue("RateLimiting:FileDownload:MaxQueuedRequests", 24);
        if (publicWindow <= 0 || aggregatePublicLimit <= 0)
            throw new InvalidOperationException("Public read window and aggregate IP limit must be positive.");
        if (concurrentDownloads is < 1 or > 64 || queuedDownloads is < 0 or > 128)
            throw new InvalidOperationException("File download concurrency must be between 1 and 64 and queue size between 0 and 128.");
        services.AddRateLimiter(options =>
        {
            // İctimai sorğuların ümumi IP büdcəsi saxlanır; ayrıca istifadəçi büdcəsi shared Wi-Fi üçün tənzimlənə bilər.
            options.GlobalLimiter = PartitionedRateLimiter.CreateChained(
                PartitionedRateLimiter.Create<HttpContext, string>(context =>
                {
                    if (GetEndpointPolicy(context) != RateLimitPolicyNames.PublicRead)
                        return RateLimitPartition.GetNoLimiter("not-public");
                    return RateLimitPartition.GetFixedWindowLimiter(GetPartitionKey(context, false), _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = aggregatePublicLimit,
                        Window = TimeSpan.FromSeconds(publicWindow),
                        QueueLimit = 0,
                        AutoReplenishment = true
                    });
                }),
                PartitionedRateLimiter.Create<HttpContext, string>(context =>
                    GetEndpointPolicy(context) == RateLimitPolicyNames.FileDownload ||
                    context.GetEndpoint()?.Metadata.GetMetadata<BufferedFileDownloadAttribute>() is not null
                        ? RateLimitPartition.GetConcurrencyLimiter("buffered-download", _ => new ConcurrencyLimiterOptions
                        {
                            PermitLimit = concurrentDownloads,
                            QueueLimit = queuedDownloads,
                            QueueProcessingOrder = QueueProcessingOrder.OldestFirst
                        })
                        : RateLimitPartition.GetNoLimiter("not-a-download")));
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = async (context, cancellationToken) =>
            {
                context.HttpContext.Response.ContentType = MediaTypeNames.Application.Json;

                TimeSpan? retryAfter = null;
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var metadataRetryAfter))
                    retryAfter = metadataRetryAfter;

                double? retryAfterSeconds = retryAfter.HasValue
                    ? Math.Ceiling(retryAfter.Value.TotalSeconds)
                    : null;

                if (retryAfterSeconds.HasValue)
                    context.HttpContext.Response.Headers[HeaderNames.RetryAfter] =
                        retryAfterSeconds.Value.ToString(CultureInfo.InvariantCulture);

                await context.HttpContext.Response.WriteAsJsonAsync(new
                {
                    statusCode = StatusCodes.Status429TooManyRequests,
                    code = ErrorCode.TooManyRequests.ToString(),
                    message = context.HttpContext.RequestServices.GetRequiredService<IErrorMessageProvider>().GetMessage(ErrorCode.TooManyRequests),
                    traceId = context.HttpContext.TraceIdentifier,
                    retryAfterSeconds,
                    timestamp = DateTime.UtcNow
                }, cancellationToken);
            };

            AddFixedWindowPolicy(
                options,
                configuration,
                RateLimitPolicyNames.AuthLogin,
                "RateLimiting:AuthLogin",
                permitLimit: 5,
                windowSeconds: 60);

            AddFixedWindowPolicy(
                options,
                configuration,
                RateLimitPolicyNames.AuthRefresh,
                "RateLimiting:AuthRefresh",
                permitLimit: 10,
                windowSeconds: 60);

            AddFixedWindowPolicy(
                options,
                configuration,
                RateLimitPolicyNames.AuthPasswordReset,
                "RateLimiting:AuthPasswordReset",
                permitLimit: 3,
                windowSeconds: 300);

            AddFixedWindowPolicy(
                options,
                configuration,
                RateLimitPolicyNames.FileUpload,
                "RateLimiting:FileUpload",
                permitLimit: 20,
                windowSeconds: 300,
                partitionByUserWhenAuthenticated: true);

            AddFixedWindowPolicy(options, configuration, RateLimitPolicyNames.EmailChangeRequest,
                "RateLimiting:EmailChangeRequest", permitLimit: 3, windowSeconds: 900, partitionByUserWhenAuthenticated: true);
            AddFixedWindowPolicy(options, configuration, RateLimitPolicyNames.EmailChangeConfirm,
                "RateLimiting:EmailChangeConfirm", permitLimit: 10, windowSeconds: 300, partitionByUserWhenAuthenticated: true);
            AddFixedWindowPolicy(options, configuration, RateLimitPolicyNames.CustomerAccountDeletion,
                "RateLimiting:CustomerAccountDeletion", permitLimit: 3, windowSeconds: 900, partitionByUserWhenAuthenticated: true);
            AddFixedWindowPolicy(options, configuration, RateLimitPolicyNames.ProductAnnouncements,
                "RateLimiting:ProductAnnouncements", permitLimit: 60, windowSeconds: 60, partitionByUserWhenAuthenticated: true);
            AddFixedWindowPolicy(options, configuration, RateLimitPolicyNames.PaymentMutation,
                "RateLimiting:PaymentMutation", permitLimit: 30, windowSeconds: 60, partitionByUserWhenAuthenticated: true);
            AddFixedWindowPolicy(options, configuration, RateLimitPolicyNames.PaymentRefresh,
                "RateLimiting:PaymentRefresh", permitLimit: 120, windowSeconds: 60, partitionByUserWhenAuthenticated: true);
            AddFixedWindowPolicy(options, configuration, RateLimitPolicyNames.PaymentRead,
                "RateLimiting:PaymentRead", permitLimit: 120, windowSeconds: 60, partitionByUserWhenAuthenticated: true);
            AddFixedWindowPolicy(options, configuration, RateLimitPolicyNames.FeedbackRead,
                "RateLimiting:FeedbackRead", permitLimit: 120, windowSeconds: 60, partitionByUserWhenAuthenticated: true);
            AddFixedWindowPolicy(options, configuration, RateLimitPolicyNames.FeedbackWrite,
                "RateLimiting:FeedbackWrite", permitLimit: 30, windowSeconds: 60, partitionByUserWhenAuthenticated: true);

            AddFixedWindowPolicy(
                options,
                configuration,
                RateLimitPolicyNames.FileDownload,
                "RateLimiting:FileDownload",
                permitLimit: 120,
                windowSeconds: 60);

            AddFixedWindowPolicy(
                options,
                configuration,
                RateLimitPolicyNames.MobileRelease,
                "RateLimiting:MobileRelease",
                permitLimit: 20,
                windowSeconds: 60,
                partitionByUserWhenAuthenticated: true);

            AddFixedWindowPolicy(
                options,
                configuration,
                RateLimitPolicyNames.PublicRead,
                "RateLimiting:PublicRead",
                permitLimit: 60,
                windowSeconds: 60,
                partitionByUserWhenAuthenticated: true);
        });

        return services;
    }

    /// <summary>Seçilmiş kontent və fayl limitlərini sessiyanın DB yoxlamasından qabaq tətbiq edir; giriş və hesablaşma siyasətləri köhnə ardıcıllıqda qalır.</summary>
    public static bool ShouldLimitBeforeSession(HttpContext context) => GetEndpointPolicy(context) is
        RateLimitPolicyNames.PublicRead or RateLimitPolicyNames.FileDownload or RateLimitPolicyNames.FileUpload
        or RateLimitPolicyNames.FeedbackRead or RateLimitPolicyNames.FeedbackWrite or RateLimitPolicyNames.ProductAnnouncements
        or RateLimitPolicyNames.EmailChangeRequest or RateLimitPolicyNames.EmailChangeConfirm
        or RateLimitPolicyNames.CustomerAccountDeletion or RateLimitPolicyNames.MobileRelease;

    /// <summary>Action səviyyəsindəki limit sinif səviyyəsindəki limitdən üstündür; qərar route metadata-sından verilir.</summary>
    private static string? GetEndpointPolicy(HttpContext context) =>
        context.GetEndpoint()?.Metadata.GetOrderedMetadata<EnableRateLimitingAttribute>().LastOrDefault()?.PolicyName;

    /// <summary>Mövcud adlı limit üçün konfiqurasiyadakı büdcəni və eyni partition qaydasını tətbiq edir.</summary>
    private static void AddFixedWindowPolicy(
        RateLimiterOptions options,
        IConfiguration configuration,
        string policyName,
        string configurationPath,
        int permitLimit,
        int windowSeconds,
        bool partitionByUserWhenAuthenticated = false)
    {
        var configuredPermitLimit = configuration.GetValue($"{configurationPath}:PermitLimit", permitLimit);
        var configuredWindowSeconds = configuration.GetValue($"{configurationPath}:WindowSeconds", windowSeconds);
        var configuredQueueLimit = configuration.GetValue($"{configurationPath}:QueueLimit", 0);

        options.AddPolicy(policyName, context =>
            RateLimitPartition.GetFixedWindowLimiter(
                GetPartitionKey(context, partitionByUserWhenAuthenticated),
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = configuredPermitLimit,
                    Window = TimeSpan.FromSeconds(configuredWindowSeconds),
                    QueueLimit = configuredQueueLimit,
                    AutoReplenishment = true
                }));
    }

    /// <summary>Autentifikasiyalı istifadəçi və ya əvvəlki IP qaydası ilə limit partition açarını qurur; limit siyasətini dəyişmir.</summary>
    private static string GetPartitionKey(HttpContext context, bool partitionByUserWhenAuthenticated)
    {
        if (partitionByUserWhenAuthenticated && context.User.Identity?.IsAuthenticated == true)
        {
            var userId = context.User.FindFirstValue(AuthenticationClaimTypes.UserId)
                         ?? context.User.FindFirstValue(ClaimTypes.NameIdentifier);

            if (int.TryParse(userId, out var id) && id > 0)
                return $"user:{userId}";
        }

        var address = context.Connection.RemoteIpAddress;
        if (address?.IsIPv4MappedToIPv6 == true) address = address.MapToIPv4();
        return $"ip:{address?.ToString() ?? "unknown"}";
    }
}

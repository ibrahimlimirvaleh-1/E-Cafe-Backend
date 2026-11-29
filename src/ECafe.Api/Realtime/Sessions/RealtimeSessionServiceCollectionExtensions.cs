using ECafe.Application.Services.Auth.Abstract;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ECafe.Api.Realtime.Sessions;

public static class RealtimeSessionServiceCollectionExtensions
{
    /// <summary>Bağlantı nəzarətini singleton, baza yoxlamasını scoped saxlayır; təhlükəsiz interval və timeout hədlərini yoxlayır.</summary>
    public static IServiceCollection AddRealtimeSessionSecurity(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<RealtimeSessionOptions>().Bind(configuration.GetSection(RealtimeSessionOptions.SectionName))
            .Validate(value => value.IntervalSeconds is >= 1 and <= 30, "Realtime session interval must be between 1 and 30 seconds.")
            .Validate(value => value.QueryTimeoutSeconds is >= 1 and <= 10, "Realtime session timeout must be between 1 and 10 seconds.")
            .ValidateOnStart();
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<RealtimeSessionRegistry>();
        services.AddSingleton<IUserSessionInvalidationObserver>(provider => provider.GetRequiredService<RealtimeSessionRegistry>());
        services.AddHostedService(provider => provider.GetRequiredService<RealtimeSessionRegistry>());
        services.AddSingleton<RealtimeSessionFilter>();
        return services;
    }
}

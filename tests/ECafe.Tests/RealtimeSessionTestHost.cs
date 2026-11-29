using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Security.Claims;
using System.Text;
using ECafe.Api.Realtime;
using ECafe.Api.Realtime.Sessions;
using ECafe.Api.Services.Realtime;
using ECafe.Application.Common.Errors;
using ECafe.Application.Services.Auth.Abstract;
using ECafe.Application.Repositories.User;
using ECafe.Application.Repositories.UserRefreshToken;
using ECafe.Domain.Exceptions;
using ECafe.Infrastructure.Context;
using ECafe.Infrastructure.Redis;
using ECafe.Infrastructure.Repositories.User;
using ECafe.Infrastructure.Repositories.UserRefreshToken;
using ECafe.Infrastructure.Services;
using ECafe.Shared.Security;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace ECafe.Tests;

internal static class RealtimeSessionTestHost
{
    private const string SigningKey = "realtime-session-local-test-only-key-01234567890123456789";

    /// <summary>Həqiqi JWT, Kestrel, limit və sessiya filterləri ilə yalnız loopback test API-si yaradır.</summary>
    public static async Task<WebApplication> StartAsync(Func<ECafeDbContext> contexts, int intervalSeconds = 1,
        IDistributedCache? cache = null, IRealtimeSessionValidator? validator = null, int limit = 5)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
        builder.Logging.ClearProviders();
        builder.WebHost.UseKestrel(options => options.Listen(IPAddress.Loopback, 0));
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["SignalR:ConnectionLimits:MaxConnectionsPerUser"] = limit.ToString(),
            ["SignalR:SessionValidation:IntervalSeconds"] = intervalSeconds.ToString(),
            ["SignalR:SessionValidation:QueryTimeoutSeconds"] = "1"
        });
        builder.Services.AddScoped(_ => contexts());
        builder.Services.AddScoped<IRealtimeSessionValidator, DatabaseRealtimeSessionValidator>();
        if (validator != null) builder.Services.AddSingleton(validator);
        builder.Services.AddSingleton(cache ?? new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions())));
        builder.Services.AddScoped<IUserRepository, UserRepository>();
        builder.Services.AddScoped<IUserRefreshTokenRepository, UserRefreshTokenRepository>();
        builder.Services.AddScoped<IUserSessionStateCache, UserSessionStateCache>();
        builder.Services.AddRealtimeConnectionLimits(builder.Configuration).AddRealtimeSessionSecurity(builder.Configuration);
        builder.Services.AddSingleton<IErrorMessageProvider>(new ErrorMessageProvider());
        builder.Services.AddSignalR(options =>
        {
            options.AddFilter<RealtimeConnectionLimitFilter>();
            options.AddFilter<RealtimeSessionFilter>();
        });
        builder.Services.AddSingleton<IUserIdProvider, UserIdProvider>();
        builder.Services.AddAuthorization();
        builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
        {
            options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuer = false, ValidateAudience = false, ValidateLifetime = true, ValidateIssuerSigningKey = true,
                ClockSkew = TimeSpan.Zero, IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(SigningKey))
            };
            options.Events = new JwtBearerEvents { OnMessageReceived = context =>
            {
                context.Token = context.Request.Query["access_token"];
                return Task.CompletedTask;
            } };
        });
        var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapHub<UserEventsHub>("/hubs/user-events", options => options.CloseOnAuthenticationExpiration = true);
        try { await app.StartAsync(); return app; }
        catch { await app.DisposeAsync(); throw; }
    }

    /// <summary>Test hesabının cihaz və versiyasını daşıyan lokal JWT yaradır; canlı giriş açarı istifadə etmir.</summary>
    public static string Token(int userId, string? sessionId, int version = 7, int lifetimeSeconds = 300)
    {
        var claims = new List<Claim> { new(AuthenticationClaimTypes.UserId, userId.ToString()),
            new(AuthenticationClaimTypes.SessionVersion, version.ToString()) };
        if (sessionId != null) claims.Add(new(AuthenticationClaimTypes.SessionId, sessionId));
        return new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(claims: claims,
            expires: DateTime.UtcNow.AddSeconds(lifetimeSeconds),
            signingCredentials: new(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(SigningKey)), SecurityAlgorithms.HmacSha256)));
    }

    /// <summary>Hadisələri müştəriyə real SignalR transportu ilə göndərən istehsal notifier-ini qaytarır.</summary>
    public static UserRealtimeNotifier Notifier(WebApplication app)
        => new(app.Services.GetRequiredService<IHubContext<UserEventsHub>>());
}

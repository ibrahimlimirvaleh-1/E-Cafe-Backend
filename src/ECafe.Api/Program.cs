using ECafe.Api.BackgroundServices;
using ECafe.Application.Common.Configuration;
using System.Net.Mime;
using ECafe.Api.Middlewares;
using ECafe.Api.Monitoring;
using ECafe.Api.Realtime;
using ECafe.Api.Realtime.Sessions;
using ECafe.Api.Security;
using ECafe.Api.Services.Realtime;
using ECafe.Api.Swagger;
using ECafe.Application;
using ECafe.Application.Services.Realtime.Abstract;
using ECafe.Application.Services.Monitoring.Abstract;
using ECafe.Application.Services.Jwt.Concrete;
using ECafe.Infrastructure;
using ECafe.Infrastructure.Authorization;
using ECafe.Infrastructure.Context;
using ECafe.Infrastructure.Redis;
using ECafe.Shared.Services.Jwt.Abstract;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.SignalR;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerUI;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Localization;
using ECafe.Application.Services.Localization.Abstract;
using ApiRoutes = ECafe.Application.Routes.Routes;

var builder = WebApplication.CreateBuilder(args);

var dataProtection = builder.Services
    .AddDataProtection()
    .SetApplicationName("ECafe");

var dataProtectionKeyRingPath = builder.Configuration["DataProtection:KeyRingPath"];
if (string.IsNullOrWhiteSpace(dataProtectionKeyRingPath) && builder.Environment.IsProduction())
    dataProtectionKeyRingPath = "/var/lib/ecafe/data-protection-keys";

if (!string.IsNullOrWhiteSpace(dataProtectionKeyRingPath))
    dataProtection.PersistKeysToFileSystem(new DirectoryInfo(dataProtectionKeyRingPath));

if (builder.Environment.IsEnvironment("Local"))
{
    builder.Configuration
        .AddJsonFile("appsettings.Development.json", optional: true, reloadOnChange: true)
        .AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: true)
        .AddUserSecrets<Program>(optional: true);
}

var sentryDsn = builder.Configuration["Sentry:Dsn"];
var isSentryEnabled = builder.Configuration.GetValue("Sentry:Enabled", !string.IsNullOrWhiteSpace(sentryDsn));
if (isSentryEnabled)
{
    var hasValidSentryDsnFormat = Uri.TryCreate(sentryDsn, UriKind.Absolute, out var sentryDsnUri)
        && (sentryDsnUri.Scheme == Uri.UriSchemeHttp || sentryDsnUri.Scheme == Uri.UriSchemeHttps)
        && !string.IsNullOrWhiteSpace(sentryDsnUri.UserInfo)
        && !string.IsNullOrWhiteSpace(sentryDsnUri.Host);

    if (hasValidSentryDsnFormat)
    {
        builder.WebHost.UseSentry(options =>
        {
            options.Dsn = sentryDsn;
            options.Environment = builder.Environment.EnvironmentName;
            options.Debug = builder.Configuration.GetValue<bool>("Sentry:Debug");
            options.TracesSampleRate = builder.Configuration.GetValue<double?>("Sentry:TracesSampleRate") ?? 0.0;
            SentryPrivacy.Apply(options);
        });
    }
    else
    {
        Console.WriteLine("Sentry is disabled because the configured DSN is invalid.");
    }
}

builder.Services.AddControllers(options => options.Filters.Add<ECafe.Api.Filters.LocalizedResponseFilter>());
builder.Services.Configure<RequestLocalizationOptions>(options =>
{
    options.SetDefaultCulture("az").AddSupportedCultures("az", "en", "ru").AddSupportedUICultures("az", "en", "ru");
    options.RequestCultureProviders = [new AcceptLanguageHeaderRequestCultureProvider()];
    options.ApplyCurrentCultureToResponseHeaders = true;
});

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "ECafe API",
        Version = "v1",
        Description = """
        ECafe restoran kataloqu, masa seçimi, optional menyu və menecer tərəfindən təsdiqlənən depozitli rezervasiya axınları üçün backend API-dir.

        Swagger istifadə qaydası:
        1. Login endpoint-i ilə token al.
        2. Authorize düyməsinə `Bearer {token}` formatında token əlavə et.
        3. Search/filter sahəsi ilə modul və endpoint tap.
        """,
        Contact = new OpenApiContact
        {
            Name = "ECafe Backend",
            Email = "support@ecafe.local"
        }
    });

    options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Description = "JWT Authorization header istifadə et. Nümunə: Bearer {token}",
        Name = "Authorization",
        In = ParameterLocation.Header,
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT"
    });

    options.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference
                {
                    Type = ReferenceType.SecurityScheme,
                    Id = "Bearer"
                }
            },
            Array.Empty<string>()
        }
    });

    options.OperationFilter<EcafeSwaggerOperationFilter>();
    options.DocumentFilter<EcafeSwaggerDocumentFilter>();
    options.CustomSchemaIds(type => type.FullName?.Replace("+", "."));
});

builder.Services.AddHttpContextAccessor();
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;

    if (builder.Environment.IsDevelopment() || builder.Environment.IsEnvironment("Local"))
    {
        options.KnownIPNetworks.Clear();
        options.KnownProxies.Clear();
        return;
    }

    var knownProxies = builder.Configuration
        .GetSection("ForwardedHeaders:KnownProxies")
        .Get<string[]>() ?? [];

    foreach (var proxy in knownProxies)
    {
        if (IPAddress.TryParse(proxy, out var address))
            options.KnownProxies.Add(address);
    }
});

builder.Services.AddCors(options =>
{
    options.AddPolicy("EcafeCors", policy =>
    {
        policy.WithExposedHeaders("ETag", "Content-Language");
        var allowedOrigins = builder.Configuration
            .GetSection("Cors:AllowedOrigins")
            .Get<string[]>() ?? [];

        if (allowedOrigins.Length > 0)
        {
            policy.WithOrigins(allowedOrigins)
                .AllowAnyHeader()
                .AllowAnyMethod()
                .AllowCredentials();

            return;
        }

        if (builder.Environment.IsDevelopment() || builder.Environment.IsEnvironment("Local"))
        {
            policy.WithOrigins(
                    "http://localhost:5173",
                    "http://127.0.0.1:5173",
                    "http://localhost:8081",
                    "http://127.0.0.1:8081")
                .AllowAnyHeader()
                .AllowAnyMethod()
                .AllowCredentials();
        }
    });
});

builder.Services.AddApplication();
builder.Services.AddSingleton<ICriticalEventReporter, SentryCriticalEventReporter>();
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddRealtimeConnectionLimits(builder.Configuration);
builder.Services.AddRealtimeSessionSecurity(builder.Configuration);
var signalRBuilder = builder.Services.AddSignalR(options =>
{
    options.AddFilter<RealtimeConnectionLimitFilter>();
    options.AddFilter<RealtimeSessionFilter>();
    options.EnableDetailedErrors = builder.Environment.IsDevelopment() || builder.Environment.IsEnvironment("Local");
    options.KeepAliveInterval = TimeSpan.FromSeconds(15);
    options.ClientTimeoutInterval = TimeSpan.FromSeconds(60);
});

var useSignalRRedisBackplane = builder.Configuration.GetValue("SignalR:UseRedisBackplane", false);
var signalRRedisConnection = builder.Configuration["SignalR:Redis:Connection"]
    ?? builder.Configuration["Redis:Connection"];

if (useSignalRRedisBackplane && !string.IsNullOrWhiteSpace(signalRRedisConnection))
{
    signalRBuilder.AddStackExchangeRedis(signalRRedisConnection, options =>
    {
        options.Configuration.ChannelPrefix = StackExchange.Redis.RedisChannel.Literal("ecafe:signalr");
    });
}

var jwtKey = GetRequiredConfigurationValue(builder.Configuration, AuthenticationConfigurationKeys.Jwt.Key);
var jwtIssuer = GetRequiredConfigurationValue(builder.Configuration, AuthenticationConfigurationKeys.Jwt.Issuer);
var jwtAudience = GetRequiredConfigurationValue(builder.Configuration, AuthenticationConfigurationKeys.Jwt.Audience);

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.IncludeErrorDetails = false;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,

            ValidIssuer = jwtIssuer,
            ValidAudience = jwtAudience,

            IssuerSigningKey = new SymmetricSecurityKey(
                Encoding.UTF8.GetBytes(jwtKey))
        };

        options.Events = new JwtBearerEvents
        {
            OnMessageReceived = context =>
            {
                var accessToken = context.Request.Query["access_token"].ToString();

                if (!string.IsNullOrWhiteSpace(accessToken)
                    && context.HttpContext.Request.Path.StartsWithSegments(ApiRoutes.Realtime.UserEvents))
                {
                    context.Token = accessToken;
                }

                return Task.CompletedTask;
            },
            OnChallenge = async context =>
            {
                context.HandleResponse();
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                context.Response.ContentType = MediaTypeNames.Application.Json;

                var response = new
                {
                    statusCode = StatusCodes.Status401Unauthorized,
                    code = "Unauthorized",
                    message = context.HttpContext.RequestServices.GetRequiredService<ITextLocalizer>().Get("api.auth.unauthorized", "Sessiya etibarsızdır və ya vaxtı bitib. Zəhmət olmasa yenidən daxil olun."),
                    traceId = context.HttpContext.TraceIdentifier,
                    timestamp = DateTime.UtcNow
                };

                await context.Response.WriteAsync(JsonSerializer.Serialize(response));
            }
        };
    });

builder.Services.AddAuthorization();
builder.Services.AddEcafeRateLimiting(builder.Configuration);

builder.Services.AddStackExchangeRedisCache(options =>
{
    options.Configuration = builder.Configuration["Redis:Connection"];
});

builder.Services.AddScoped<IJwtService, JwtManager>();
builder.Services.AddScoped<IPermissionCacheService, PermissionCacheService>();
builder.Services.AddScoped<IUserRealtimeNotifier, UserRealtimeNotifier>();
builder.Services.AddSingleton<IUserIdProvider, UserIdProvider>();

builder.Services.AddMemoryCache();

builder.Services.AddHostedService<UnattachedFileCleanupService>();
builder.Services.AddHostedService<AuditOutboxWorker>();
builder.Services.AddHostedService<RealtimeOutboxWorker>();
builder.Services.AddHostedService<EmailOutboxWorker>();
builder.Services.AddHostedService<CampaignBroadcastWorker>();
builder.Services.AddHostedService<AudienceNotificationWorker>();
builder.Services.AddHostedService<MobilePushWorker>();
builder.Services.AddHostedService<ContractExpiryWorker>();
builder.Services.AddHostedService<ReservationExpiryWorker>();
builder.Services.AddSingleton(new ECafe.Application.Services.Payments.PaymentEnvironment(builder.Environment.EnvironmentName));

builder.Services.AddScoped<IAuthorizationHandler, PermissionAuthorizationHandler>();
builder.Services.AddScoped<IAuthorizationHandler, ActiveRestaurantContractAuthorizationHandler>();
builder.Services.AddSingleton<IAuthorizationPolicyProvider, PermissionPolicyProvider>();

var app = builder.Build();

app.UseMiddleware<ExceptionHandlingMiddleware>();
app.UseRequestLocalization();
app.UseMiddleware<TranslationContextMiddleware>();
app.UseForwardedHeaders();
app.UseMiddleware<SecurityHeadersMiddleware>();

if (!app.Environment.IsProduction())
{
    app.UseSwagger();
    app.UseStaticFiles();
    app.UseSwaggerUI(options =>
    {
        options.DocumentTitle = "ECafe API Explorer";
        options.SwaggerEndpoint("/swagger/v1/swagger.json", "ECafe API v1");
        options.RoutePrefix = "swagger";
        options.EnableFilter();
        options.DisplayRequestDuration();
        options.EnablePersistAuthorization();
        options.DocExpansion(DocExpansion.None);
        options.DefaultModelsExpandDepth(1);
        options.DefaultModelRendering(ModelRendering.Example);
        options.InjectStylesheet("/swagger-ui/ecafe-swagger.css?v=20260714-3");
        options.InjectJavascript("/swagger-ui/ecafe-swagger.js?v=20260714-3");
    });
}

app.UseHttpsRedirection();

app.UseRouting();
app.UseCors("EcafeCors");
app.UseAuthentication();
app.UseWhen(RateLimitingServiceCollectionExtensions.ShouldLimitBeforeSession, branch => branch.UseRateLimiter());
app.UseMiddleware<ActiveUserMiddleware>();
app.UseMiddleware<AdminMfaMiddleware>();
app.UseWhen(context => !RateLimitingServiceCollectionExtensions.ShouldLimitBeforeSession(context), branch => branch.UseRateLimiter());
app.UseAuthorization();

app.MapControllers();
app.MapHub<UserEventsHub>(ApiRoutes.Realtime.UserEvents, options => options.CloseOnAuthenticationExpiration = true);
app.MapGet("/health/live", () => Results.Ok(new
{
    status = "Healthy",
    service = "ECafe.Api",
    timestamp = DateTime.UtcNow
})).AllowAnonymous();

app.MapGet("/health/ready", async (ECafeDbContext dbContext, CancellationToken cancellationToken) =>
{
    var canConnect = await dbContext.Database.CanConnectAsync(cancellationToken);

    return canConnect
        ? Results.Ok(new
        {
            status = "Healthy",
            checks = new[] { new { name = "database", status = "Healthy" } },
            timestamp = DateTime.UtcNow
        })
        : Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
}).AllowAnonymous();

app.Run();

static string GetRequiredConfigurationValue(IConfiguration configuration, string key)
{
    var value = configuration[key];

    if (string.IsNullOrWhiteSpace(value))
        throw new InvalidOperationException($"Required configuration value '{key}' is missing.");

    return value;
}

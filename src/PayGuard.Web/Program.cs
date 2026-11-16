using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using System.Collections.Concurrent;
using System.Threading.RateLimiting;
using PayGuard.Payments.Infrastructure;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.IdentityModel.Tokens;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using PayGuard.Admin;
using PayGuard.Admin.Domain;
using PayGuard.Admin.Infrastructure.Logging;
using PayGuard.Dispute;
using PayGuard.Escrow;
using PayGuard.Escrow.Services;
using PayGuard.Identity;
using PayGuard.Identity.Domain;
using PayGuard.Identity.Infrastructure;
using PayGuard.KYC;
using PayGuard.Notifications;
using PayGuard.Payments;
using PayGuard.Shared.Enums;
using PayGuard.Shared.Abstractions;
using PayGuard.Shared.Middleware;
using PayGuard.Web.Hubs;
using PayGuard.Web.Infrastructure;
using PayGuard.Web.Middleware;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Serilog;
using StackExchange.Redis;

// Load .env file (if present)
var envFile = new[] { ".env", Path.Combine("..", ".env") }
    .Select(p => Path.GetFullPath(p))
    .FirstOrDefault(File.Exists);
if (envFile is not null)
    DotNetEnv.Env.Load(envFile);

var builder = WebApplication.CreateBuilder(args);

// Shared queue for the error-events pipeline. The sink captures Error/Fatal log events here
// during the app's lifetime; ErrorEventPersistWorker (registered below, same queue) writes them
// to the admin error_events table so the admin Error Events dashboard shows every logged error.
var errorEventQueue = new ConcurrentQueue<ErrorLogEntry>();

var loggerConfiguration = new LoggerConfiguration()
    .ReadFrom.Configuration(builder.Configuration)
    .Enrich.FromLogContext()
    .Enrich.WithProperty("Application", "PayGuard")
    .Enrich.WithProperty("Environment", builder.Environment.EnvironmentName)
    .WriteTo.Sink(new ErrorEventSink(errorEventQueue, ErrorSource.WebApi));
var seqUrl = builder.Configuration["Seq:ServerUrl"];
if (!string.IsNullOrEmpty(seqUrl))
{
    loggerConfiguration = loggerConfiguration.WriteTo.Seq(
        serverUrl: seqUrl,
        apiKey: builder.Configuration["Seq:ApiKey"] ?? "",
        restrictedToMinimumLevel: Serilog.Events.LogEventLevel.Information,
        period: TimeSpan.FromSeconds(2));
}
Log.Logger = loggerConfiguration.CreateLogger();
builder.Host.UseSerilog();

// Validate production credentials before booting
if (!ProductionCredentialValidator.Validate(builder.Configuration, builder.Environment.EnvironmentName))
{
    Log.CloseAndFlush();
    Environment.Exit(1);
}

// ── Production encryption sanity checks ──
if (builder.Environment.IsProduction())
{
    var connStr = builder.Configuration.GetConnectionString("Default") ?? "";
    if (!connStr.Contains("SSL Mode", StringComparison.OrdinalIgnoreCase)
        && !connStr.Contains("sslmode", StringComparison.OrdinalIgnoreCase))
        Log.Warning("Production database connection string does NOT enforce SSL. Add 'SSL Mode=VerifyFull' to ConnectionStrings:Default.");

    var piiKey = builder.Configuration["PiiEncryption:Key"] ?? builder.Configuration["PiiEncryption__Key"];
    if (string.IsNullOrEmpty(piiKey))
        Log.Warning("PiiEncryption__Key is not set. PII fields (BVN, bank account) are stored as PLAINTEXT. Set this for production.");

    var ninHmacSecret = builder.Configuration["NIN_HMAC_SECRET"];
    if (string.IsNullOrEmpty(ninHmacSecret) || ninHmacSecret.Length < 32)
        Log.Warning("NIN_HMAC_SECRET is not set to at least 32 characters. NIN registration will fail until it is configured.");
}

builder.Services.Configure<HostOptions>(options =>
{
    // Fail fast in Production only: previously Ignore everywhere, which let background
    // services (auto-release, auto-cancel, event consumers) die SILENTLY — for a fintech
    // escrow engine that means stuck funds with no signal. StopHost crashes the process;
    // the container restart policy brings it back and alerting sees the failure.
    // Non-production keeps Ignore — dev/test environments routinely have infra
    // (Redis/RabbitMQ) down and must not have the host killed by a retry loop.
    options.BackgroundServiceExceptionBehavior = builder.Environment.IsProduction()
        ? BackgroundServiceExceptionBehavior.StopHost
        : BackgroundServiceExceptionBehavior.Ignore;
});

builder.Services.AddControllersWithViews(options =>
{
    options.Conventions.Add(new VersionPrefixConvention());
    options.Filters.Add<InputSanitizationFilter>();
    options.Filters.Add<ErrorResponseFormatFilter>();
});
builder.Services.AddEndpointsApiExplorer();
// Swagger only in Development/Staging — never expose the API schema in Production
if (!builder.Environment.IsProduction())
{
    builder.Services.AddSwaggerGen(options =>
    {
        options.SwaggerDoc("v1", new()
        {
            Title = "PayGuard API",
            Version = "v1",
            Description = "Escrow payment platform API",
            Contact = new()
            {
                Name = "PayGuard Support",
                Email = builder.Configuration["Support:Email"] ?? "support@payguard.com",
                Url = Uri.TryCreate(builder.Configuration["Support:Url"], UriKind.Absolute, out var supportUrl)
                    ? supportUrl
                    : null
            }
        });
        options.AddServer(new Microsoft.OpenApi.OpenApiServer { Url = "http://localhost:5001", Description = "Local development" });
        options.AddSecurityDefinition("Bearer", new Microsoft.OpenApi.OpenApiSecurityScheme
        {
            Name = "Authorization", In = Microsoft.OpenApi.ParameterLocation.Header,
            Type = Microsoft.OpenApi.SecuritySchemeType.Http, Scheme = "bearer",
            BearerFormat = "JWT",
            Description = "Enter your JWT token from login/register"
        });
        options.AddSecurityRequirement(doc => new Microsoft.OpenApi.OpenApiSecurityRequirement
        {
            { new Microsoft.OpenApi.OpenApiSecuritySchemeReference("Bearer"), new List<string>() }
        });
    });
}

var jwtSecret = builder.Configuration["Jwt:Secret"]!;
const string placeholderSecret = "replace-with-your-super-secret-key-at-least-32-characters";
var invalidJwtSecret = string.IsNullOrEmpty(jwtSecret) || jwtSecret.Length < 32 ||
    string.Equals(jwtSecret, placeholderSecret, StringComparison.OrdinalIgnoreCase);
if (invalidJwtSecret)
{
    if (builder.Environment.IsProduction())
    {
        Log.Fatal("JWT Secret is missing or too short. Authentication will fail. Exiting.");
        Log.CloseAndFlush();
        Environment.Exit(1);
    }
    Log.Warning("JWT Secret is missing, too short, or the placeholder value. Authentication will fail until a real secret is configured (e.g. JWT__SECRET in .env).");
}

var paystackSecretKey = builder.Configuration["Paystack:SecretKey"];
if (string.IsNullOrEmpty(paystackSecretKey))
    Log.Warning("Paystack SecretKey is not configured.");
var paystackPublicKey = builder.Configuration["Paystack:PublicKey"];
if (string.IsNullOrEmpty(paystackPublicKey))
    Log.Information("Paystack PublicKey is not configured.");

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true, ValidateAudience = true, ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = builder.Configuration["Jwt:Issuer"],
            ValidAudience = builder.Configuration["Jwt:Audience"],
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtSecret))
        };
        options.Events = new JwtBearerEvents
        {
            OnTokenValidated = async context =>
            {
                var jti = context.Principal?.FindFirst(JwtRegisteredClaimNames.Jti)?.Value;
                if (string.IsNullOrEmpty(jti)) { context.Fail("Token missing jti claim"); return; }
                var blacklistService = context.HttpContext.RequestServices.GetRequiredService<ITokenBlacklistService>();
                if (await blacklistService.IsJwtBlacklistedAsync(jti)) { context.Fail("Token revoked"); return; }
                // The JwtBearer handler's default inbound claim map renames "sub" to
                // ClaimTypes.NameIdentifier, so the raw "sub" claim is absent here.
                // Reading both keeps the user-blacklist + session checks live — without
                // this, session revocation never invalidated live access tokens.
                var subClaim = context.Principal?.FindFirst(ClaimTypes.NameIdentifier)?.Value
                    ?? context.Principal?.FindFirst(JwtRegisteredClaimNames.Sub)?.Value;
                if (Guid.TryParse(subClaim, out var userId) && !string.IsNullOrEmpty(subClaim))
                {
                    if (await blacklistService.IsUserBlacklistedAsync(userId))
                        context.Fail("User tokens revoked. Please log in again.");
                    try
                    {
                        var sessionCache = context.HttpContext.RequestServices
                            .GetRequiredService<PayGuard.Identity.Infrastructure.RedisSessionCacheService>();
                        var sessionEntry = await sessionCache.GetSessionByJtiAsync(jti);
                        if (sessionEntry is null || !sessionEntry.IsValid)
                            context.Fail("Session has been terminated. Please log in again.");
                        else if (sessionEntry.CurrentJtiLegacy)
                        {
                            // Self-heal: the check just PASSED with this token's real
                            // jti, so the legacy flag was a false positive (e.g. a
                            // split-deploy backfill flagged a post-fix session). Clear
                            // it once so the admin Sessions badge reflects reality.
                            // Note: the Redis entry still carries the flag until its
                            // TTL (~15 min), so this no-op UPDATE may fire a few more
                            // times for the same session — bounded and harmless, and
                            // the next cache refresh repopulates with the flag false.
                            try
                            {
                                var identityDb = context.HttpContext.RequestServices
                                    .GetRequiredService<PayGuard.Identity.Infrastructure.IdentityDbContext>();
                                await identityDb.UserSessions
                                    .Where(s => s.CurrentJti == jti && s.CurrentJtiLegacy)
                                    .ExecuteUpdateAsync(setters =>
                                        setters.SetProperty(s => s.CurrentJtiLegacy, false));
                            }
                            catch (Exception ex)
                            {
                                var logger = context.HttpContext.RequestServices.GetRequiredService<ILogger<Program>>();
                                logger.LogWarning(ex, "Failed to clear legacy-jti flag (non-critical)");
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        var logger = context.HttpContext.RequestServices.GetRequiredService<ILogger<Program>>();
                        logger.LogWarning(ex, "Session validation skipped (non-critical)");
                    }
                }
            }
        };
    });

builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("AdminOnly", policy => policy.RequireRole("SuperAdmin", "SupportAgent", "Admin"));
    options.AddPolicy("AdminRead", policy => policy.RequireRole("SuperAdmin", "SupportAgent", "FraudAnalyst", "Viewer", "Auditor", "Admin"));
    options.AddPolicy("AdminConfig", policy => policy.RequireRole("SuperAdmin", "Admin"));
    options.AddPolicy("AdminAudit", policy => policy.RequireRole("SuperAdmin", "Auditor", "Admin"));
    options.AddPolicy("AdminDispute", policy => policy.RequireRole("SuperAdmin", "SupportAgent", "Admin"));
    options.AddPolicy("AdminKYC", policy => policy.RequireRole("SuperAdmin", "SupportAgent", "Admin"));
    options.AddPolicy("AdminFraud", policy => policy.RequireRole("SuperAdmin", "FraudAnalyst", "Admin"));
    options.AddPolicy("SeniorAdminOnly", policy => policy.RequireRole("SuperAdmin"));
});

builder.Services.AddSingleton<IConnectionMultiplexer>(sp =>
{
    var config = builder.Configuration.GetConnectionString("Redis");
    return ConnectionMultiplexer.Connect(config!);
});
builder.Services.AddScoped<IDistributedLockService, RedisDistributedLockService>();
builder.Services.AddScoped<ITokenBlacklistService, RedisTokenBlacklistService>();
builder.Services.AddScoped<IStepUpService, RedisStepUpService>();
builder.Services.AddSingleton<PayGuard.Payments.Infrastructure.SlidingWindowRateLimiter>();
builder.Services.AddHttpClient("VpnDetection", client =>
{
    client.BaseAddress = new Uri("https://ipapi.co");
    client.DefaultRequestHeaders.Add("User-Agent", "PayGuard/1.0");
    client.Timeout = TimeSpan.FromSeconds(5);
});
// ClamAV evidence scanner (spec §11.7) — fail-closed once ClamAv:Enabled=true.
builder.Services.AddHttpClient<PayGuard.Dispute.Infrastructure.IFileScanner, PayGuard.Dispute.Infrastructure.ClamAvFileScanner>(client =>
{
    client.Timeout = TimeSpan.FromSeconds(15);
});// SignalR core services must ALWAYS be registered (hubs are mapped unconditionally).
// Add the Redis backplane only for staging/production horizontal scale.
var signalRBuilder = builder.Services.AddSignalR();
var signalRRedis = builder.Configuration.GetConnectionString("Redis");
if (!string.IsNullOrEmpty(signalRRedis)
    && (builder.Environment.IsProduction() || builder.Environment.IsStaging()))
{
    signalRBuilder.AddStackExchangeRedis(signalRRedis!);
}
else if (builder.Environment.IsProduction() || builder.Environment.IsStaging())
{
    Log.Warning("No Redis connection string — SignalR will NOT scale beyond a single instance.");
}

var otlpEndpoint = builder.Configuration["Otlp:Endpoint"];
var useOtlp = !string.IsNullOrEmpty(otlpEndpoint);
builder.Services.AddOpenTelemetry()
    .ConfigureResource(resource => resource.AddService("PayGuard", serviceVersion: "1.0.0"))
    .WithMetrics(metrics =>
    {
        metrics.AddAspNetCoreInstrumentation().AddHttpClientInstrumentation().AddRuntimeInstrumentation()
            .AddMeter("Microsoft.AspNetCore.Hosting", "Microsoft.AspNetCore.Server.Kestrel");
        if (useOtlp) metrics.AddOtlpExporter(options => options.Endpoint = new Uri(otlpEndpoint!));
        else if (builder.Environment.IsDevelopment()) metrics.AddConsoleExporter();
    })
    .WithTracing(tracing =>
    {
        tracing.AddAspNetCoreInstrumentation().AddHttpClientInstrumentation().AddEntityFrameworkCoreInstrumentation();
        if (useOtlp) tracing.AddOtlpExporter(options => options.Endpoint = new Uri(otlpEndpoint!));
        else if (builder.Environment.IsDevelopment()) tracing.AddConsoleExporter();
    });

var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
var hasWildcardCors = allowedOrigins.Length == 1 && allowedOrigins[0] == "*";
if (hasWildcardCors && builder.Environment.IsProduction())
    throw new InvalidOperationException(
        "Cors:AllowedOrigins must not be '*' in Production — set explicit origins in appsettings.Production.json or via Cors__AllowedOrigins__N environment variables.");
builder.Services.AddCors(options =>
{
    options.AddPolicy("PayGuardCors", policy =>
    {
        if (hasWildcardCors)
            policy.AllowAnyOrigin().AllowAnyMethod().AllowAnyHeader();
        else if (allowedOrigins.Length > 0)
            policy.WithOrigins(allowedOrigins).AllowAnyMethod().AllowAnyHeader().AllowCredentials();
        else
            Log.Warning("Cors:AllowedOrigins is not configured. Cross-origin requests are DENIED (fail-closed).");
    });
});

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = 429;
    // Sliding window limiters — prevent burst attacks at window boundaries
    options.AddSlidingWindowLimiter("Global", opt => { opt.PermitLimit = 200; opt.Window = TimeSpan.FromMinutes(1); opt.SegmentsPerWindow = 4; opt.QueueProcessingOrder = QueueProcessingOrder.OldestFirst; opt.QueueLimit = 0; });
    options.AddSlidingWindowLimiter("Auth", opt => { opt.PermitLimit = 10; opt.Window = TimeSpan.FromMinutes(1); opt.SegmentsPerWindow = 4; opt.QueueProcessingOrder = QueueProcessingOrder.OldestFirst; opt.QueueLimit = 0; });
    options.AddSlidingWindowLimiter("AuthLogin", opt => { opt.PermitLimit = 5; opt.Window = TimeSpan.FromMinutes(1); opt.SegmentsPerWindow = 2; opt.QueueProcessingOrder = QueueProcessingOrder.OldestFirst; opt.QueueLimit = 0; });
    options.AddSlidingWindowLimiter("AuthRegister", opt => { opt.PermitLimit = 3; opt.Window = TimeSpan.FromMinutes(1); opt.SegmentsPerWindow = 2; opt.QueueProcessingOrder = QueueProcessingOrder.OldestFirst; opt.QueueLimit = 0; });
    options.AddSlidingWindowLimiter("AuthForgotPassword", opt => { opt.PermitLimit = 3; opt.Window = TimeSpan.FromMinutes(5); opt.SegmentsPerWindow = 5; opt.QueueProcessingOrder = QueueProcessingOrder.OldestFirst; opt.QueueLimit = 0; });
    options.AddSlidingWindowLimiter("AuthResetPassword", opt => { opt.PermitLimit = 5; opt.Window = TimeSpan.FromMinutes(5); opt.SegmentsPerWindow = 5; opt.QueueProcessingOrder = QueueProcessingOrder.OldestFirst; opt.QueueLimit = 0; });
    options.AddSlidingWindowLimiter("Webhook", opt => { opt.PermitLimit = 100; opt.Window = TimeSpan.FromMinutes(1); opt.SegmentsPerWindow = 4; opt.QueueProcessingOrder = QueueProcessingOrder.OldestFirst; opt.QueueLimit = 0; });
    options.AddSlidingWindowLimiter("DtmfMock", opt => { opt.PermitLimit = 30; opt.Window = TimeSpan.FromMinutes(1); opt.SegmentsPerWindow = 4; opt.QueueProcessingOrder = QueueProcessingOrder.OldestFirst; opt.QueueLimit = 0; });
    options.AddSlidingWindowLimiter("Admin", opt => { opt.PermitLimit = 300; opt.Window = TimeSpan.FromMinutes(1); opt.SegmentsPerWindow = 4; opt.QueueProcessingOrder = QueueProcessingOrder.OldestFirst; opt.QueueLimit = 0; });
    options.AddSlidingWindowLimiter("PayLink", opt => { opt.PermitLimit = 20; opt.Window = TimeSpan.FromMinutes(1); opt.SegmentsPerWindow = 4; opt.QueueProcessingOrder = QueueProcessingOrder.OldestFirst; opt.QueueLimit = 0; });
    // Client error reports (mobile) — bounded so a crashed/flaky device can't flood the error pipeline.
    options.AddSlidingWindowLimiter("ErrorReport", opt => { opt.PermitLimit = 30; opt.Window = TimeSpan.FromMinutes(1); opt.SegmentsPerWindow = 4; opt.QueueProcessingOrder = QueueProcessingOrder.OldestFirst; opt.QueueLimit = 0; });
    options.AddSlidingWindowLimiter("BuyerIdLookup", opt => { opt.PermitLimit = 30; opt.Window = TimeSpan.FromMinutes(1); opt.SegmentsPerWindow = 4; opt.QueueProcessingOrder = QueueProcessingOrder.OldestFirst; opt.QueueLimit = 0; });
    // Dispute-specific partitions (§12)
    options.AddSlidingWindowLimiter("EvidenceUpload", opt => { opt.PermitLimit = 5; opt.Window = TimeSpan.FromMinutes(1); opt.SegmentsPerWindow = 4; opt.QueueProcessingOrder = QueueProcessingOrder.OldestFirst; opt.QueueLimit = 0; });
    options.AddSlidingWindowLimiter("ChatMessage", opt => { opt.PermitLimit = 20; opt.Window = TimeSpan.FromMinutes(1); opt.SegmentsPerWindow = 4; opt.QueueProcessingOrder = QueueProcessingOrder.OldestFirst; opt.QueueLimit = 0; });
    options.AddFixedWindowLimiter("DisputeOpen", opt => { opt.PermitLimit = 5; opt.Window = TimeSpan.FromHours(1); opt.QueueProcessingOrder = QueueProcessingOrder.OldestFirst; opt.QueueLimit = 0; });
});

var connectionString = builder.Configuration.GetConnectionString("Default")!;
builder.Services.AddHealthChecks()
    .AddAsyncCheck("postgres", async ct =>
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            await using var conn = new NpgsqlConnection(connectionString);
            await conn.OpenAsync(timeoutCts.Token);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT 1";
            await cmd.ExecuteScalarAsync(timeoutCts.Token);
            return Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult.Healthy("PostgreSQL is reachable");
        }
        catch (OperationCanceledException)
        {
            return Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult.Unhealthy("PostgreSQL health check timed out");
        }
        catch (Exception ex)
        {
            return Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult.Unhealthy($"PostgreSQL: {ex.Message}");
        }
    })
    .AddCheck<PayGuard.Web.HealthChecks.RedisHealthCheck>("redis")
    .AddCheck<PayGuard.Web.HealthChecks.RabbitMQHealthCheck>("rabbitmq")
    .AddCheck<PayGuard.Web.HealthChecks.MinIOHealthCheck>("minio")
    // Immutable audit store — if this is down, tamper-proof audit entries are lost
    .AddCheck<PayGuard.Admin.Infrastructure.ImmuDbHealthCheck>("immudb");

builder.Services.AddEscrowModule(builder.Configuration);
builder.Services.AddIdentityModule(builder.Configuration);
// AddIdentity registers the Identity.Application cookie scheme and, unless re-asserted,
// makes it the DEFAULT scheme — so [Authorize] endpoints (e.g. /api/v1/kyc/verify-bvn)
// would challenge with cookies and ignore the Bearer JWT the mobile app sends, yielding 401
// on every authenticated request. Re-assert JWT Bearer as the default AFTER Identity is
// registered to restore token-based auth for web/mobile API endpoints.
builder.Services.AddAuthentication(options =>
{
    options.DefaultScheme = JwtBearerDefaults.AuthenticationScheme;
    options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
    options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
});
builder.Services.AddHostedService<TrustScoreCalculationService>();
builder.Services.AddHostedService<KycDocumentExpiryService>();
builder.Services.AddHostedService<PayGuard.Identity.Infrastructure.SessionExpiryService>();
builder.Services.AddHostedService<PaymentLinkEventConsumer>();
builder.Services.AddHostedService<TransactionCancelledLinkConsumer>();
builder.Services.AddKYCModule(builder.Configuration);
builder.Services.AddDisputeModule(builder.Configuration);
builder.Services.AddAdminModule(builder.Configuration);
builder.Services.AddPaymentsModule(builder.Configuration);
builder.Services.AddNotificationsModule(builder.Configuration);
builder.Services.AddErrorEventPersisting(errorEventQueue);
builder.Services.AddSingleton<UserConnectionTracker>();
builder.Services.AddHostedService<WebSessionRevocationListener>();
// Asterisk ARI monitor — replays lab call hangups into the IVR webhook pipeline
// (call-log result/duration + cost). No-op unless Asterisk:Ari:Enabled=true.
builder.Services.AddHostedService<AsteriskAriMonitor>();

// Adapter selectors (read-only for user-facing API)
builder.Services.AddScoped<IAdapterSelector<IPaymentProviderAdapter>>(sp =>
{
    var adapters = sp.GetRequiredService<IEnumerable<IPaymentProviderAdapter>>();
    var configProvider = sp.GetRequiredService<AdapterConfigurationProvider>();
    var logger = sp.GetRequiredService<ILogger<ConfigDrivenAdapterSelector<IPaymentProviderAdapter>>>();
    return new ConfigDrivenAdapterSelector<IPaymentProviderAdapter>(
        adapters, a => a.ProviderName, async a => { var h = await a.GetHealthStatusAsync(); return h.IsHealthy; },
        configProvider, logger, configPrefix: "payment", defaultProvider: "paystack");
});

builder.Services.AddSingleton<IAdapterSelector<IIdentityVendorAdapter>>(sp =>
{
    var adapters = sp.GetRequiredService<IEnumerable<IIdentityVendorAdapter>>();
    var configProvider = sp.GetRequiredService<AdapterConfigurationProvider>();
    var logger = sp.GetRequiredService<ILogger<ConfigDrivenAdapterSelector<IIdentityVendorAdapter>>>();
    return new ConfigDrivenAdapterSelector<IIdentityVendorAdapter>(
        adapters, a => a.VendorName, async a => { try { return await a.CheckHealthAsync(); } catch { return false; } },
        configProvider, logger, configPrefix: "identity", defaultProvider: "Prembly");
});

builder.Services.AddSingleton<IAdapterSelector<IIvrGateway>>(sp =>
{
    var adapters = sp.GetRequiredService<IEnumerable<IIvrGateway>>();
    var configProvider = sp.GetRequiredService<AdapterConfigurationProvider>();
    var logger = sp.GetRequiredService<ILogger<ConfigDrivenAdapterSelector<IIvrGateway>>>();
    return new ConfigDrivenAdapterSelector<IIvrGateway>(
        // NOTE: the WebRTC subclass must be matched BEFORE the base Asterisk gateway
        // (C# type patterns match derived types against the base pattern too).
        adapters, a => a switch { AfricaTalkingVoiceGateway => "africastalking", TwilioVoiceGateway => "twilio", AsteriskWebRtcGateway => AsteriskWebRtcGateway.ProviderName, AsteriskIvrGateway => AsteriskIvrGateway.ProviderName, _ => "mock" },
        async a => { try { return true; } catch { return false; } },
        configProvider, logger, configPrefix: "ivr", defaultProvider: "africastalking");
});

// Email adapter selector — routes IEmailService through the active provider so devs can
// switch to Mailpit (local SMTP capture) for email testing from the Admin → Adapters UI.
builder.Services.AddSingleton<IAdapterSelector<IEmailService>>(sp =>
{
    var adapters = sp.GetRequiredService<IEnumerable<IEmailService>>();
    var configProvider = sp.GetRequiredService<AdapterConfigurationProvider>();
    var logger = sp.GetRequiredService<ILogger<ConfigDrivenAdapterSelector<IEmailService>>>();
    return new ConfigDrivenAdapterSelector<IEmailService>(
        adapters,
        a => a switch { MailgunEmailService => "mailgun", SendGridEmailService => "sendgrid", MockEmailService => "mock", _ => "mailpit" },
        async a => { try { return true; } catch { return false; } },
        configProvider, logger,        configPrefix: "email", defaultProvider: "mailpit");
});

var app = builder.Build();

// Database migrations are controlled by deployment. Keep startup non-destructive by
// default; set DATABASE_MIGRATE_ON_STARTUP=true only for local/dev environments.
if (builder.Configuration.GetValue<bool>("Database:ApplyMigrationsOnStartup"))
{
    try
    {
        var migrationLogger = app.Services.GetRequiredService<ILoggerFactory>()
            .CreateLogger("PayGuard.Migrations");
        await DatabaseMigrationService.ReconcileAndMigrateAsync(app.Services, migrationLogger);
    }
    catch (Exception ex)
    {
        Log.Error(ex, "Startup EF migration reconciliation failed");
        throw;
    }
}

using (var scope = app.Services.CreateScope())
{
    var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
    await SeedRolesAsync(roleManager);

    try
    {
        var notifCtx = scope.ServiceProvider.GetRequiredService<PayGuard.Notifications.Infrastructure.NotificationDbContext>();
        await notifCtx.Database.ExecuteSqlRawAsync(@"
            CREATE TABLE IF NOT EXISTS notifications.device_tokens (
                ""Id"" uuid NOT NULL,
                ""UserId"" uuid NOT NULL,
                ""Token"" character varying(512) NOT NULL,
                ""Platform"" character varying(20) NOT NULL,
                ""IsActive"" boolean NOT NULL DEFAULT true,
                ""LastUsedAt"" timestamp with time zone,
                ""CreatedAt"" timestamp with time zone NOT NULL,
                ""UpdatedAt"" timestamp with time zone NOT NULL,
                PRIMARY KEY (""Id"")
            )");
        await notifCtx.Database.ExecuteSqlRawAsync(@"CREATE INDEX IF NOT EXISTS IX_device_tokens_Token ON notifications.device_tokens (""Token"")");
        await notifCtx.Database.ExecuteSqlRawAsync(@"CREATE INDEX IF NOT EXISTS IX_device_tokens_UserId ON notifications.device_tokens (""UserId"")");
        await notifCtx.Database.ExecuteSqlRawAsync(@"CREATE INDEX IF NOT EXISTS IX_device_tokens_UserId_IsActive ON notifications.device_tokens (""UserId"", ""IsActive"")");

        var disputeCtx = scope.ServiceProvider.GetRequiredService<PayGuard.Dispute.Infrastructure.DisputeDbContext>();
        await disputeCtx.Database.ExecuteSqlRawAsync(@"
            CREATE TABLE IF NOT EXISTS dispute.dispute_messages (
                ""Id"" uuid NOT NULL, ""DisputeId"" uuid NOT NULL, ""SenderId"" uuid NOT NULL,
                ""Message"" character varying(5000) NOT NULL, ""IsAdminMessage"" boolean NOT NULL DEFAULT false,
                ""CreatedAt"" timestamp with time zone NOT NULL, ""UpdatedAt"" timestamp with time zone NOT NULL,
                PRIMARY KEY (""Id""),
                CONSTRAINT FK_dispute_messages_disputes_DisputeId FOREIGN KEY (""DisputeId"") REFERENCES dispute.disputes(""Id"") ON DELETE CASCADE)");
        await disputeCtx.Database.ExecuteSqlRawAsync(@"CREATE INDEX IF NOT EXISTS IX_dispute_messages_DisputeId ON dispute.dispute_messages (""DisputeId"")");
        await disputeCtx.Database.ExecuteSqlRawAsync(@"CREATE INDEX IF NOT EXISTS IX_dispute_messages_SenderId ON dispute.dispute_messages (""SenderId"")");

        await disputeCtx.Database.ExecuteSqlRawAsync(@"
            CREATE TABLE IF NOT EXISTS dispute.dispute_evidence (
                ""Id"" uuid NOT NULL, ""DisputeId"" uuid NOT NULL, ""UploadedBy"" uuid NOT NULL,
                ""FileUrl"" character varying(2048) NOT NULL, ""Description"" character varying(500),
                ""CreatedAt"" timestamp with time zone NOT NULL, ""UpdatedAt"" timestamp with time zone NOT NULL,
                PRIMARY KEY (""Id""),
                CONSTRAINT FK_dispute_evidence_disputes_DisputeId FOREIGN KEY (""DisputeId"") REFERENCES dispute.disputes(""Id"") ON DELETE CASCADE)");
        await disputeCtx.Database.ExecuteSqlRawAsync(@"CREATE INDEX IF NOT EXISTS IX_dispute_evidence_DisputeId ON dispute.dispute_evidence (""DisputeId"")");
        // Add FaultParty column if upgrading from an older schema
        await disputeCtx.Database.ExecuteSqlRawAsync(
            "ALTER TABLE dispute.disputes ADD COLUMN IF NOT EXISTS \"FaultParty\" integer");
        // Add Severity column if upgrading from an older schema
        await disputeCtx.Database.ExecuteSqlRawAsync(
            "ALTER TABLE dispute.disputes ADD COLUMN IF NOT EXISTS \"Severity\" integer");
    }
    catch (Exception ex) { Log.Warning(ex, "Could not bootstrap missing database tables (expected in test environment)"); }

    // ── Delivery/Return/Rider/IVR/Tables Bootstrap ──
    try
    {
        var escrowCtx = scope.ServiceProvider.GetRequiredService<PayGuard.Escrow.Infrastructure.EscrowDbContext>();
        await escrowCtx.Database.ExecuteSqlRawAsync(@"
            CREATE TABLE IF NOT EXISTS escrow.delivery_records (
                ""Id"" uuid NOT NULL, ""TransactionId"" uuid NOT NULL, ""Status"" integer NOT NULL,
                ""DispatchType"" integer NOT NULL, ""RiderOrBusName"" character varying(200) NOT NULL,
                ""RiderOrBusPhone"" character varying(30) NOT NULL, ""PickupStationName"" character varying(200),
                ""PickupStationAddress"" character varying(300), ""FormalCourierName"" character varying(200),
                ""FormalCourierTrackingCode"" character varying(100), ""FormalCourierDeliveryType"" character varying(50), ""DeliveryPin"" character varying(6) NOT NULL,
                ""HandoffPhotoUrl"" character varying(1000), ""HandoffPhotoTakenAt"" timestamp with time zone,
                ""BeforeOpeningPhotoUrl"" character varying(1000), ""BeforeOpeningPhotoUploadedAt"" timestamp with time zone,
                ""AfterOpeningPhotoUrl"" character varying(1000), ""AfterOpeningPhotoUploadedAt"" timestamp with time zone,
                ""InspectionNoticeAgreed"" boolean NOT NULL DEFAULT false, ""InspectionNoticeAgreedAt"" timestamp with time zone,
                ""DispatchedAt"" timestamp with time zone NOT NULL, ""ConfirmedAt"" timestamp with time zone,
                ""StillWaitingPings"" text NOT NULL DEFAULT '[]', ""InformalAcknowledged"" boolean NOT NULL DEFAULT false,
                ""InformalAcknowledgedAt"" timestamp with time zone, ""TransactionAmount"" numeric(18,2) NOT NULL,
                ""PinAttemptCount"" integer NOT NULL DEFAULT 0, ""FlaggedForReview"" boolean NOT NULL DEFAULT false,
                ""FlaggedReviewReason"" character varying(500), ""FullCodeHash"" character varying(64),
                ""SellerPin"" character varying(6), ""BuyerPin"" character varying(6),
                ""DispatchAttemptCount"" integer NOT NULL DEFAULT 0, ""DeliveryAttemptCount"" integer NOT NULL DEFAULT 0,
                ""DispatchCallSid"" character varying(100), ""DeliveryCallSid"" character varying(100),
                ""DispatchCallRecordingUrl"" character varying(1000), ""DeliveryCallRecordingUrl"" character varying(1000),
                ""DispatchConfirmedAt"" timestamp with time zone, ""LockedReason"" character varying(200),
                ""ReissuedFromId"" uuid, ""ReissueCount"" integer NOT NULL DEFAULT 0,
                ""WarningDisplayed"" boolean NOT NULL DEFAULT false,
                ""WarningDisplayedAt"" timestamp with time zone,
                ""CreatedAt"" timestamp with time zone NOT NULL, ""UpdatedAt"" timestamp with time zone NOT NULL,
                PRIMARY KEY (""Id""),
                CONSTRAINT FK_delivery_records_transactions_TransactionId FOREIGN KEY (""TransactionId"") REFERENCES escrow.transactions(""Id"") ON DELETE CASCADE)");
        await escrowCtx.Database.ExecuteSqlRawAsync(@"CREATE UNIQUE INDEX IF NOT EXISTS IX_delivery_records_TransactionId ON escrow.delivery_records (""TransactionId"")");
        await escrowCtx.Database.ExecuteSqlRawAsync(@"CREATE INDEX IF NOT EXISTS IX_delivery_records_RiderOrBusPhone ON escrow.delivery_records (""RiderOrBusPhone"")");
        await escrowCtx.Database.ExecuteSqlRawAsync(@"CREATE INDEX IF NOT EXISTS IX_delivery_records_CreatedAt ON escrow.delivery_records (""CreatedAt"")");

        await escrowCtx.Database.ExecuteSqlRawAsync(@"
            CREATE TABLE IF NOT EXISTS escrow.return_records (
                ""Id"" uuid NOT NULL, ""TransactionId"" uuid NOT NULL, ""DisputeId"" uuid NOT NULL,
                ""Status"" integer NOT NULL, ""FaultParty"" integer NOT NULL, ""CostResponsibility"" integer NOT NULL,
                ""ReturnDeadline"" timestamp with time zone NOT NULL, ""RiderOrBusName"" character varying(200) NOT NULL,
                ""RiderOrBusPhone"" character varying(30) NOT NULL, ""PickupStationName"" character varying(200),
                ""ReturnPin"" character varying(6) NOT NULL, ""HandoffPhotoUrl"" character varying(1000) NOT NULL,
                ""HandoffPhotoTakenAt"" timestamp with time zone NOT NULL, ""DispatchedAt"" timestamp with time zone,
                ""ConfirmedAt"" timestamp with time zone, ""SellerDisputedCondition"" boolean NOT NULL DEFAULT false,
                ""WarningDisplayed"" boolean NOT NULL DEFAULT false,
                ""WarningDisplayedAt"" timestamp with time zone,
                ""CreatedAt"" timestamp with time zone NOT NULL, ""UpdatedAt"" timestamp with time zone NOT NULL,
                PRIMARY KEY (""Id""),
                CONSTRAINT FK_return_records_transactions_TransactionId FOREIGN KEY (""TransactionId"") REFERENCES escrow.transactions(""Id"") ON DELETE CASCADE)");
        await escrowCtx.Database.ExecuteSqlRawAsync(@"CREATE UNIQUE INDEX IF NOT EXISTS IX_return_records_TransactionId ON escrow.return_records (""TransactionId"")");
        await escrowCtx.Database.ExecuteSqlRawAsync(@"CREATE INDEX IF NOT EXISTS IX_return_records_DisputeId ON escrow.return_records (""DisputeId"")");

        await escrowCtx.Database.ExecuteSqlRawAsync(@"
            CREATE TABLE IF NOT EXISTS escrow.rider_reputation (
                ""Id"" uuid NOT NULL, ""PhoneNumber"" character varying(30) NOT NULL,
                ""TotalDeliveriesCount"" integer NOT NULL DEFAULT 0, ""DisputedDeliveriesCount"" integer NOT NULL DEFAULT 0,
                ""LastUsedAt"" timestamp with time zone, ""FirstSeenAt"" timestamp with time zone NOT NULL,
                ""CreatedAt"" timestamp with time zone NOT NULL, ""UpdatedAt"" timestamp with time zone NOT NULL,
                PRIMARY KEY (""Id""))");
        await escrowCtx.Database.ExecuteSqlRawAsync(@"CREATE UNIQUE INDEX IF NOT EXISTS IX_rider_reputation_PhoneNumber ON escrow.rider_reputation (""PhoneNumber"")");

        await escrowCtx.Database.ExecuteSqlRawAsync(@"
            CREATE TABLE IF NOT EXISTS escrow.ivr_call_logs (
                ""Id"" uuid NOT NULL, ""DeliveryRecordId"" uuid NOT NULL, ""Leg"" integer NOT NULL,
                ""Direction"" integer NOT NULL, ""FromNumber"" character varying(30) NOT NULL,
                ""ToNumber"" character varying(30) NOT NULL, ""DtmfEnteredHash"" character varying(64),
                ""Result"" integer NOT NULL, ""CallDurationMs"" integer, ""ProviderCallSid"" character varying(100),
                ""RecordingUrl"" character varying(1000), ""Notes"" character varying(500),
                ""DisclosurePlayed"" boolean NOT NULL DEFAULT false,
                ""CreatedAt"" timestamp with time zone NOT NULL,
                PRIMARY KEY (""Id""),
                CONSTRAINT FK_ivr_call_logs_delivery_records_DeliveryRecordId FOREIGN KEY (""DeliveryRecordId"") REFERENCES escrow.delivery_records(""Id"") ON DELETE CASCADE)");
        await escrowCtx.Database.ExecuteSqlRawAsync(
            "ALTER TABLE escrow.ivr_call_logs ADD COLUMN IF NOT EXISTS \"DisclosurePlayed\" boolean NOT NULL DEFAULT false");
        // Add UpdatedAt column if upgrading from an older schema
        await escrowCtx.Database.ExecuteSqlRawAsync(
            "ALTER TABLE escrow.ivr_call_logs ADD COLUMN IF NOT EXISTS \"UpdatedAt\" timestamp with time zone NOT NULL DEFAULT NOW()");
        await escrowCtx.Database.ExecuteSqlRawAsync(@"CREATE INDEX IF NOT EXISTS IX_ivr_call_logs_DeliveryRecordId ON escrow.ivr_call_logs (""DeliveryRecordId"")");
        await escrowCtx.Database.ExecuteSqlRawAsync(@"CREATE INDEX IF NOT EXISTS IX_ivr_call_logs_ProviderCallSid ON escrow.ivr_call_logs (""ProviderCallSid"")");
        await escrowCtx.Database.ExecuteSqlRawAsync(@"CREATE INDEX IF NOT EXISTS IX_ivr_call_logs_CreatedAt ON escrow.ivr_call_logs (""CreatedAt"")");

        await escrowCtx.Database.ExecuteSqlRawAsync(@"
            CREATE TABLE IF NOT EXISTS escrow.ivr_rate_limit_counters (
                ""Id"" uuid NOT NULL, ""WindowStart"" timestamp with time zone NOT NULL,
                ""WindowType"" integer NOT NULL, ""CallCount"" integer NOT NULL DEFAULT 0,
                ""MismatchCount"" integer NOT NULL DEFAULT 0,
                ""CreatedAt"" timestamp with time zone NOT NULL, ""UpdatedAt"" timestamp with time zone NOT NULL,
                PRIMARY KEY (""Id""))");
        await escrowCtx.Database.ExecuteSqlRawAsync(@"CREATE INDEX IF NOT EXISTS IX_ivr_rate_limit_counters_WindowStart_WindowType ON escrow.ivr_rate_limit_counters (""WindowStart"", ""WindowType"")");

        // ── Telephony Cost Log Table ──
        await escrowCtx.Database.ExecuteSqlRawAsync(@"
            CREATE TABLE IF NOT EXISTS escrow.telephony_cost_logs (
                ""Id"" uuid NOT NULL, ""DeliveryRecordId"" uuid NOT NULL, ""CallSid"" character varying(100) NOT NULL,
                ""Provider"" character varying(50) NOT NULL, ""Leg"" integer NOT NULL,
                ""CallDurationMs"" integer NOT NULL DEFAULT 0, ""EstimatedCost"" numeric(18,4) NOT NULL,
                ""ActualCost"" numeric(18,4), ""Currency"" character varying(3) NOT NULL DEFAULT 'NGN',
                ""RatePerMinute"" numeric(18,4) NOT NULL DEFAULT 0, ""Status"" integer NOT NULL DEFAULT 0,
                ""Notes"" character varying(500),
                ""CreatedAt"" timestamp with time zone NOT NULL, ""UpdatedAt"" timestamp with time zone NOT NULL,
                PRIMARY KEY (""Id""),
                CONSTRAINT FK_telephony_cost_logs_delivery_records_DeliveryRecordId FOREIGN KEY (""DeliveryRecordId"") REFERENCES escrow.delivery_records(""Id"") ON DELETE CASCADE)");
        await escrowCtx.Database.ExecuteSqlRawAsync(@"CREATE INDEX IF NOT EXISTS IX_telephony_cost_logs_DeliveryRecordId ON escrow.telephony_cost_logs (""DeliveryRecordId"")");
        await escrowCtx.Database.ExecuteSqlRawAsync(@"CREATE INDEX IF NOT EXISTS IX_telephony_cost_logs_CallSid ON escrow.telephony_cost_logs (""CallSid"")");
        await escrowCtx.Database.ExecuteSqlRawAsync(@"CREATE INDEX IF NOT EXISTS IX_telephony_cost_logs_Provider ON escrow.telephony_cost_logs (""Provider"")");
        await escrowCtx.Database.ExecuteSqlRawAsync(@"CREATE INDEX IF NOT EXISTS IX_telephony_cost_logs_CreatedAt ON escrow.telephony_cost_logs (""CreatedAt"")");
        Log.Information("Telephony cost logs table bootstrapped");

        // IVR column upgrades
        await escrowCtx.Database.ExecuteSqlRawAsync(@"ALTER TABLE escrow.delivery_records ADD COLUMN IF NOT EXISTS ""FullCodeHash"" character varying(64)");
        await escrowCtx.Database.ExecuteSqlRawAsync(@"ALTER TABLE escrow.delivery_records ADD COLUMN IF NOT EXISTS ""SellerPin"" character varying(6)");
        await escrowCtx.Database.ExecuteSqlRawAsync(@"ALTER TABLE escrow.delivery_records ALTER COLUMN ""SellerPin"" TYPE character varying(6)");
        await escrowCtx.Database.ExecuteSqlRawAsync(@"ALTER TABLE escrow.delivery_records ALTER COLUMN ""BuyerPin"" TYPE character varying(6)");
        await escrowCtx.Database.ExecuteSqlRawAsync(@"ALTER TABLE escrow.delivery_records ADD COLUMN IF NOT EXISTS ""BuyerPin"" character varying(4)");
        await escrowCtx.Database.ExecuteSqlRawAsync(@"ALTER TABLE escrow.delivery_records ADD COLUMN IF NOT EXISTS ""DispatchAttemptCount"" integer NOT NULL DEFAULT 0");
        await escrowCtx.Database.ExecuteSqlRawAsync(@"ALTER TABLE escrow.delivery_records ADD COLUMN IF NOT EXISTS ""DeliveryAttemptCount"" integer NOT NULL DEFAULT 0");
        await escrowCtx.Database.ExecuteSqlRawAsync(@"ALTER TABLE escrow.delivery_records ADD COLUMN IF NOT EXISTS ""DispatchCallSid"" character varying(100)");
        await escrowCtx.Database.ExecuteSqlRawAsync(@"ALTER TABLE escrow.delivery_records ADD COLUMN IF NOT EXISTS ""DeliveryCallSid"" character varying(100)");
        await escrowCtx.Database.ExecuteSqlRawAsync(@"ALTER TABLE escrow.delivery_records ADD COLUMN IF NOT EXISTS ""DispatchCallRecordingUrl"" character varying(1000)");
        await escrowCtx.Database.ExecuteSqlRawAsync(@"ALTER TABLE escrow.delivery_records ADD COLUMN IF NOT EXISTS ""DeliveryCallRecordingUrl"" character varying(1000)");
        await escrowCtx.Database.ExecuteSqlRawAsync(@"ALTER TABLE escrow.delivery_records ADD COLUMN IF NOT EXISTS ""DispatchConfirmedAt"" timestamp with time zone");
        await escrowCtx.Database.ExecuteSqlRawAsync(@"ALTER TABLE escrow.delivery_records ADD COLUMN IF NOT EXISTS ""LockedReason"" character varying(200)");
        await escrowCtx.Database.ExecuteSqlRawAsync(@"ALTER TABLE escrow.delivery_records ADD COLUMN IF NOT EXISTS ""ReissuedFromId"" uuid");
        await escrowCtx.Database.ExecuteSqlRawAsync(@"ALTER TABLE escrow.delivery_records ADD COLUMN IF NOT EXISTS ""ReissueCount"" integer NOT NULL DEFAULT 0");
        await escrowCtx.Database.ExecuteSqlRawAsync(@"ALTER TABLE escrow.delivery_records ADD COLUMN IF NOT EXISTS ""FormalCourierDeliveryType"" character varying(50)");
        await escrowCtx.Database.ExecuteSqlRawAsync(@"ALTER TABLE escrow.delivery_records ADD COLUMN IF NOT EXISTS ""BeforeOpeningPhotoUrl"" character varying(1000)");
        await escrowCtx.Database.ExecuteSqlRawAsync(@"ALTER TABLE escrow.delivery_records ADD COLUMN IF NOT EXISTS ""BeforeOpeningPhotoUploadedAt"" timestamp with time zone");
        await escrowCtx.Database.ExecuteSqlRawAsync(@"ALTER TABLE escrow.delivery_records ADD COLUMN IF NOT EXISTS ""AfterOpeningPhotoUrl"" character varying(1000)");
        await escrowCtx.Database.ExecuteSqlRawAsync(@"ALTER TABLE escrow.delivery_records ADD COLUMN IF NOT EXISTS ""AfterOpeningPhotoUploadedAt"" timestamp with time zone");
        await escrowCtx.Database.ExecuteSqlRawAsync(@"ALTER TABLE escrow.delivery_records ADD COLUMN IF NOT EXISTS ""InspectionNoticeAgreed"" boolean NOT NULL DEFAULT false");
        await escrowCtx.Database.ExecuteSqlRawAsync(@"ALTER TABLE escrow.delivery_records ADD COLUMN IF NOT EXISTS ""InspectionNoticeAgreedAt"" timestamp with time zone");
        Log.Information("Delivery/Return/Rider/IVR tables bootstrapped");
    }
    catch (Exception ex) { Log.Warning(ex, "Could not bootstrap delivery/IVR tables (expected in test environment)"); }

    // ── Session Management Tables Bootstrap ──
    try
    {
        var identityCtx = scope.ServiceProvider.GetRequiredService<PayGuard.Identity.Infrastructure.IdentityDbContext>();
        await identityCtx.Database.ExecuteSqlRawAsync(@"
            CREATE TABLE IF NOT EXISTS identity.user_sessions (
                ""Id"" uuid NOT NULL, ""UserId"" uuid NOT NULL, ""Status"" character varying(30) NOT NULL,
                ""DeviceLabel"" character varying(200), ""IpAddress"" character varying(50),
                ""UserAgent"" character varying(500),
                ""CreatedAt"" timestamp with time zone NOT NULL, ""LastActivityAt"" timestamp with time zone NOT NULL,
                ""IdleExpiresAt"" timestamp with time zone, ""AbsoluteExpiresAt"" timestamp with time zone,
                ""RevokedAt"" timestamp with time zone, ""RevokedBy"" character varying(50),
                ""RevocationReason"" character varying(500), ""RefreshTokenFamilyId"" character varying(64),
                ""RefreshTokenVersion"" integer NOT NULL DEFAULT 1, ""RefreshTokenHash"" character varying(128),
                ""CurrentJti"" character varying(64), ""DeviceFingerprintHash"" character varying(64),
                PRIMARY KEY (""Id""),
                CONSTRAINT FK_user_sessions_users_UserId FOREIGN KEY (""UserId"") REFERENCES identity.""AspNetUsers""(""Id"") ON DELETE CASCADE)");
        await identityCtx.Database.ExecuteSqlRawAsync(@"ALTER TABLE identity.user_sessions ADD COLUMN IF NOT EXISTS ""DeviceFingerprintHash"" character varying(64)");
        await identityCtx.Database.ExecuteSqlRawAsync(@"CREATE UNIQUE INDEX IF NOT EXISTS IX_user_sessions_user_id_active ON identity.user_sessions (""UserId"") WHERE ""Status"" = 'Active'");
        await identityCtx.Database.ExecuteSqlRawAsync(@"CREATE INDEX IF NOT EXISTS IX_user_sessions_UserId ON identity.user_sessions (""UserId"")");
        await identityCtx.Database.ExecuteSqlRawAsync(@"CREATE INDEX IF NOT EXISTS IX_user_sessions_Status ON identity.user_sessions (""Status"")");

        await identityCtx.Database.ExecuteSqlRawAsync(@"
            CREATE TABLE IF NOT EXISTS identity.session_event_logs (
                ""Id"" uuid NOT NULL, ""SessionId"" uuid NOT NULL, ""UserId"" uuid NOT NULL,
                ""EventType"" character varying(40) NOT NULL, ""Metadata"" character varying(2000),
                ""CreatedAt"" timestamp with time zone NOT NULL, PRIMARY KEY (""Id""))");
        await identityCtx.Database.ExecuteSqlRawAsync(@"CREATE INDEX IF NOT EXISTS IX_session_event_logs_SessionId ON identity.session_event_logs (""SessionId"")");
        await identityCtx.Database.ExecuteSqlRawAsync(@"CREATE INDEX IF NOT EXISTS IX_session_event_logs_UserId ON identity.session_event_logs (""UserId"")");
        await identityCtx.Database.ExecuteSqlRawAsync(@"CREATE INDEX IF NOT EXISTS IX_session_event_logs_CreatedAt ON identity.session_event_logs (""CreatedAt"")");

        await identityCtx.Database.ExecuteSqlRawAsync(@"
            CREATE TABLE IF NOT EXISTS identity.refresh_token_usage_log (
                ""Id"" uuid NOT NULL, ""SessionId"" uuid, ""TokenFamilyId"" character varying(64) NOT NULL,
                ""Jti"" character varying(64), ""UsedAt"" timestamp with time zone NOT NULL,
                ""IpAddress"" character varying(50), ""Result"" integer NOT NULL DEFAULT 0, PRIMARY KEY (""Id""))");
        await identityCtx.Database.ExecuteSqlRawAsync(@"CREATE INDEX IF NOT EXISTS IX_refresh_token_usage_log_SessionId ON identity.refresh_token_usage_log (""SessionId"")");
        await identityCtx.Database.ExecuteSqlRawAsync(@"CREATE INDEX IF NOT EXISTS IX_refresh_token_usage_log_TokenFamilyId ON identity.refresh_token_usage_log (""TokenFamilyId"")");
        await identityCtx.Database.ExecuteSqlRawAsync(@"CREATE INDEX IF NOT EXISTS IX_refresh_token_usage_log_UsedAt ON identity.refresh_token_usage_log (""UsedAt"")");
        Log.Information("Session management tables bootstrapped");
    }
    catch (Exception ex) { Log.Warning(ex, "Could not bootstrap session management tables (expected in test environment)"); }

    // ── Trust Score Tables Bootstrap ──
    try
    {
        var scoringCtx = scope.ServiceProvider.GetRequiredService<PayGuard.Identity.Infrastructure.IdentityDbContext>();
        await scoringCtx.Database.ExecuteSqlRawAsync(@"CREATE SCHEMA IF NOT EXISTS scoring");
        await scoringCtx.Database.ExecuteSqlRawAsync(@"
            CREATE TABLE IF NOT EXISTS scoring.trust_score_snapshots (
                ""UserId"" uuid NOT NULL, ""StandingScore"" integer NOT NULL, ""StandingTier"" integer NOT NULL,
                ""DisplayedStandingTier"" integer NOT NULL, ""ExperienceLevel"" integer NOT NULL,
                ""TotalCompletedTransactions"" integer NOT NULL DEFAULT 0, ""AccountAgeDays"" integer NOT NULL DEFAULT 0,
                ""Trend"" integer NOT NULL DEFAULT 0, ""LastComputedAt"" timestamp with time zone NOT NULL,
                ""ScoringConfigVersionId"" uuid NOT NULL,
                PRIMARY KEY (""UserId""),
                CONSTRAINT FK_trust_score_snapshots_users_UserId FOREIGN KEY (""UserId"") REFERENCES identity.""AspNetUsers""(""Id"") ON DELETE CASCADE)");
        await scoringCtx.Database.ExecuteSqlRawAsync(@"
            CREATE TABLE IF NOT EXISTS scoring.trust_score_event_ledger (
                ""Id"" uuid NOT NULL, ""UserId"" uuid NOT NULL, ""EventType"" integer NOT NULL,
                ""RawScoreDelta"" numeric(8,2) NOT NULL, ""AppliedScoreDelta"" numeric(8,2) NOT NULL,
                ""RunningStandingScoreAfter"" integer NOT NULL, ""RunningDisplayedTierAfter"" integer NOT NULL,
                ""DisputeSeverity"" integer, ""RelatedTransactionId"" uuid, ""RelatedDisputeId"" uuid,
                ""ScoringConfigVersionId"" uuid NOT NULL, ""AdminActorId"" uuid,
                ""ReasonText"" character varying(500) NOT NULL, ""CreatedAt"" timestamp with time zone NOT NULL,
                PRIMARY KEY (""Id""),
                CONSTRAINT FK_trust_score_event_ledger_users_UserId FOREIGN KEY (""UserId"") REFERENCES identity.""AspNetUsers""(""Id"") ON DELETE CASCADE)");
        await scoringCtx.Database.ExecuteSqlRawAsync(@"CREATE INDEX IF NOT EXISTS IX_trust_score_event_ledger_UserId ON scoring.trust_score_event_ledger (""UserId"")");
        await scoringCtx.Database.ExecuteSqlRawAsync(@"CREATE INDEX IF NOT EXISTS IX_trust_score_event_ledger_CreatedAt ON scoring.trust_score_event_ledger (""CreatedAt"")");
        await scoringCtx.Database.ExecuteSqlRawAsync(@"CREATE INDEX IF NOT EXISTS IX_trust_score_event_ledger_EventType ON scoring.trust_score_event_ledger (""EventType"")");

        await scoringCtx.Database.ExecuteSqlRawAsync(@"
            CREATE TABLE IF NOT EXISTS scoring.scoring_config_versions (
                ""Id"" uuid NOT NULL, ""VersionLabel"" character varying(100) NOT NULL,
                ""DefaultNewUserScore"" integer NOT NULL DEFAULT 50, ""RollingWindowTransactionCount"" integer NOT NULL DEFAULT 30,
                ""RollingWindowDays"" integer NOT NULL DEFAULT 90, ""VolumeModifierMax"" numeric(5,2) NOT NULL DEFAULT 0.50,
                ""DisputeMaxPenalty"" integer NOT NULL DEFAULT 60, ""DisputeCurveK"" numeric(5,3) NOT NULL DEFAULT 0.500,
                ""SeverityMinorQualityComplaint"" numeric(5,2) NOT NULL DEFAULT 0.50, ""SeverityItemNotAsDescribed"" numeric(5,2) NOT NULL DEFAULT 1.00,
                ""SeverityNonDeliveryConfirmed"" numeric(5,2) NOT NULL DEFAULT 1.75, ""SeverityConfirmedFraud"" numeric(5,2) NOT NULL DEFAULT 3.00,
                ""ExperienceDampeningFloor"" numeric(5,2) NOT NULL DEFAULT 0.70, ""ExperienceDampeningDecayRate"" numeric(5,2) NOT NULL DEFAULT 0.15,
                ""KycBoostValue"" integer NOT NULL DEFAULT 10,
                ""TierPoorMax"" integer NOT NULL DEFAULT 29, ""TierFairMax"" integer NOT NULL DEFAULT 54,
                ""TierGoodMax"" integer NOT NULL DEFAULT 74, ""TierStrongMax"" integer NOT NULL DEFAULT 89,
                ""HysteresisBand"" integer NOT NULL DEFAULT 2, ""MaxTierDropPerSingleEvent"" integer NOT NULL DEFAULT 1,
                ""ExperienceNewMax"" integer NOT NULL DEFAULT 4, ""ExperienceDevelopingMax"" integer NOT NULL DEFAULT 49,
                ""ExperienceExperiencedMax"" integer NOT NULL DEFAULT 499,
                ""EffectiveFrom"" timestamp with time zone NOT NULL, ""EffectiveTo"" timestamp with time zone,
                ""CreatedBy"" uuid NOT NULL, ""ApprovedBy"" uuid, ""CreatedAt"" timestamp with time zone NOT NULL,
                PRIMARY KEY (""Id""))");
        await scoringCtx.Database.ExecuteSqlRawAsync(@"CREATE UNIQUE INDEX IF NOT EXISTS IX_scoring_config_versions_VersionLabel ON scoring.scoring_config_versions (""VersionLabel"")");
        await scoringCtx.Database.ExecuteSqlRawAsync(@"CREATE INDEX IF NOT EXISTS IX_scoring_config_versions_EffectiveFrom ON scoring.scoring_config_versions (""EffectiveFrom"")");
        await scoringCtx.Database.ExecuteSqlRawAsync(@"
                INSERT INTO scoring.scoring_config_versions (
                    ""Id"", ""VersionLabel"", ""DefaultNewUserScore"", ""RollingWindowTransactionCount"", ""RollingWindowDays"",
                    ""VolumeModifierMax"", ""DisputeMaxPenalty"", ""DisputeCurveK"",
                    ""SeverityMinorQualityComplaint"", ""SeverityItemNotAsDescribed"", ""SeverityNonDeliveryConfirmed"", ""SeverityConfirmedFraud"",
                    ""ExperienceDampeningFloor"", ""ExperienceDampeningDecayRate"", ""KycBoostValue"",
                    ""TierPoorMax"", ""TierFairMax"", ""TierGoodMax"", ""TierStrongMax"", ""HysteresisBand"", ""MaxTierDropPerSingleEvent"",
                    ""ExperienceNewMax"", ""ExperienceDevelopingMax"", ""ExperienceExperiencedMax"",
                    ""EffectiveFrom"", ""CreatedBy"", ""ApprovedBy"", ""CreatedAt""
                ) VALUES (
                    '00000000-0000-0000-0000-000000000000', 'v1.0-initial', 50, 30, 90,
                    0.50, 60, 0.500, 0.50, 1.00, 1.75, 3.00, 0.70, 0.15, 10,
                    29, 54, 74, 89, 2, 1, 4, 49, 499,
                    '2026-01-01 00:00:00+00', '00000000-0000-0000-0000-000000000000',
                    '00000000-0000-0000-0000-000000000000', NOW()
                ) ON CONFLICT (""VersionLabel"") DO NOTHING");

        var disputeCtx2 = scope.ServiceProvider.GetRequiredService<PayGuard.Dispute.Infrastructure.DisputeDbContext>();
        await disputeCtx2.Database.ExecuteSqlRawAsync(@"
            CREATE TABLE IF NOT EXISTS dispute.dispute_fault_links (
                ""Id"" uuid NOT NULL, ""DisputeId"" uuid NOT NULL, ""UserId"" uuid NOT NULL,
                ""FaultParty"" integer NOT NULL, ""Severity"" integer NOT NULL,
                ""ResolutionDate"" timestamp with time zone NOT NULL, ""AppliedToScore"" boolean NOT NULL DEFAULT false,
                ""CreatedAt"" timestamp with time zone NOT NULL,
                PRIMARY KEY (""Id""),
                CONSTRAINT FK_dispute_fault_links_disputes_DisputeId FOREIGN KEY (""DisputeId"") REFERENCES dispute.disputes(""Id"") ON DELETE CASCADE)");
        await disputeCtx2.Database.ExecuteSqlRawAsync(@"CREATE UNIQUE INDEX IF NOT EXISTS IX_dispute_fault_links_DisputeId ON dispute.dispute_fault_links (""DisputeId"")");
        await disputeCtx2.Database.ExecuteSqlRawAsync(@"CREATE INDEX IF NOT EXISTS IX_dispute_fault_links_UserId ON dispute.dispute_fault_links (""UserId"")");
        await disputeCtx2.Database.ExecuteSqlRawAsync(@"CREATE INDEX IF NOT EXISTS IX_dispute_fault_links_AppliedToScore ON dispute.dispute_fault_links (""AppliedToScore"")");
        Log.Information("Trust score tables bootstrapped");

        await scoringCtx.Database.ExecuteSqlRawAsync(@"
            CREATE TABLE IF NOT EXISTS scoring.score_appeals (
                ""Id"" uuid NOT NULL, ""UserId"" uuid NOT NULL, ""RelatedEventId"" uuid NOT NULL,
                ""Status"" integer NOT NULL DEFAULT 0, ""UserStatement"" character varying(2000) NOT NULL,
                ""AdminNotes"" character varying(1000), ""ResolvedBy"" uuid,
                ""CreatedAt"" timestamp with time zone NOT NULL, ""ResolvedAt"" timestamp with time zone,
                PRIMARY KEY (""Id""),
                CONSTRAINT FK_score_appeals_users_UserId FOREIGN KEY (""UserId"") REFERENCES identity.""AspNetUsers""(""Id"") ON DELETE CASCADE,
                CONSTRAINT FK_score_appeals_ledger_RelatedEventId FOREIGN KEY (""RelatedEventId"") REFERENCES scoring.trust_score_event_ledger(""Id"") ON DELETE CASCADE)");
        await scoringCtx.Database.ExecuteSqlRawAsync(@"CREATE INDEX IF NOT EXISTS IX_score_appeals_UserId ON scoring.score_appeals (""UserId"")");
        await scoringCtx.Database.ExecuteSqlRawAsync(@"CREATE INDEX IF NOT EXISTS IX_score_appeals_Status ON scoring.score_appeals (""Status"")");
        await scoringCtx.Database.ExecuteSqlRawAsync(@"CREATE INDEX IF NOT EXISTS IX_score_appeals_RelatedEventId ON scoring.score_appeals (""RelatedEventId"")");
        Log.Information("Score appeal table bootstrapped");
    }
    catch (Exception ex) { Log.Warning(ex, "Could not bootstrap trust score tables (expected in test environment)"); }

    // ── Rule Definitions Table Bootstrap ──
    try
    {
        var escrowCtx2 = scope.ServiceProvider.GetRequiredService<PayGuard.Escrow.Infrastructure.EscrowDbContext>();
        await escrowCtx2.Database.ExecuteSqlRawAsync(@"
            CREATE TABLE IF NOT EXISTS escrow.rule_definitions (
                ""Id"" uuid NOT NULL,
                ""Label"" character varying(200) NOT NULL,
                ""FromStatusCode"" integer NOT NULL,
                ""TransitionName"" character varying(50) NOT NULL,
                ""ToStatusCode"" integer NOT NULL,
                ""IsEnabled"" boolean NOT NULL DEFAULT false,
                ""IsOverride"" boolean NOT NULL DEFAULT false,
                ""Notes"" character varying(500),
                ""UpdatedBy"" uuid NOT NULL,
                ""CreatedAt"" timestamp with time zone NOT NULL,
                ""UpdatedAt"" timestamp with time zone NOT NULL,
                PRIMARY KEY (""Id""))");
        await escrowCtx2.Database.ExecuteSqlRawAsync(@"CREATE INDEX IF NOT EXISTS IX_rule_definitions_FromStatusCode_TransitionName
            ON escrow.rule_definitions (""FromStatusCode"", ""TransitionName"") WHERE ""IsEnabled"" = true");
        Log.Information("Rule definitions table bootstrapped");
    }
    catch (Exception ex) { Log.Warning(ex, "Could not bootstrap rule_definitions table"); }

    // ── Mock Mode Config Bootstrap ──
    try
    {
        var adminCtx = scope.ServiceProvider.GetRequiredService<PayGuard.Admin.Infrastructure.AdminDbContext>();
        await adminCtx.Database.ExecuteSqlRawAsync(@"CREATE SCHEMA IF NOT EXISTS admin");
        // Ensure system_configurations has all columns required by the entity
        await adminCtx.Database.ExecuteSqlRawAsync(
            "ALTER TABLE admin.system_configurations ADD COLUMN IF NOT EXISTS \"Category\" integer NOT NULL DEFAULT 0");
        await adminCtx.Database.ExecuteSqlRawAsync(
            "ALTER TABLE admin.system_configurations ADD COLUMN IF NOT EXISTS \"Tier\" integer NOT NULL DEFAULT 1");
        await adminCtx.Database.ExecuteSqlRawAsync(
            "ALTER TABLE admin.system_configurations ADD COLUMN IF NOT EXISTS \"ValueType\" integer NOT NULL DEFAULT 0");
        await adminCtx.Database.ExecuteSqlRawAsync(
            "ALTER TABLE admin.system_configurations ADD COLUMN IF NOT EXISTS \"IsSecret\" boolean NOT NULL DEFAULT false");
        await adminCtx.Database.ExecuteSqlRawAsync(
            "ALTER TABLE admin.system_configurations ADD COLUMN IF NOT EXISTS \"Version\" integer NOT NULL DEFAULT 1");
        await adminCtx.Database.ExecuteSqlRawAsync(
            "ALTER TABLE admin.system_configurations ADD COLUMN IF NOT EXISTS \"UpdatedBy\" uuid");
        Log.Information("SystemConfiguration columns bootstrapped");

        // Ensure AspNetUsers has all ApplicationUser columns required by the entity
        await adminCtx.Database.ExecuteSqlRawAsync(@"
            ALTER TABLE identity.""AspNetUsers""
                ADD COLUMN IF NOT EXISTS ""FirstName"" text NOT NULL DEFAULT '',
                ADD COLUMN IF NOT EXISTS ""LastName"" text NOT NULL DEFAULT '',
                ADD COLUMN IF NOT EXISTS ""Username"" text,
                ADD COLUMN IF NOT EXISTS ""DeviceId"" text,
                ADD COLUMN IF NOT EXISTS ""KYCStatus"" integer NOT NULL DEFAULT 0,
                ADD COLUMN IF NOT EXISTS ""TrustScore"" numeric(18,2) NOT NULL DEFAULT 0,
                ADD COLUMN IF NOT EXISTS ""BuyerTrustScore"" numeric(18,2) NOT NULL DEFAULT 0,
                ADD COLUMN IF NOT EXISTS ""KybVerified"" boolean NOT NULL DEFAULT false,
                ADD COLUMN IF NOT EXISTS ""EmailVerified"" boolean NOT NULL DEFAULT false,
                ADD COLUMN IF NOT EXISTS ""PhoneVerified"" boolean NOT NULL DEFAULT false,
                ADD COLUMN IF NOT EXISTS ""CreatedAt"" timestamp with time zone NOT NULL DEFAULT NOW(),
                ADD COLUMN IF NOT EXISTS ""LastLoginAt"" timestamp with time zone,
                ADD COLUMN IF NOT EXISTS ""UserType"" integer NOT NULL DEFAULT 0,
                ADD COLUMN IF NOT EXISTS ""NinVerified"" boolean NOT NULL DEFAULT false,
                ADD COLUMN IF NOT EXISTS ""NinVerificationRef"" text,
                ADD COLUMN IF NOT EXISTS ""BvnVerified"" boolean NOT NULL DEFAULT false,
                ADD COLUMN IF NOT EXISTS ""BvnVerificationRef"" text,
                ADD COLUMN IF NOT EXISTS ""FaceMatched"" boolean NOT NULL DEFAULT false,
                ADD COLUMN IF NOT EXISTS ""FaceMatchRef"" text,
                ADD COLUMN IF NOT EXISTS ""NinVerifiedOptimized"" boolean NOT NULL DEFAULT false,
                ADD COLUMN IF NOT EXISTS ""BvnVerifiedOptimized"" boolean NOT NULL DEFAULT false,
                ADD COLUMN IF NOT EXISTS ""NinHash"" character varying(64),
                ADD COLUMN IF NOT EXISTS ""BankName"" text,
                ADD COLUMN IF NOT EXISTS ""BankAccountNumber"" text,
                ADD COLUMN IF NOT EXISTS ""BankAccountNumberHash"" character varying(64),
                ADD COLUMN IF NOT EXISTS ""BankAccountName"" text,
                ADD COLUMN IF NOT EXISTS ""BankVerificationRef"" text,
                ADD COLUMN IF NOT EXISTS ""MustChangePassword"" boolean NOT NULL DEFAULT false");
        await adminCtx.Database.ExecuteSqlRawAsync(
            @"CREATE UNIQUE INDEX IF NOT EXISTS ""IX_AspNetUsers_NinHash"" ON identity.""AspNetUsers"" (""NinHash"") WHERE ""NinHash"" IS NOT NULL");
        Log.Information("AspNetUsers ApplicationUser columns bootstrapped");

        await adminCtx.Database.ExecuteSqlRawAsync(@"
            INSERT INTO admin.system_configurations (""Id"", ""Key"", ""Value"", ""Description"", ""CreatedAt"", ""UpdatedAt"")
            VALUES (gen_random_uuid(), 'mock.enabled', 'true',
                'Global mock mode toggle: when enabled, all external services (Paystack, Prembly, IVR) auto-approve',
                NOW(), NOW()) ON CONFLICT (""Key"") DO NOTHING");
        Log.Information("Mock mode config bootstrapped (mock.enabled = true)");

        var mockDefaults = new[]
        {
            ("mock.default_buyer_email", "alice@test.com", "Default buyer email for mock e2e escrow flow"),
            ("mock.default_seller_email", "bob@test.com", "Default seller email for mock e2e escrow flow"),
            ("mock.default_amount", "50000", "Default transaction amount (NGN) for mock e2e escrow flow"),
            ("mock.default_description", "Mock Item — iPhone 14 Pro Max 256GB", "Default item description for mock e2e escrow flow"),
            ("mock.default_rider_name", "Emeka Nwosu (Mock Rider)", "Default rider name for mock e2e escrow flow"),
            ("mock.default_rider_phone", "08051234569", "Default rider phone for mock e2e escrow flow"),
            ("mock.step_delay_ms", "0", "Delay (ms) between each step of the mock e2e flow"),
            ("mock.auto_refresh", "true", "Auto-refresh dashboard after mock e2e flow completes"),
        };
        foreach (var (key, value, description) in mockDefaults)
        {
            await adminCtx.Database.ExecuteSqlRawAsync(
                "INSERT INTO admin.system_configurations (\"Id\", \"Key\", \"Value\", \"Description\", \"CreatedAt\", \"UpdatedAt\") " +
                "VALUES (gen_random_uuid(), {0}, {1}, {2}, NOW(), NOW()) " +
                "ON CONFLICT (\"Key\") DO NOTHING", key, value, description);
        }
        Log.Information("Mock E2E default config values bootstrapped (8 keys)");
    }
    catch (Exception ex) { Log.Warning(ex, "Could not bootstrap mock mode config (expected in test environment)"); }
}

app.UseMiddleware<CorrelationIdMiddleware>();
app.UseMiddleware<ApiVersioningMiddleware>();
app.UseMiddleware<SecurityHeadersMiddleware>();
app.UseMiddleware<ExceptionHandlingMiddleware>();
app.UseMiddleware<RequestLoggingMiddleware>();
app.UseMiddleware<VpnDetectionMiddleware>();
app.UseMiddleware<LockdownMiddleware>();
app.UseDefaultFiles();
app.UseStaticFiles();
if (!app.Environment.IsProduction())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}
app.UseRateLimiter();
app.UseCors("PayGuardCors");
app.UseAuthentication();
app.UseAuthorization();
app.UseMiddleware<UserAuditLoggingMiddleware>();
app.MapControllers();
if (!app.Environment.IsDevelopment() && !app.Environment.IsStaging()
    && string.Equals(builder.Configuration["Mock:Enabled"], "true", StringComparison.OrdinalIgnoreCase))
    Log.Warning("Mock endpoints (/api/v1/mock, /api/v1/delivery/mock-enter-dtmf) are ENABLED outside Development/Staging (Mock:Enabled=true). Ensure this is intended.");
app.MapHub<TransactionHub>("/hubs/transaction");
app.MapHub<NotificationHub>("/hubs/notification");
app.MapHub<DisputeChatHub>("/hubs/dispute-chat");
app.MapHealthChecks("/api/health/ready", new Microsoft.AspNetCore.Diagnostics.HealthChecks.HealthCheckOptions
{
    // Per-dependency detail (name, status, description, duration, exception data) so an
    // operator — or a compose healthcheck log — can see WHICH dependency failed instead of
    // a bare 503. Status codes stay 200/503 by overall status.
    ResponseWriter = async (context, report) =>
    {
        context.Response.ContentType = "application/json";
        var payload = new
        {
            status = report.Status.ToString(),
            totalDurationMs = report.TotalDuration.TotalMilliseconds,
            entries = report.Entries.OrderBy(e => e.Key).ToDictionary(
                e => e.Key,
                e => new
                {
                    status = e.Value.Status.ToString(),
                    description = e.Value.Description,
                    durationMs = e.Value.Duration.TotalMilliseconds,
                    error = e.Value.Exception?.Message
                })
        };
        await context.Response.WriteAsJsonAsync(payload);
    }
});

// Client-side routes get the SPA shell, but unknown /api/** paths must answer a JSON 404.
// The shell is a cacheable 200 with an HTML body, which an API client cannot distinguish
// from a real answer — the mobile lockdown banner read that fallback as "no lockdown active"
// when it hit a server that predated the status endpoint (see
// src/PayGuard.Mobile/__tests__/LockdownStatus.test.ts).
app.MapFallback(async context =>
{
    if (context.Request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase))
    {
        context.Response.StatusCode = StatusCodes.Status404NotFound;
        context.Response.ContentType = "application/json";
        await context.Response.WriteAsJsonAsync(new
        {
            error = "Not Found",
            message = "No such API endpoint.",
            code = "API_ENDPOINT_NOT_FOUND",
            timestamp = DateTime.UtcNow
        });
        return;
    }

    var shell = app.Environment.WebRootFileProvider.GetFileInfo("app/index.html");
    if (!shell.Exists || shell.PhysicalPath is null)
    {
        context.Response.StatusCode = StatusCodes.Status404NotFound;
        return;
    }

    // The shell must revalidate: it references content-hashed bundles, so a cached copy
    // keeps serving the previous deploy's asset names.
    context.Response.Headers["Cache-Control"] = "no-cache, no-store, must-revalidate";
    context.Response.ContentType = "text/html; charset=utf-8";
    await context.Response.SendFileAsync(shell.PhysicalPath);
});

static async Task SeedRolesAsync(RoleManager<IdentityRole<Guid>> roleManager)
{
    foreach (var role in Enum.GetNames<UserRole>())
    {
        if (!await roleManager.RoleExistsAsync(role))
            await roleManager.CreateAsync(new IdentityRole<Guid> { Id = Guid.NewGuid(), Name = role, NormalizedName = role.ToUpperInvariant(), ConcurrencyStamp = Guid.NewGuid().ToString("N") });
    }
}

try
{
    Log.Information("PayGuard starting up");
    app.Run();
}
// Rethrow in non-production hosts (integration tests drive this entry point via
// WebApplicationFactory): swallowing the exception here leaves the factory with
// only a secondary ObjectDisposedException, hiding the real startup failure.
catch (Exception ex) when (app.Environment.IsProduction() || !string.Equals(
    Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT"), "Test", StringComparison.OrdinalIgnoreCase))
{
    Log.Fatal(ex, "PayGuard failed to start");
}
finally { Log.CloseAndFlush(); }

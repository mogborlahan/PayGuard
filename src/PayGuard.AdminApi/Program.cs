using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using System.Collections.Concurrent;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.IdentityModel.Tokens;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using PayGuard.Admin;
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
using PayGuard.Admin.Application;
using PayGuard.Admin.Domain;
using PayGuard.Admin.Infrastructure;
using PayGuard.Admin.Infrastructure.Logging;
using PayGuard.AdminApi.Authorization;
using PayGuard.AdminApi.Controllers;
using PayGuard.AdminApi.Hubs;
using PayGuard.AdminApi.Infrastructure;
using PayGuard.AdminApi.Middleware;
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
    .Enrich.WithProperty("Application", "PayGuard.AdminApi")
    .Enrich.WithProperty("Environment", builder.Environment.EnvironmentName)
    .WriteTo.Sink(new ErrorEventSink(errorEventQueue, ErrorSource.AdminApi));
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

// Add database-backed configuration provider
var dbConnString = builder.Configuration.GetConnectionString("Default");
if (!string.IsNullOrEmpty(dbConnString))
    ((Microsoft.Extensions.Configuration.IConfigurationBuilder)builder.Configuration)
        .Add(new AdminDbConfigurationSource(dbConnString));

builder.Services.Configure<HostOptions>(options =>
{
    // Fail fast in Production only: previously Ignore everywhere, which let background
    // services die SILENTLY. StopHost crashes the process so the container restart
    // policy + orchestrator alerting surface the failure. Non-production keeps Ignore —
    // dev/test environments routinely have infra (Redis/RabbitMQ) down and must not
    // have the whole host killed by a background service retry loop.
    options.BackgroundServiceExceptionBehavior = builder.Environment.IsProduction()
        ? BackgroundServiceExceptionBehavior.StopHost
        : BackgroundServiceExceptionBehavior.Ignore;
});

builder.Services.AddControllers(options =>
{
    options.Conventions.Add(new VersionPrefixConvention());
    options.Filters.Add<MustChangePasswordFilter>();
    options.Filters.Add<ErrorResponseFormatFilter>();
});
// Raw HttpClient for the admin evidence-integrity verify endpoint (re-download + re-hash).
builder.Services.AddHttpClient();
builder.Services.AddEndpointsApiExplorer();
if (!builder.Environment.IsProduction())
{
    builder.Services.AddSwaggerGen(options =>
    {
        options.SwaggerDoc("v1", new()
        {
            Title = "PayGuard Admin API", Version = "v1",
            Description = "Internal admin API for PayGuard escrow platform",
            Contact = new() { Name = "PayGuard Admin", Email = "admin@payguard.com" }
        });
        options.AddServer(new Microsoft.OpenApi.OpenApiServer { Url = "http://localhost:5002", Description = "Local development" });
        options.AddSecurityDefinition("Bearer", new Microsoft.OpenApi.OpenApiSecurityScheme
        {
            Name = "Authorization", In = Microsoft.OpenApi.ParameterLocation.Header,
            Type = Microsoft.OpenApi.SecuritySchemeType.Http, Scheme = "bearer",
            BearerFormat = "JWT",
            Description = "Enter your admin JWT token from /api/v1/admin/auth/login"
        });
        options.AddSecurityRequirement(doc => new Microsoft.OpenApi.OpenApiSecurityRequirement
        {
            { new Microsoft.OpenApi.OpenApiSecuritySchemeReference("Bearer"), new List<string>() }
        });
    });
}

var jwtSecret = builder.Configuration["Jwt:Secret"] ?? string.Empty;
const string placeholderSecret = "replace-with-your-super-secret-key-at-least-32-characters";
var invalidJwtSecret = string.IsNullOrEmpty(jwtSecret) || jwtSecret.Length < 32 ||
    string.Equals(jwtSecret, placeholderSecret, StringComparison.OrdinalIgnoreCase);
if (invalidJwtSecret)
{
    if (builder.Environment.IsProduction())
    {
        Log.Fatal("JWT Secret is missing, too short, or still the placeholder value. Set a real secret before starting the Admin API.");
        Log.CloseAndFlush();
        Environment.Exit(1);
    }
    Log.Warning("JWT Secret is missing, too short, or the placeholder value. Authentication will fail until a real secret is configured (e.g. JWT__SECRET in .env).");
}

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
                if (string.IsNullOrEmpty(jti))
                {
                    var warningLogger = context.HttpContext.RequestServices.GetRequiredService<ILogger<Program>>();
                    warningLogger.LogWarning("PG_AUTHREJECT jwt={ReqPath} reason=missing-or-mapped-jti claims={Claims}",
                        context.HttpContext.Request.Path, string.Join(",", context.Principal?.Claims.Select(c => c.Type) ?? Enumerable.Empty<string>()));
                    context.Fail("Token missing required jti claim"); return;
                }
                var blacklistService = context.HttpContext.RequestServices.GetRequiredService<ITokenBlacklistService>();
                if (await blacklistService.IsJwtBlacklistedAsync(jti))
                {
                    var jwtLogger = context.HttpContext.RequestServices.GetRequiredService<ILogger<Program>>();
                    jwtLogger.LogWarning("PG_AUTHREJECT jti={Jti} reason=jwt-blacklisted", jti);
                    context.Fail("Token has been revoked"); return;
                }
                // The JwtBearer handler's default inbound claim map renames "sub" to
                // ClaimTypes.NameIdentifier, so the raw "sub" claim is absent here.
                // Reading both keeps the user-blacklist + session checks live — without
                // this, session revocation never invalidated live access tokens.
                var subClaim = context.Principal?.FindFirst(ClaimTypes.NameIdentifier)?.Value
                    ?? context.Principal?.FindFirst(JwtRegisteredClaimNames.Sub)?.Value;
                if (!string.IsNullOrEmpty(subClaim) && Guid.TryParse(subClaim, out var userId))
                {
                    if (await blacklistService.IsUserBlacklistedAsync(userId))
                    {
                        var ublLogger = context.HttpContext.RequestServices.GetRequiredService<ILogger<Program>>();
                        ublLogger.LogWarning("PG_AUTHREJECT user={UserId} jti={Jti} reason=user-blacklisted", userId, jti);
                        context.Fail("User tokens have been revoked. Please log in again.");
                    }
                    try
                    {
                        var sessionCache = context.HttpContext.RequestServices
                            .GetRequiredService<PayGuard.Identity.Infrastructure.RedisSessionCacheService>();
                        var sessionEntry = await sessionCache.GetSessionByJtiAsync(jti);
                        var logger = context.HttpContext.RequestServices.GetRequiredService<ILogger<Program>>();
                        if (sessionEntry is null || !sessionEntry.IsValid)
                        {
                            logger.LogWarning("PG_AUTHREJECT user={UserId} jti={Jti} status={Status} reason={Reason}",
                                userId, jti,
                                sessionEntry?.Status ?? "NO_ENTRY",
                                sessionEntry is null ? "session-not-found" : "session-invalid");
                            context.Fail("Session has been terminated. Please log in again.");
                        }
                    }
                    catch (Exception ex)
                    {
                        var logger = context.HttpContext.RequestServices.GetRequiredService<ILogger<Program>>();
                        logger.LogWarning(ex, "Session validation skipped (non-critical)");
                    }
                }
            },
            OnAuthenticationFailed = async context =>
            {
                var logger = context.HttpContext.RequestServices.GetRequiredService<ILogger<Program>>();
                logger.LogWarning("PG_CRYPTOFAIL path={Path} error={Error}",
                    context.HttpContext.Request.Path, context.Exception?.Message);
            }
        };
    });

builder.Services.AddAuthorization(options =>
{
    // Portal-access gate for back-office roles. Every action on every controller it guards also
    // carries its own permission policy (verified: zero actions rely on this alone), so adding a
    // role here admits it to the host and nothing more — what it can actually do is still decided
    // by the per-action permissions. ConfigApprover is included so the partial approver can reach
    // the dashboard, the config view and the approvals queue; its four permissions refuse it
    // everywhere else.
    options.AddPolicy("AdminOnly", policy => policy.RequireRole("SuperAdmin", "SupportAgent", "Admin", "ConfigApprover"));
    options.AddPolicy("SeniorAdminOnly", policy => policy.RequireRole("SuperAdmin"));
    options.AddAdminPermissionPolicies();
});

builder.Services.AddSingleton<IConnectionMultiplexer>(sp =>
{
    var config = builder.Configuration.GetConnectionString("Redis");
    return ConnectionMultiplexer.Connect(config!);
});
builder.Services.AddScoped<ITokenBlacklistService, RedisTokenBlacklistService>();
builder.Services.AddScoped<RedisTokenBlacklistService>();
builder.Services.AddScoped<IDistributedLockService, RedisDistributedLockService>();
builder.Services.AddSignalR();

var otlpEndpoint = builder.Configuration["Otlp:Endpoint"];
var useOtlp = !string.IsNullOrEmpty(otlpEndpoint);
builder.Services.AddOpenTelemetry()
    .ConfigureResource(resource => resource.AddService("PayGuard.AdminApi", serviceVersion: "1.0.0"))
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
    options.AddPolicy("AdminApiCors", policy =>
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
    options.AddFixedWindowLimiter("Global", opt => { opt.PermitLimit = 300; opt.Window = TimeSpan.FromMinutes(1); opt.QueueProcessingOrder = QueueProcessingOrder.OldestFirst; opt.QueueLimit = 0; });
    options.AddFixedWindowLimiter("AdminLogin", opt => { opt.PermitLimit = 10; opt.Window = TimeSpan.FromMinutes(1); opt.QueueProcessingOrder = QueueProcessingOrder.OldestFirst; opt.QueueLimit = 0; });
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
        catch (Exception ex) { return Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult.Unhealthy($"PostgreSQL: {ex.Message}"); }
    })
    // Immutable audit store — if this is down, tamper-proof audit entries are lost
    .AddCheck<PayGuard.Admin.Infrastructure.ImmuDbHealthCheck>("immudb");

builder.Services.AddEscrowModule(builder.Configuration);
builder.Services.AddIdentityModule(builder.Configuration);
// AddIdentity registers the Identity.Application cookie scheme and, unless
// re-asserted, makes it the DEFAULT scheme — so [Authorize] endpoints would
// challenge with cookies and ignore the Bearer JWT the admin app sends (a 401
// on every authenticated request). Re-assert JWT Bearer as the default AFTER
// Identity is registered to restore token-based auth for admin endpoints.
builder.Services.AddAuthentication(options =>
{
    options.DefaultScheme = JwtBearerDefaults.AuthenticationScheme;
    options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
    options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
});
builder.Services.AddKYCModule(builder.Configuration);
builder.Services.AddDisputeModule(builder.Configuration);
builder.Services.AddAdminModule(builder.Configuration);
builder.Services.AddPaymentsModule(builder.Configuration);
builder.Services.AddNotificationsModule(builder.Configuration);
builder.Services.AddErrorEventPersisting(errorEventQueue);
builder.Services.AddScoped<DashboardService>();
builder.Services.AddScoped<UserSessionAdminService>();
builder.Services.AddScoped<TrustScoreEventService>();
builder.Services.AddScoped<ConsolidatedAuditService>();
builder.Services.AddScoped<DependencyHealthMonitor>();
builder.Services.AddSingleton<UserConnectionTracker>();
builder.Services.AddSingleton<ConfigChangeNotifier>();
builder.Services.AddHostedService<ConfigChangeListenerService>();
builder.Services.AddHostedService<AdminSessionRevocationListener>();
builder.Services.AddHostedService<BreakGlassExpiryService>();
builder.Services.AddHostedService<AuditChainIntegrityWorker>(); // scheduled audit hash-chain verification (AUDIT_TRAIL_ARCHITECTURE §6)
builder.Services.AddHostedService<PayGuard.Identity.Infrastructure.SessionExpiryService>();

// Adapter selectors with write delegates
builder.Services.AddScoped<IAdapterSelector<IPaymentProviderAdapter>>(sp =>
{
    var adapters = sp.GetRequiredService<IEnumerable<IPaymentProviderAdapter>>();
    var configProvider = sp.GetRequiredService<AdapterConfigurationProvider>();
    var logger = sp.GetRequiredService<ILogger<ConfigDrivenAdapterSelector<IPaymentProviderAdapter>>>();
    var configService = sp.GetRequiredService<ConfigurationService>();
    return new ConfigDrivenAdapterSelector<IPaymentProviderAdapter>(
        adapters, a => a.ProviderName,
        async a => { var h = await a.GetHealthStatusAsync(); return h.IsHealthy; },
        configProvider, logger, configPrefix: "payment", defaultProvider: "paystack",
        writeConfig: async (key, value) =>
        {
            var result = await configService.SetConfigurationAsync(new SetConfigurationCommand(key, value, $"Adapter config change: {key}", Guid.Empty));
            if (result.IsFailure) logger.LogWarning("Failed to persist adapter config {Key}: {Error}", key, result.Error);
        });
});

builder.Services.AddScoped<IAdapterSelector<IIdentityVendorAdapter>>(sp =>
{
    var adapters = sp.GetRequiredService<IEnumerable<IIdentityVendorAdapter>>();
    var configProvider = sp.GetRequiredService<AdapterConfigurationProvider>();
    var logger = sp.GetRequiredService<ILogger<ConfigDrivenAdapterSelector<IIdentityVendorAdapter>>>();
    var configService = sp.GetRequiredService<ConfigurationService>();
    return new ConfigDrivenAdapterSelector<IIdentityVendorAdapter>(
        adapters, a => a.VendorName,
        async a => { try { return await a.CheckHealthAsync(); } catch { return false; } },
        configProvider, logger, configPrefix: "identity", defaultProvider: "Prembly",
        writeConfig: async (key, value) =>
        {
            var result = await configService.SetConfigurationAsync(new SetConfigurationCommand(key, value, $"Identity adapter config change: {key}", Guid.Empty));
            if (result.IsFailure) logger.LogWarning("Failed to persist identity adapter config {Key}: {Error}", key, result.Error);
        });
});

builder.Services.AddScoped<IAdapterSelector<IIvrGateway>>(sp =>
{
    var adapters = sp.GetRequiredService<IEnumerable<IIvrGateway>>();
    var configProvider = sp.GetRequiredService<AdapterConfigurationProvider>();
    var logger = sp.GetRequiredService<ILogger<ConfigDrivenAdapterSelector<IIvrGateway>>>();
    var configService = sp.GetRequiredService<ConfigurationService>();
    return new ConfigDrivenAdapterSelector<IIvrGateway>(
        // NOTE: the WebRTC subclass must be matched BEFORE the base Asterisk gateway
        // (C# type patterns match derived types against the base pattern too).
        adapters, a => a switch { AfricaTalkingVoiceGateway => "africastalking", TwilioVoiceGateway => "twilio", AsteriskWebRtcGateway => AsteriskWebRtcGateway.ProviderName, AsteriskIvrGateway => AsteriskIvrGateway.ProviderName, _ => "mock" },
        async a => { try { return true; } catch { return false; } },
        configProvider, logger, configPrefix: "ivr", defaultProvider: "africastalking",
        writeConfig: async (key, value) =>
        {
            var result = await configService.SetConfigurationAsync(new SetConfigurationCommand(key, value, $"IVR adapter config change: {key}", Guid.Empty));
            if (result.IsFailure) logger.LogWarning("Failed to persist IVR adapter config {Key}: {Error}", key, result.Error);
        });
});

// Email adapter selector — routes IEmailService through the active provider so devs can
// switch to Mailpit (local SMTP capture) for email testing from the Admin → Adapters UI.
// Providers: mailgun, sendgrid, mock (log-only), mailpit (docker SMTP capture).
builder.Services.AddSingleton<IAdapterSelector<IEmailService>>(sp =>
{
    var adapters = sp.GetRequiredService<IEnumerable<IEmailService>>();
    var configProvider = sp.GetRequiredService<AdapterConfigurationProvider>();
    var logger = sp.GetRequiredService<ILogger<ConfigDrivenAdapterSelector<IEmailService>>>();
    return new ConfigDrivenAdapterSelector<IEmailService>(
        adapters,
        a => a switch { MailgunEmailService => "mailgun", SendGridEmailService => "sendgrid", MockEmailService => "mock", _ => "mailpit" },
        async a => { try { return true; } catch { return false; } },
        configProvider, logger, configPrefix: "email", defaultProvider: "mailgun",
        writeConfig: async (key, value) =>
        {
            // ConfigurationService is SCOPED while this selector is a SINGLETON, so it
            // must never be resolved from the root provider at factory time — that would
            // throw "Cannot resolve scoped service ... from root provider" (InvalidOperationException),
            // which the exception middleware surfaces as a 409 CONFLICT and breaks the
            // entire Adapters page on load. Resolve it per-write through a fresh scope.
            using var scope = sp.CreateScope();
            var configService = scope.ServiceProvider.GetRequiredService<ConfigurationService>();
            var result = await configService.SetConfigurationAsync(new SetConfigurationCommand(key, value, $"Email adapter config change: {key}", Guid.Empty));
            if (result.IsFailure) logger.LogWarning("Failed to persist email adapter config {Key}: {Error}", key, result.Error);
        });
});

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();

    // Bootstrap UserType column first
    try
    {
        var identityCtx = scope.ServiceProvider.GetRequiredService<PayGuard.Identity.Infrastructure.IdentityDbContext>();
        await identityCtx.Database.ExecuteSqlRawAsync("ALTER TABLE identity.\"AspNetUsers\" ADD COLUMN IF NOT EXISTS \"UserType\" integer NOT NULL DEFAULT 0");
        Log.Information("UserType column bootstrapped on AspNetUsers");
        try
        {
            await identityCtx.Database.ExecuteSqlRawAsync("ALTER TABLE identity.\"AspNetUsers\" ADD COLUMN IF NOT EXISTS \"DeviceId\" text");
            await identityCtx.Database.ExecuteSqlRawAsync("ALTER TABLE identity.\"AspNetUsers\" ADD COLUMN IF NOT EXISTS \"Username\" text");
            await identityCtx.Database.ExecuteSqlRawAsync("ALTER TABLE identity.\"AspNetUsers\" ADD COLUMN IF NOT EXISTS \"NinVerified\" boolean NOT NULL DEFAULT false");
            await identityCtx.Database.ExecuteSqlRawAsync("ALTER TABLE identity.\"AspNetUsers\" ADD COLUMN IF NOT EXISTS \"BvnVerified\" boolean NOT NULL DEFAULT false");
            await identityCtx.Database.ExecuteSqlRawAsync("ALTER TABLE identity.\"AspNetUsers\" ADD COLUMN IF NOT EXISTS \"FaceMatched\" boolean NOT NULL DEFAULT false");
            await identityCtx.Database.ExecuteSqlRawAsync("ALTER TABLE identity.\"AspNetUsers\" ADD COLUMN IF NOT EXISTS \"NinHash\" character varying(64)");
            await identityCtx.Database.ExecuteSqlRawAsync("ALTER TABLE identity.\"AspNetUsers\" ADD COLUMN IF NOT EXISTS \"BankName\" text");
            await identityCtx.Database.ExecuteSqlRawAsync("ALTER TABLE identity.\"AspNetUsers\" ADD COLUMN IF NOT EXISTS \"BankAccountNumber\" text");
            await identityCtx.Database.ExecuteSqlRawAsync("ALTER TABLE identity.\"AspNetUsers\" ADD COLUMN IF NOT EXISTS \"BankAccountNumberHash\" character varying(64)");
            await identityCtx.Database.ExecuteSqlRawAsync("ALTER TABLE identity.\"AspNetUsers\" ADD COLUMN IF NOT EXISTS \"BankAccountName\" text");
            await identityCtx.Database.ExecuteSqlRawAsync("ALTER TABLE identity.\"AspNetUsers\" ADD COLUMN IF NOT EXISTS \"KybVerified\" boolean NOT NULL DEFAULT false");
            await identityCtx.Database.ExecuteSqlRawAsync("ALTER TABLE identity.\"AspNetUsers\" ADD COLUMN IF NOT EXISTS \"MustChangePassword\" boolean NOT NULL DEFAULT false");
            // Columns added by recent EF migrations (2026-07-21 KYC optimization flags)
            await identityCtx.Database.ExecuteSqlRawAsync("ALTER TABLE identity.\"AspNetUsers\" ADD COLUMN IF NOT EXISTS \"NinVerifiedOptimized\" boolean NOT NULL DEFAULT false");
            await identityCtx.Database.ExecuteSqlRawAsync("ALTER TABLE identity.\"AspNetUsers\" ADD COLUMN IF NOT EXISTS \"BvnVerifiedOptimized\" boolean NOT NULL DEFAULT false");
            // Columns added by 2026-08-07 AddConsentAcceptance migration
            await identityCtx.Database.ExecuteSqlRawAsync("ALTER TABLE identity.\"AspNetUsers\" ADD COLUMN IF NOT EXISTS \"AcceptedContractVersion\" character varying(20)");
            await identityCtx.Database.ExecuteSqlRawAsync("ALTER TABLE identity.\"AspNetUsers\" ADD COLUMN IF NOT EXISTS \"ContractAcceptedAtUtc\" timestamp with time zone");
            await identityCtx.Database.ExecuteSqlRawAsync("CREATE UNIQUE INDEX IF NOT EXISTS \"IX_AspNetUsers_NinHash\" ON identity.\"AspNetUsers\" (\"NinHash\") WHERE \"NinHash\" IS NOT NULL");
            Log.Information("KYC component columns bootstrapped on AspNetUsers");
        }
        catch (Exception ex) { Log.Warning(ex, "Could not bootstrap KYC component columns"); }
    }
    catch (Exception ex) { Log.Warning(ex, "Could not bootstrap UserType column"); }

    // Bootstrap consent_acceptances table (added by AddConsentAcceptance migration)
    try
    {
        var identityCtx2 = scope.ServiceProvider.GetRequiredService<PayGuard.Identity.Infrastructure.IdentityDbContext>();
        // Mirrors the exact schema of the AddConsentAcceptance migration (20260807011436):
        // EF-named PK/FK constraints and the migration's indexes, so the web startup
        // migration reconciler can baseline this table instead of leaving it pending.
        await identityCtx2.Database.ExecuteSqlRawAsync(@"CREATE TABLE IF NOT EXISTS identity.consent_acceptances (
                ""Id"" uuid NOT NULL,
                ""UserId"" uuid NOT NULL,
                ""ContractVersion"" character varying(20) NOT NULL,
                ""AcceptedAtUtc"" timestamp with time zone NOT NULL,
                ""IpAddress"" character varying(50),
                ""UserAgent"" character varying(500),
                CONSTRAINT ""PK_consent_acceptances"" PRIMARY KEY (""Id""),
                CONSTRAINT ""FK_consent_acceptances_AspNetUsers_UserId"" FOREIGN KEY (""UserId"")
                    REFERENCES identity.""AspNetUsers"" (""Id"") ON DELETE CASCADE)");
        await identityCtx2.Database.ExecuteSqlRawAsync("CREATE INDEX IF NOT EXISTS \"IX_consent_acceptances_AcceptedAtUtc\" ON identity.consent_acceptances (\"AcceptedAtUtc\")");
        await identityCtx2.Database.ExecuteSqlRawAsync("CREATE INDEX IF NOT EXISTS \"IX_consent_acceptances_ContractVersion\" ON identity.consent_acceptances (\"ContractVersion\")");
        await identityCtx2.Database.ExecuteSqlRawAsync("CREATE INDEX IF NOT EXISTS \"IX_consent_acceptances_UserId\" ON identity.consent_acceptances (\"UserId\")");
        Log.Information("consent_acceptances table bootstrapped on identity schema");
    }
    catch (Exception ex) { Log.Warning(ex, "Could not bootstrap consent_acceptances table"); }

    // Bootstrap Delivery/Return/Rider tables
    try
    {
        var escrowCtx = scope.ServiceProvider.GetRequiredService<PayGuard.Escrow.Infrastructure.EscrowDbContext>();
        await escrowCtx.Database.ExecuteSqlRawAsync(@"
            CREATE TABLE IF NOT EXISTS escrow.delivery_records (
                ""Id"" uuid NOT NULL, ""TransactionId"" uuid NOT NULL, ""Status"" integer NOT NULL,
                ""DispatchType"" integer NOT NULL, ""RiderOrBusName"" character varying(200) NOT NULL,
                ""RiderOrBusPhone"" character varying(30) NOT NULL, ""PickupStationName"" character varying(200),
                ""PickupStationAddress"" character varying(300), ""FormalCourierName"" character varying(200),
                ""FormalCourierTrackingCode"" character varying(100), ""DeliveryPin"" character varying(6) NOT NULL,
                ""HandoffPhotoUrl"" character varying(1000), ""HandoffPhotoTakenAt"" timestamp with time zone,
                ""DispatchedAt"" timestamp with time zone NOT NULL, ""ConfirmedAt"" timestamp with time zone,
                ""TransactionAmount"" numeric(18,2) NOT NULL, ""PinAttemptCount"" integer NOT NULL DEFAULT 0,
                ""FlaggedForReview"" boolean NOT NULL DEFAULT false,
                ""CreatedAt"" timestamp with time zone NOT NULL, ""UpdatedAt"" timestamp with time zone NOT NULL,
                PRIMARY KEY (""Id""),
                CONSTRAINT FK_delivery_records_transactions_TransactionId FOREIGN KEY (""TransactionId"") REFERENCES escrow.transactions(""Id"") ON DELETE CASCADE)");
        await escrowCtx.Database.ExecuteSqlRawAsync(@"CREATE UNIQUE INDEX IF NOT EXISTS IX_delivery_records_TransactionId ON escrow.delivery_records (""TransactionId"")");

        await escrowCtx.Database.ExecuteSqlRawAsync(@"
            CREATE TABLE IF NOT EXISTS escrow.return_records (
                ""Id"" uuid NOT NULL, ""TransactionId"" uuid NOT NULL, ""DisputeId"" uuid NOT NULL,
                ""Status"" integer NOT NULL, ""FaultParty"" integer NOT NULL, ""CostResponsibility"" integer NOT NULL,
                ""ReturnDeadline"" timestamp with time zone NOT NULL,
                ""RiderOrBusName"" character varying(200) NOT NULL, ""RiderOrBusPhone"" character varying(30) NOT NULL,
                ""ReturnPin"" character varying(6) NOT NULL, ""HandoffPhotoUrl"" character varying(1000) NOT NULL,
                ""DispatchedAt"" timestamp with time zone, ""ConfirmedAt"" timestamp with time zone,
                ""CreatedAt"" timestamp with time zone NOT NULL, ""UpdatedAt"" timestamp with time zone NOT NULL,
                PRIMARY KEY (""Id""),
                CONSTRAINT FK_return_records_transactions_TransactionId FOREIGN KEY (""TransactionId"") REFERENCES escrow.transactions(""Id"") ON DELETE CASCADE)");
        await escrowCtx.Database.ExecuteSqlRawAsync(@"CREATE UNIQUE INDEX IF NOT EXISTS IX_return_records_TransactionId ON escrow.return_records (""TransactionId"")");

        await escrowCtx.Database.ExecuteSqlRawAsync(@"
            CREATE TABLE IF NOT EXISTS escrow.rider_reputation (
                ""Id"" uuid NOT NULL, ""PhoneNumber"" character varying(30) NOT NULL,
                ""TotalDeliveriesCount"" integer NOT NULL DEFAULT 0, ""DisputedDeliveriesCount"" integer NOT NULL DEFAULT 0,
                ""LastUsedAt"" timestamp with time zone, ""FirstSeenAt"" timestamp with time zone NOT NULL,
                ""CreatedAt"" timestamp with time zone NOT NULL, ""UpdatedAt"" timestamp with time zone NOT NULL,
                PRIMARY KEY (""Id""))");
        await escrowCtx.Database.ExecuteSqlRawAsync(@"CREATE UNIQUE INDEX IF NOT EXISTS IX_rider_reputation_PhoneNumber ON escrow.rider_reputation (""PhoneNumber"")");
        Log.Information("Delivery/Return/Rider tables bootstrapped on escrow schema");
    }
    catch (Exception ex) { Log.Warning(ex, "Could not bootstrap Delivery/Return/Rider tables"); }

    // IVR columns on delivery_records
    try
    {
        var escrowCtx = scope.ServiceProvider.GetRequiredService<PayGuard.Escrow.Infrastructure.EscrowDbContext>();
        await escrowCtx.Database.ExecuteSqlRawAsync(@"ALTER TABLE escrow.delivery_records ADD COLUMN IF NOT EXISTS ""FullCodeHash"" character varying(64)");
        await escrowCtx.Database.ExecuteSqlRawAsync(@"ALTER TABLE escrow.delivery_records ADD COLUMN IF NOT EXISTS ""SellerPin"" character varying(4)");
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
        Log.Information("IVR columns bootstrapped on delivery_records");
    }
    catch (Exception ex) { Log.Warning(ex, "Could not bootstrap IVR columns on delivery_records"); }

    // IVR call log table
    try
    {
        var escrowCtx = scope.ServiceProvider.GetRequiredService<PayGuard.Escrow.Infrastructure.EscrowDbContext>();
        await escrowCtx.Database.ExecuteSqlRawAsync(@"
            CREATE TABLE IF NOT EXISTS escrow.ivr_call_logs (
                ""Id"" uuid NOT NULL, ""DeliveryRecordId"" uuid NOT NULL, ""Leg"" integer NOT NULL,
                ""Direction"" integer NOT NULL, ""FromNumber"" character varying(30) NOT NULL,
                ""ToNumber"" character varying(30) NOT NULL, ""DtmfEnteredHash"" character varying(64),
                ""Result"" integer NOT NULL, ""CallDurationMs"" integer, ""ProviderCallSid"" character varying(100),
                ""RecordingUrl"" character varying(1000), ""Notes"" character varying(500),
                ""CreatedAt"" timestamp with time zone NOT NULL,
                PRIMARY KEY (""Id""),
                CONSTRAINT FK_ivr_call_logs_delivery_records_DeliveryRecordId FOREIGN KEY (""DeliveryRecordId"") REFERENCES escrow.delivery_records(""Id"") ON DELETE CASCADE)");
        await escrowCtx.Database.ExecuteSqlRawAsync(@"CREATE INDEX IF NOT EXISTS IX_ivr_call_logs_DeliveryRecordId ON escrow.ivr_call_logs (""DeliveryRecordId"")");
        await escrowCtx.Database.ExecuteSqlRawAsync(@"CREATE INDEX IF NOT EXISTS IX_ivr_call_logs_ProviderCallSid ON escrow.ivr_call_logs (""ProviderCallSid"")");
        await escrowCtx.Database.ExecuteSqlRawAsync(@"CREATE INDEX IF NOT EXISTS IX_ivr_call_logs_CreatedAt ON escrow.ivr_call_logs (""CreatedAt"")");
        // Add DisclosurePlayed column if upgrading from an older schema
        await escrowCtx.Database.ExecuteSqlRawAsync(
            "ALTER TABLE escrow.ivr_call_logs ADD COLUMN IF NOT EXISTS \"DisclosurePlayed\" boolean NOT NULL DEFAULT false");
        // Add UpdatedAt column if upgrading from an older schema
        await escrowCtx.Database.ExecuteSqlRawAsync(
            "ALTER TABLE escrow.ivr_call_logs ADD COLUMN IF NOT EXISTS \"UpdatedAt\" timestamp with time zone NOT NULL DEFAULT NOW()");
        Log.Information("IVR call log table bootstrapped");
    }
    catch (Exception ex) { Log.Warning(ex, "Could not bootstrap IVR call log table"); }

    // IVR rate limit counters
    try
    {
        var escrowCtx = scope.ServiceProvider.GetRequiredService<PayGuard.Escrow.Infrastructure.EscrowDbContext>();
        await escrowCtx.Database.ExecuteSqlRawAsync(@"
            CREATE TABLE IF NOT EXISTS escrow.ivr_rate_limit_counters (
                ""Id"" uuid NOT NULL, ""WindowStart"" timestamp with time zone NOT NULL,
                ""WindowType"" integer NOT NULL, ""CallCount"" integer NOT NULL DEFAULT 0,
                ""MismatchCount"" integer NOT NULL DEFAULT 0,
                ""CreatedAt"" timestamp with time zone NOT NULL, ""UpdatedAt"" timestamp with time zone NOT NULL,
                PRIMARY KEY (""Id""))");
        await escrowCtx.Database.ExecuteSqlRawAsync(@"CREATE INDEX IF NOT EXISTS IX_ivr_rate_limit_counters_WindowStart_WindowType ON escrow.ivr_rate_limit_counters (""WindowStart"", ""WindowType"")");
        Log.Information("IVR rate limit counter table bootstrapped");
    }
    catch (Exception ex) { Log.Warning(ex, "Could not bootstrap IVR rate limit counter table"); }

    // Telephony cost logs
    try
    {
        var escrowCtx = scope.ServiceProvider.GetRequiredService<PayGuard.Escrow.Infrastructure.EscrowDbContext>();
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
    }
    catch (Exception ex) { Log.Warning(ex, "Could not bootstrap telephony cost logs table"); }

    // Ledger Entries Table (append-only financial audit trail)
    try
    {
        var escrowCtx = scope.ServiceProvider.GetRequiredService<PayGuard.Escrow.Infrastructure.EscrowDbContext>();
        await escrowCtx.Database.ExecuteSqlRawAsync(@"
            CREATE TABLE IF NOT EXISTS escrow.ledger_entries (
                ""Id"" uuid NOT NULL, ""TransactionId"" uuid NOT NULL,
                ""EntryType"" integer NOT NULL, ""AmountKobo"" bigint NOT NULL,
                ""BalanceKobo"" bigint NOT NULL, ""ActorId"" uuid NOT NULL,
                ""ExternalReference"" character varying(50),
                ""Reason"" character varying(500),
                ""CreatedAt"" timestamp with time zone NOT NULL,
                ""UpdatedAt"" timestamp with time zone NOT NULL,
                PRIMARY KEY (""Id""))
        ");
        await escrowCtx.Database.ExecuteSqlRawAsync(@"
            CREATE INDEX IF NOT EXISTS IX_ledger_entries_TransactionId
            ON escrow.ledger_entries (""TransactionId"")");
        await escrowCtx.Database.ExecuteSqlRawAsync(@"
            CREATE INDEX IF NOT EXISTS IX_ledger_entries_EntryType
            ON escrow.ledger_entries (""EntryType"")");
        await escrowCtx.Database.ExecuteSqlRawAsync(@"
            CREATE INDEX IF NOT EXISTS IX_ledger_entries_CreatedAt
            ON escrow.ledger_entries (""CreatedAt"")");
        Log.Information("Ledger entries table bootstrapped");
    }
    catch (Exception ex) { Log.Warning(ex, "Could not bootstrap ledger entries table"); }

    // Session Management Tables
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
    catch (Exception ex) { Log.Warning(ex, "Could not bootstrap session management tables"); }

    // Trust Score Tables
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
                ""SeverityMinorQualityComplaint"" numeric(5,2) NOT NULL DEFAULT 0.50,
                ""SeverityItemNotAsDescribed"" numeric(5,2) NOT NULL DEFAULT 1.00,
                ""SeverityNonDeliveryConfirmed"" numeric(5,2) NOT NULL DEFAULT 1.75,
                ""SeverityConfirmedFraud"" numeric(5,2) NOT NULL DEFAULT 3.00,
                ""ExperienceDampeningFloor"" numeric(5,2) NOT NULL DEFAULT 0.70,
                ""ExperienceDampeningDecayRate"" numeric(5,2) NOT NULL DEFAULT 0.15,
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
        Log.Information("Trust score tables bootstrapped");
    }
    catch (Exception ex) { Log.Warning(ex, "Could not bootstrap trust score tables"); }

    // Admin Tables Bootstrap
    try
    {
        var adminCtx = scope.ServiceProvider.GetRequiredService<PayGuard.Admin.Infrastructure.AdminDbContext>();
        await adminCtx.Database.ExecuteSqlRawAsync(@"CREATE SCHEMA IF NOT EXISTS admin");
        await adminCtx.Database.ExecuteSqlRawAsync(@"
            CREATE TABLE IF NOT EXISTS admin.audit_logs (
                ""Id"" uuid NOT NULL, ""AdminId"" uuid NOT NULL, ""Action"" character varying(100) NOT NULL,
                ""EntityType"" character varying(50) NOT NULL, ""EntityId"" character varying(100) NOT NULL,
                ""Details"" character varying(2000), ""CreatedAt"" timestamp with time zone NOT NULL,
                ""ActorType"" character varying(10) NOT NULL DEFAULT 'Admin',
                PRIMARY KEY (""Id""),
                CONSTRAINT FK_audit_logs_users_AdminId FOREIGN KEY (""AdminId"") REFERENCES identity.""AspNetUsers""(""Id"") ON DELETE CASCADE)");
        // Add ActorType column if upgrading from an older schema
        await adminCtx.Database.ExecuteSqlRawAsync(
            "ALTER TABLE admin.audit_logs ADD COLUMN IF NOT EXISTS \"ActorType\" character varying(10) NOT NULL DEFAULT 'Admin'");
        // Add hash chaining columns for tamper detection (added in later migration)
        await adminCtx.Database.ExecuteSqlRawAsync(
            "ALTER TABLE admin.audit_logs ADD COLUMN IF NOT EXISTS \"PreviousHash\" character varying(64)");
        await adminCtx.Database.ExecuteSqlRawAsync(
            "ALTER TABLE admin.audit_logs ADD COLUMN IF NOT EXISTS \"RecordHash\" character varying(64) NOT NULL DEFAULT ''");
        await adminCtx.Database.ExecuteSqlRawAsync(
            "CREATE INDEX IF NOT EXISTS IX_audit_logs_ActorType ON admin.audit_logs (\"ActorType\")");
        await adminCtx.Database.ExecuteSqlRawAsync(@"CREATE INDEX IF NOT EXISTS IX_audit_logs_AdminId ON admin.audit_logs (""AdminId"")");
        await adminCtx.Database.ExecuteSqlRawAsync(@"CREATE INDEX IF NOT EXISTS IX_audit_logs_Action ON admin.audit_logs (""Action"")");
        await adminCtx.Database.ExecuteSqlRawAsync(@"CREATE INDEX IF NOT EXISTS IX_audit_logs_CreatedAt ON admin.audit_logs (""CreatedAt"")");

        await adminCtx.Database.ExecuteSqlRawAsync(@"
            CREATE TABLE IF NOT EXISTS admin.system_configuration_history (
                ""Id"" uuid NOT NULL, ""Key"" character varying(100) NOT NULL,
                ""OldValueMasked"" character varying(2000), ""NewValueMasked"" character varying(2000),
                ""ChangedBy"" uuid NOT NULL, ""ChangedAt"" timestamp with time zone NOT NULL,
                ""Reason"" character varying(1000) NOT NULL, ""Action"" character varying(50) NOT NULL,
                ""NewVersion"" integer NOT NULL,
                ""ApprovalStatus"" integer NOT NULL DEFAULT 0, ""ApprovedBy"" uuid, ""ApprovedAt"" timestamp with time zone,
                PRIMARY KEY (""Id""))");
        await adminCtx.Database.ExecuteSqlRawAsync(@"CREATE INDEX IF NOT EXISTS IX_system_configuration_history_Key ON admin.system_configuration_history (""Key"")");
        await adminCtx.Database.ExecuteSqlRawAsync(@"CREATE INDEX IF NOT EXISTS IX_system_configuration_history_ChangedAt ON admin.system_configuration_history (""ChangedAt"")");
        await adminCtx.Database.ExecuteSqlRawAsync(@"CREATE INDEX IF NOT EXISTS IX_system_configuration_history_ApprovalStatus ON admin.system_configuration_history (""ApprovalStatus"")");

        await adminCtx.Database.ExecuteSqlRawAsync(@"
            CREATE TABLE IF NOT EXISTS admin.approval_requests (
                ""Id"" uuid NOT NULL, ""RequestType"" integer NOT NULL, ""TransactionId"" uuid,
                ""Amount"" numeric(18,2) NOT NULL, ""RequestedBy"" uuid NOT NULL, ""Reason"" character varying(500),
                ""Status"" integer NOT NULL DEFAULT 0, ""ReviewedBy"" uuid, ""ReviewedAt"" timestamp with time zone,
                ""CreatedAt"" timestamp with time zone NOT NULL, PRIMARY KEY (""Id""))");
        await adminCtx.Database.ExecuteSqlRawAsync(@"CREATE INDEX IF NOT EXISTS IX_approval_requests_Status ON admin.approval_requests (""Status"")");
        await adminCtx.Database.ExecuteSqlRawAsync(@"CREATE INDEX IF NOT EXISTS IX_approval_requests_RequestedBy ON admin.approval_requests (""RequestedBy"")");
        await adminCtx.Database.ExecuteSqlRawAsync(
            "ALTER TABLE admin.approval_requests ADD COLUMN IF NOT EXISTS \"RejectionReason\" character varying(500)");
        await adminCtx.Database.ExecuteSqlRawAsync(
            "ALTER TABLE admin.approval_requests ADD COLUMN IF NOT EXISTS \"Notes\" character varying(500)");

        // Break-Glass Access Table
        await adminCtx.Database.ExecuteSqlRawAsync(@"
            CREATE TABLE IF NOT EXISTS admin.break_glass_access (
                ""Id"" uuid NOT NULL, ""RequestedBy"" uuid NOT NULL,
                ""Aspect"" integer NOT NULL, ""Reason"" character varying(1000) NOT NULL,
                ""Status"" integer NOT NULL DEFAULT 0, ""ExpiresAt"" timestamp with time zone NOT NULL,
                ""RevokedBy"" uuid, ""RevocationReason"" character varying(500),
                ""ResolvedAt"" timestamp with time zone, ""IsDrill"" boolean NOT NULL DEFAULT false,
                ""CreatedAt"" timestamp with time zone NOT NULL, ""UpdatedAt"" timestamp with time zone NOT NULL,
                PRIMARY KEY (""Id""))");
        await adminCtx.Database.ExecuteSqlRawAsync(@"CREATE INDEX IF NOT EXISTS IX_break_glass_access_Status ON admin.break_glass_access (""Status"")");
        await adminCtx.Database.ExecuteSqlRawAsync(@"CREATE INDEX IF NOT EXISTS IX_break_glass_access_ExpiresAt ON admin.break_glass_access (""ExpiresAt"")");
        await adminCtx.Database.ExecuteSqlRawAsync(@"CREATE INDEX IF NOT EXISTS IX_break_glass_access_RequestedBy ON admin.break_glass_access (""RequestedBy"")");

        // Error Events Table
        await adminCtx.Database.ExecuteSqlRawAsync(@"
            CREATE TABLE IF NOT EXISTS admin.error_events (
                ""Id"" uuid NOT NULL, ""Source"" integer NOT NULL,
                ""Category"" integer NOT NULL, ""Severity"" integer NOT NULL,
                ""Message"" character varying(2000) NOT NULL,
                ""ExceptionType"" character varying(200),
                ""StackTrace"" text, ""CorrelationId"" character varying(64),
                ""UserId"" uuid, ""HttpStatusCode"" integer,
                ""Metadata"" character varying(4000),
                ""IsResolved"" boolean NOT NULL DEFAULT false,
                ""ResolvedBy"" uuid, ""ResolvedAt"" timestamp with time zone,
                ""FixedAt"" timestamp with time zone,
                ""CreatedAt"" timestamp with time zone NOT NULL,
                ""UpdatedAt"" timestamp with time zone NOT NULL,
                PRIMARY KEY (""Id""))");
        // FixedAt added 2026-09-18 (AddErrorEventFixedAt): when the fix actually landed —
        // distinct from ResolvedAt (bookkeeping) so time-to-fix is measurable. Self-heal
        // for databases created before the migration.
        await adminCtx.Database.ExecuteSqlRawAsync(@"ALTER TABLE admin.error_events ADD COLUMN IF NOT EXISTS ""FixedAt"" timestamp with time zone");
        await adminCtx.Database.ExecuteSqlRawAsync(@"CREATE INDEX IF NOT EXISTS IX_error_events_Severity ON admin.error_events (""Severity"")");
        await adminCtx.Database.ExecuteSqlRawAsync(@"CREATE INDEX IF NOT EXISTS IX_error_events_Source ON admin.error_events (""Source"")");
        await adminCtx.Database.ExecuteSqlRawAsync(@"CREATE INDEX IF NOT EXISTS IX_error_events_Category ON admin.error_events (""Category"")");
        await adminCtx.Database.ExecuteSqlRawAsync(@"CREATE INDEX IF NOT EXISTS IX_error_events_CreatedAt ON admin.error_events (""CreatedAt"")");
        await adminCtx.Database.ExecuteSqlRawAsync(@"CREATE INDEX IF NOT EXISTS IX_error_events_IsResolved ON admin.error_events (""IsResolved"")");
        await adminCtx.Database.ExecuteSqlRawAsync(@"CREATE INDEX IF NOT EXISTS IX_error_events_CorrelationId ON admin.error_events (""CorrelationId"")");

        // Immutable audit outbox + worker heartbeat (mirrors AddImmutableAuditOutbox / AddImmutableAuditWorkerHeartbeat migrations)
        await adminCtx.Database.ExecuteSqlRawAsync(@"
            CREATE TABLE IF NOT EXISTS admin.immutable_audit_outbox (
                ""Id"" uuid NOT NULL, ""AuditLogId"" uuid NOT NULL, ""ActorId"" uuid NOT NULL,
                ""Action"" character varying(100) NOT NULL, ""EntityType"" character varying(50) NOT NULL,
                ""EntityId"" character varying(100) NOT NULL, ""Details"" character varying(2000),
                ""AttemptCount"" integer NOT NULL, ""NextAttemptAtUtc"" timestamp with time zone NOT NULL,
                ""ClaimedAtUtc"" timestamp with time zone, ""DeliveredAtUtc"" timestamp with time zone,
                ""LastError"" character varying(2000), ""CreatedAt"" timestamp with time zone NOT NULL,
                ""UpdatedAt"" timestamp with time zone NOT NULL,
                PRIMARY KEY (""Id""))");
        await adminCtx.Database.ExecuteSqlRawAsync(@"CREATE UNIQUE INDEX IF NOT EXISTS IX_immutable_audit_outbox_AuditLogId ON admin.immutable_audit_outbox (""AuditLogId"")");
        await adminCtx.Database.ExecuteSqlRawAsync(@"CREATE INDEX IF NOT EXISTS IX_immutable_audit_outbox_DeliveredAtUtc_NextAttemptAtUtc ON admin.immutable_audit_outbox (""DeliveredAtUtc"", ""NextAttemptAtUtc"")");
        await adminCtx.Database.ExecuteSqlRawAsync(@"
            CREATE TABLE IF NOT EXISTS admin.immutable_audit_worker_heartbeat (
                ""Id"" integer NOT NULL, ""LastSeenAtUtc"" timestamp with time zone NOT NULL,
                ""ProcessedCount"" bigint NOT NULL, ""DeliveredCount"" bigint NOT NULL,
                ""FailedCount"" bigint NOT NULL, ""LastError"" character varying(2000),
                PRIMARY KEY (""Id""))");
        Log.Information("Admin tables bootstrapped");
    }
    catch (Exception ex) { Log.Warning(ex, "Could not bootstrap admin tables"); }

    // Mock Mode Config Bootstrap
    try
    {
        var adminCtx = scope.ServiceProvider.GetRequiredService<PayGuard.Admin.Infrastructure.AdminDbContext>();

        // Bootstrap missing SystemConfiguration columns if table already exists but lacks them
        try { await adminCtx.Database.ExecuteSqlRawAsync(@"
            ALTER TABLE admin.system_configurations ADD COLUMN IF NOT EXISTS ""Category"" integer NOT NULL DEFAULT 0;
            ALTER TABLE admin.system_configurations ADD COLUMN IF NOT EXISTS ""Tier"" integer NOT NULL DEFAULT 1;
            ALTER TABLE admin.system_configurations ADD COLUMN IF NOT EXISTS ""ValueType"" integer NOT NULL DEFAULT 0;
            ALTER TABLE admin.system_configurations ADD COLUMN IF NOT EXISTS ""IsSecret"" boolean NOT NULL DEFAULT false;
            ALTER TABLE admin.system_configurations ADD COLUMN IF NOT EXISTS ""Version"" integer NOT NULL DEFAULT 1;
            ALTER TABLE admin.system_configurations ADD COLUMN IF NOT EXISTS ""UpdatedBy"" uuid;
        "); } catch (Exception ex) { Log.Warning(ex, "Could not bootstrap SystemConfiguration columns"); }

        await adminCtx.Database.ExecuteSqlRawAsync(@"
            INSERT INTO admin.system_configurations (""Id"", ""Key"", ""Value"", ""Description"", ""CreatedAt"", ""UpdatedAt"")
            VALUES (gen_random_uuid(), 'mock.enabled', 'true',
                'Global mock mode toggle: when enabled, all external services auto-approve',
                NOW(), NOW()) ON CONFLICT (""Key"") DO NOTHING");
        Log.Information("Mock mode config bootstrapped (mock.enabled = true)");

        var mockDefaults = new[]
        {
            ("mock.default_buyer_email", "alice@test.com", "Default buyer email for mock e2e escrow flow"),
            ("mock.default_seller_email", "bob@test.com", "Default seller email for mock e2e escrow flow"),
            ("mock.default_amount", "50000", "Default transaction amount (NGN) for mock e2e escrow flow"),
            ("mock.default_description", "Mock Item — iPhone 14 Pro Max 256GB", "Default item description"),
            ("mock.default_rider_name", "Emeka Nwosu (Mock Rider)", "Default rider name"),
            ("mock.default_rider_phone", "08051234569", "Default rider phone"),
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
    catch (Exception ex) { Log.Warning(ex, "Could not bootstrap mock mode config"); }

    // Rule Definitions Table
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

    // Dispute Tables (dispute.disputes, dispute.dispute_evidence, etc.)
    try
    {
        var disputeCtx = scope.ServiceProvider.GetRequiredService<PayGuard.Dispute.Infrastructure.DisputeDbContext>();
        await disputeCtx.Database.ExecuteSqlRawAsync(@"
            CREATE TABLE IF NOT EXISTS dispute.disputes (
                ""Id"" uuid NOT NULL,
                ""TransactionId"" uuid NOT NULL,
                ""OpenedBy"" uuid NOT NULL,
                ""Reason"" character varying(1000) NOT NULL,
                ""Status"" integer NOT NULL,
                ""ResolvedBy"" uuid,
                ""ResolvedAt"" timestamp with time zone,
                ""Resolution"" character varying(200),
                ""AdminNotes"" character varying(2000),
                ""Severity"" integer,
                ""FaultParty"" integer,
                ""CreatedAt"" timestamp with time zone NOT NULL,
                ""UpdatedAt"" timestamp with time zone NOT NULL,
                PRIMARY KEY (""Id""))");
        await disputeCtx.Database.ExecuteSqlRawAsync(@"CREATE INDEX IF NOT EXISTS IX_disputes_TransactionId ON dispute.disputes (""TransactionId"")");
        await disputeCtx.Database.ExecuteSqlRawAsync(@"CREATE INDEX IF NOT EXISTS IX_disputes_OpenedBy ON dispute.disputes (""OpenedBy"")");
        await disputeCtx.Database.ExecuteSqlRawAsync(@"CREATE INDEX IF NOT EXISTS IX_disputes_Status ON dispute.disputes (""Status"")");
        // Add FaultParty column if upgrading from an older schema
        await disputeCtx.Database.ExecuteSqlRawAsync(
            "ALTER TABLE dispute.disputes ADD COLUMN IF NOT EXISTS \"FaultParty\" integer");
        // Add Severity column if upgrading from an older schema
        await disputeCtx.Database.ExecuteSqlRawAsync(
            "ALTER TABLE dispute.disputes ADD COLUMN IF NOT EXISTS \"Severity\" integer");

        await disputeCtx.Database.ExecuteSqlRawAsync(@"
            CREATE TABLE IF NOT EXISTS dispute.dispute_evidence (
                ""Id"" uuid NOT NULL,
                ""DisputeId"" uuid NOT NULL,
                ""UploadedBy"" uuid NOT NULL,
                ""FileUrl"" character varying(2048) NOT NULL,
                ""Description"" character varying(500),
                ""CreatedAt"" timestamp with time zone NOT NULL,
                PRIMARY KEY (""Id""),
                CONSTRAINT FK_dispute_evidence_disputes_DisputeId FOREIGN KEY (""DisputeId"") REFERENCES dispute.disputes(""Id"") ON DELETE CASCADE)");
        await disputeCtx.Database.ExecuteSqlRawAsync(@"CREATE INDEX IF NOT EXISTS IX_dispute_evidence_DisputeId ON dispute.dispute_evidence (""DisputeId"")");

        await disputeCtx.Database.ExecuteSqlRawAsync(@"
            CREATE TABLE IF NOT EXISTS dispute.dispute_messages (
                ""Id"" uuid NOT NULL,
                ""DisputeId"" uuid NOT NULL,
                ""SenderId"" uuid NOT NULL,
                ""Message"" character varying(5000) NOT NULL,
                ""CreatedAt"" timestamp with time zone NOT NULL,
                PRIMARY KEY (""Id""),
                CONSTRAINT FK_dispute_messages_disputes_DisputeId FOREIGN KEY (""DisputeId"") REFERENCES dispute.disputes(""Id"") ON DELETE CASCADE)");
        await disputeCtx.Database.ExecuteSqlRawAsync(@"CREATE INDEX IF NOT EXISTS IX_dispute_messages_DisputeId ON dispute.dispute_messages (""DisputeId"")");
        await disputeCtx.Database.ExecuteSqlRawAsync(@"CREATE INDEX IF NOT EXISTS IX_dispute_messages_SenderId ON dispute.dispute_messages (""SenderId"")");

        await disputeCtx.Database.ExecuteSqlRawAsync(@"
            CREATE TABLE IF NOT EXISTS dispute.dispute_fault_links (
                ""Id"" uuid NOT NULL,
                ""DisputeId"" uuid NOT NULL,
                ""UserId"" uuid NOT NULL,
                ""FaultParty"" integer NOT NULL,
                ""Severity"" integer NOT NULL,
                ""AppliedToScore"" boolean NOT NULL DEFAULT false,
                ""CreatedAt"" timestamp with time zone NOT NULL,
                ""UpdatedAt"" timestamp with time zone NOT NULL,
                PRIMARY KEY (""Id""),
                CONSTRAINT FK_dispute_fault_links_disputes_DisputeId FOREIGN KEY (""DisputeId"") REFERENCES dispute.disputes(""Id"") ON DELETE CASCADE)");
        await disputeCtx.Database.ExecuteSqlRawAsync(@"CREATE UNIQUE INDEX IF NOT EXISTS IX_dispute_fault_links_DisputeId ON dispute.dispute_fault_links (""DisputeId"")");
        await disputeCtx.Database.ExecuteSqlRawAsync(@"CREATE INDEX IF NOT EXISTS IX_dispute_fault_links_UserId ON dispute.dispute_fault_links (""UserId"")");
        await disputeCtx.Database.ExecuteSqlRawAsync(@"CREATE INDEX IF NOT EXISTS IX_dispute_fault_links_AppliedToScore ON dispute.dispute_fault_links (""AppliedToScore"")");

        // Dispute lifecycle hardening (kept additive — mirrors DisputeLifecycleHardening migration
        // so a fresh boot works even if the AdminApi starts before the Web container applies it)
        foreach (var col in new[]
        {
            "ALTER TABLE dispute.disputes ADD COLUMN IF NOT EXISTS \"Appealed\" boolean NOT NULL DEFAULT false",
            "ALTER TABLE dispute.disputes ADD COLUMN IF NOT EXISTS \"AssignedAdminId\" uuid",
            "ALTER TABLE dispute.disputes ADD COLUMN IF NOT EXISTS \"Escalated\" boolean NOT NULL DEFAULT false",
            "ALTER TABLE dispute.disputes ADD COLUMN IF NOT EXISTS \"EvidenceDeadline\" timestamp with time zone",
            "ALTER TABLE dispute.disputes ADD COLUMN IF NOT EXISTS \"EvidenceMerkleRoot\" character varying(64)",
            "ALTER TABLE dispute.disputes ADD COLUMN IF NOT EXISTS \"ResolutionBuyerBps\" integer",
            "ALTER TABLE dispute.disputes ADD COLUMN IF NOT EXISTS \"ResolutionSellerBps\" integer",
            "ALTER TABLE dispute.disputes ADD COLUMN IF NOT EXISTS \"ResolutionType\" integer",
            "ALTER TABLE dispute.disputes ADD COLUMN IF NOT EXISTS \"SlaDeadline\" timestamp with time zone"
        })
        {
            await disputeCtx.Database.ExecuteSqlRawAsync(col);
        }
        await disputeCtx.Database.ExecuteSqlRawAsync(@"ALTER TABLE dispute.dispute_evidence ADD COLUMN IF NOT EXISTS ""FileHash"" character varying(64)");
        await disputeCtx.Database.ExecuteSqlRawAsync(@"ALTER TABLE dispute.dispute_evidence ADD COLUMN IF NOT EXISTS ""UpdatedAt"" timestamp with time zone");
        await disputeCtx.Database.ExecuteSqlRawAsync(@"ALTER TABLE dispute.dispute_messages ADD COLUMN IF NOT EXISTS ""IsAdminMessage"" boolean NOT NULL DEFAULT false");
        await disputeCtx.Database.ExecuteSqlRawAsync(@"ALTER TABLE dispute.dispute_messages ADD COLUMN IF NOT EXISTS ""SenderRole"" character varying(16) NOT NULL DEFAULT 'USER'");
        await disputeCtx.Database.ExecuteSqlRawAsync(@"ALTER TABLE dispute.dispute_messages ADD COLUMN IF NOT EXISTS ""Flagged"" boolean NOT NULL DEFAULT false");
        await disputeCtx.Database.ExecuteSqlRawAsync(@"ALTER TABLE dispute.dispute_messages ADD COLUMN IF NOT EXISTS ""FlaggedReason"" character varying(500)");
        await disputeCtx.Database.ExecuteSqlRawAsync(@"ALTER TABLE dispute.dispute_messages ADD COLUMN IF NOT EXISTS ""UpdatedAt"" timestamp with time zone");
        await disputeCtx.Database.ExecuteSqlRawAsync(@"CREATE INDEX IF NOT EXISTS IX_dispute_messages_Flagged ON dispute.dispute_messages (""Flagged"")");

        // NOTE (2026-09-13): the legacy "dispute_rulings" bootstrap was removed entirely
        // (CREATE TABLE + indexes). The dispute_rulings table is no longer mapped by
        // DisputeDbContext (the ruling feature moved to dispute_resolution_proposals), and
        // this bootstrap was racing the EF migration chain: it recreated the table with a
        // Postgres-default PK name (dispute_rulings_pkey) that the migration reconciler
        // could neither baseline nor apply (PK_dispute_rulings mismatch), leaving four
        // DisputeDbContext migrations permanently pending. EF migrations now own this
        // schema end-to-end.

        Log.Information("Dispute tables bootstrapped");
    }
    catch (Exception ex) { Log.Warning(ex, "Could not bootstrap dispute tables"); }

    // Rule Definitions Seed
    try
    {
        var escrowCtx2 = scope.ServiceProvider.GetRequiredService<PayGuard.Escrow.Infrastructure.EscrowDbContext>();
        var defaultRules = new[]
        {
            ("Create -> AwaitFunding (fund)", 0, "fund", 2, "Buyer funds the escrow transaction"),
            ("Funded -> InProgress (start_delivery)", 2, "start_delivery", 3, "Seller marks item as shipped"),
            ("InProgress -> Delivered (confirm_delivery)", 3, "confirm_delivery", 4, "Buyer confirms receipt"),
            ("Delivered -> Released (release)", 4, "release", 7, "Funds released to seller"),
            ("Created -> Cancelled (cancel)", 0, "cancel", 9, "Buyer cancels before funding"),
            ("Funded -> Refunded (refund)", 2, "refund", 8, "Buyer requests refund"),
            ("InProgress -> Refunded (refund)", 3, "refund", 8, "Buyer requests refund during delivery"),
            ("Funded -> Disputed (dispute)", 2, "dispute", 5, "Buyer opens dispute"),
            ("InProgress -> Disputed (dispute)", 3, "dispute", 5, "Buyer opens dispute during delivery"),
            ("Delivered -> Released (resolve_seller)", 4, "resolve_seller", 7, "Dispute resolved for seller"),
            ("Delivered -> Refunded (resolve_buyer)", 4, "resolve_buyer", 8, "Dispute resolved for buyer"),
        };
        foreach (var (label, fromCode, transition, toCode, note) in defaultRules)
        {
            var existing = await escrowCtx2.RuleDefinitions
                .Where(r => r.FromStatusCode == fromCode && r.TransitionName == transition)
                .FirstOrDefaultAsync();
            if (existing is null)
                escrowCtx2.RuleDefinitions.Add(new PayGuard.Escrow.Domain.RuleDefinition(
                    label, fromCode, transition, toCode, isEnabled: false, isOverride: false, note, Guid.Empty));
        }
        await escrowCtx2.SaveChangesAsync();
        Log.Information("Default escrow rule definitions seeded ({Count} rules)", defaultRules.Length);
    }
    catch (Exception ex) { Log.Warning(ex, "Could not seed default rule definitions"); }

    // Emergency lockdown bypass token. Seeded EMPTY (no bypass) as a Tier 3 secret so the
    // documented key exists: secretness is not carried on an approval request, so a key that
    // holds a credential cannot be *created* through the config API — the admin UI's
    // "set bypass token" flow would otherwise dead-end in a refused approval. With the row in
    // place, setting and clearing the token both go through maker-checker and the value stays
    // masked on every read path.
    try
    {
        var cfgCtx = scope.ServiceProvider.GetRequiredService<AdminDbContext>();
        await cfgCtx.Database.ExecuteSqlRawAsync(
            "INSERT INTO admin.system_configurations " +
            "(\"Id\", \"Key\", \"Value\", \"Description\", \"Tier\", \"ValueType\", \"IsSecret\", \"Version\", \"Category\", \"CreatedAt\", \"UpdatedAt\") " +
            "VALUES (gen_random_uuid(), 'lockdown.bypass_token', '', " +
            "'Emergency lockdown bypass token (X-Lockdown-Override). Tier 3 — set it through maker-checker; never returned by any API.', " +
            "3, 0, true, 1, 5, NOW(), NOW()) " +
            "ON CONFLICT (\"Key\") DO NOTHING");
        Log.Information("Lockdown bypass token key ensured (lockdown.bypass_token, empty = no bypass, Tier 3 secret)");
    }
    catch (Exception ex) { Log.Warning(ex, "Could not seed the lockdown bypass token config key"); }

    await SeedRolesAsync(roleManager);

    var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
    var configuration = scope.ServiceProvider.GetRequiredService<Microsoft.Extensions.Configuration.IConfiguration>();
    var environment = scope.ServiceProvider.GetRequiredService<Microsoft.Extensions.Hosting.IHostEnvironment>();
    await SeedDefaultAdminAsync(userManager, roleManager, configuration, environment);

    // Provision Dispute resolution admin accounts for every user holding a Disputes.Resolve
    // role, so the DB-enforced dual-control quorum (C3) has valid actors on first boot.
    try
    {
        var disputeRepository = scope.ServiceProvider.GetRequiredService<PayGuard.Dispute.Infrastructure.DisputeRepository>();
        await SeedAdminAccountsAsync(userManager, disputeRepository);
    }
    catch (Exception ex) { Log.Warning(ex, "Could not seed dispute resolution admin accounts"); }
}

// Middleware pipeline — security headers MUST be before static files
// because UseStaticFiles() short-circuits the pipeline, so middlewares
// registered after never see static file responses.
app.UseMiddleware<CorrelationIdMiddleware>();
app.UseMiddleware<ApiVersioningMiddleware>();
app.UseMiddleware<SecurityHeadersMiddleware>();

// Network-level admission control runs BEFORE static files and routing: it guards the whole
// host (the admin SPA bundle included), not just paths that happen to start with "admin" —
// see AdminHostRestrictionMiddleware for why path matching left privileged controllers open.
app.UseMiddleware<AdminHostRestrictionMiddleware>();

// Admin SPA (React/TS): /admin serves the shell from wwwroot/admin-react.
// Requests are rewritten to the admin-react folder BEFORE default/static file
// resolution. The bundle is built from src/PayGuard.AdminWeb — in Docker this
// happens in Dockerfile.admin; locally run `npm run build`, which emits into
// wwwroot/admin-react.
app.Use(async (context, next) =>
{
    var path = context.Request.Path.Value ?? string.Empty;
    if (path == "/admin" || path == "/admin/" || path == "/admin/index.html")
    {
        context.Request.Path = "/admin-react/index.html";
    }
    else if (path.StartsWith("/admin/", StringComparison.Ordinal))
    {
        context.Request.Path = "/admin-react/" + path.Substring("/admin/".Length);
    }
    await next();
});

// Prevent browser caching of admin SPA pages (headers must be set before
// UseStaticFiles since it short-circuits the pipeline)
app.Use(async (context, next) =>
{
    var p = context.Request.Path.Value ?? string.Empty;
    if (p == "/admin-react/index.html" || p == "/" || p == "/admin" || p == "/admin/")
    {
        context.Response.Headers["Cache-Control"] = "no-cache, no-store, must-revalidate";
        context.Response.Headers["Pragma"] = "no-cache";
        context.Response.Headers["Expires"] = "0";
    }
    await next();
});

app.UseDefaultFiles();
app.UseStaticFiles();

app.UseMiddleware<ExceptionHandlingMiddleware>();
app.UseMiddleware<RequestLoggingMiddleware>();
app.UseSwagger();
app.UseSwaggerUI();
app.UseRateLimiter();
app.UseCors("AdminApiCors");
app.UseAuthentication();
app.UseAuthorization();
app.UseMiddleware<AuditLoggingMiddleware>();
app.UseMiddleware<LockdownMiddleware>();
app.MapControllers();
if (!app.Environment.IsDevelopment() && !app.Environment.IsStaging()
    && string.Equals(builder.Configuration["Mock:Enabled"], "true", StringComparison.OrdinalIgnoreCase))
    Log.Warning("Mock endpoints (/api/v1/admin/mock) are ENABLED outside Development/Staging (Mock:Enabled=true). Ensure this is intended.");
app.MapHub<AdminHub>("/hubs/admin");
// Per-dependency detail (name, status, description, duration, error) — same contract as the
// Web host, so an operator can see WHICH dependency failed instead of a bare 503.
app.MapHealthChecks("/api/health/ready", new Microsoft.AspNetCore.Diagnostics.HealthChecks.HealthCheckOptions
{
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

// Same JSON-404 rule as the Web host: an unknown /api/** path must never be answered with the
// SPA shell, which a client reads as a real (200, cacheable, HTML) response.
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

    var shellPath = "admin-react/index.html";
    var shell = app.Environment.WebRootFileProvider.GetFileInfo(shellPath);
    if (!shell.Exists || shell.PhysicalPath is null)
    {
        context.Response.StatusCode = StatusCodes.Status404NotFound;
        return;
    }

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

static async Task SeedDefaultAdminAsync(UserManager<ApplicationUser> userManager, RoleManager<IdentityRole<Guid>> roleManager,
    Microsoft.Extensions.Configuration.IConfiguration configuration,
    Microsoft.Extensions.Hosting.IHostEnvironment environment)
{
    const string adminEmail = "admin@payguard.com";

    // Bootstrap admin password comes from configuration — NO hardcoded fallback.
    // Set Admin:BootstrapPassword in production .env.
    var adminPassword = configuration["Admin:BootstrapPassword"];
    if (string.IsNullOrEmpty(adminPassword))
    {
        // Fail closed in Production: never provision a default admin with a
        // generated (and console-logged) password in prod. Dev/Staging may
        // generate and log a one-time bootstrap password instead.
        if (environment.IsProduction())
        {
            throw new InvalidOperationException(
                "Admin:BootstrapPassword must be configured in Production — refusing to seed " +
                "the default admin with a generated password.");
        }

        adminPassword = AdminController.GenerateStrongPassword();
        // The generated password is logged ONCE at startup so the operator can
        // sign in and rotate it. MustChangePassword is set as a signal to rotate;
        // enforcement is handled by MustChangePasswordFilter + the admin
        // change-password flow (POST /api/v1/admin/auth/change-password).
        Log.Warning("Admin:BootstrapPassword not configured — generated a random bootstrap password " +
                    "for {Email}: {Password}. CHANGE THIS PASSWORD IMMEDIATELY.", adminEmail, adminPassword);
    }

    if (!await roleManager.RoleExistsAsync("SuperAdmin"))
        await roleManager.CreateAsync(new IdentityRole<Guid> { Id = Guid.NewGuid(), Name = "SuperAdmin", NormalizedName = "SUPERADMIN", ConcurrencyStamp = Guid.NewGuid().ToString("N") });

    var existingUser = await userManager.FindByEmailAsync(adminEmail);
    if (existingUser is not null)
    {
        if (existingUser.UserType != UserType.Backend)
        {
            existingUser.UserType = UserType.Backend;
            await userManager.UpdateAsync(existingUser);
        }
        var existingRoles = await userManager.GetRolesAsync(existingUser);
        if (existingRoles.Any(r => r is "SuperAdmin" or "Admin"))
        {
            Log.Information("SuperAdmin already exists, skipping seed");
            return;
        }
        await userManager.AddToRoleAsync(existingUser, "SuperAdmin");
        existingUser.KYCStatus = KYCStatus.Verified;
        existingUser.TrustScore = Math.Max(existingUser.TrustScore, 100);
        existingUser.EmailVerified = true;
        existingUser.PhoneVerified = existingUser.PhoneVerified || !string.IsNullOrEmpty(existingUser.PhoneNumber);
        existingUser.UserType = UserType.Backend;
        await userManager.UpdateAsync(existingUser);
        Log.Warning("Existing user '{Email}' promoted to SuperAdmin. Use the password you registered with to log in.", adminEmail);
        return;
    }

    var existingAdmins = await userManager.GetUsersInRoleAsync("SuperAdmin");
    if (existingAdmins.Count > 0)
    {
        Log.Information("Another SuperAdmin already exists, skipping default seed");
        return;
    }

    var adminUser = new ApplicationUser
    {
        UserName = adminEmail, Email = adminEmail, FirstName = "Super", LastName = "Admin",
        PhoneNumber = "08000000000", EmailVerified = true, PhoneVerified = true,
        KYCStatus = KYCStatus.Verified, TrustScore = 100, CreatedAt = DateTime.UtcNow,
        UserType = UserType.Backend,
        MustChangePassword = true // force password change on first login
    };
    var result = await userManager.CreateAsync(adminUser, adminPassword);
    if (!result.Succeeded)
    {
        Log.Warning("Failed to seed default admin: {Errors}", string.Join("; ", result.Errors.Select(e => e.Description)));
        return;
    }
    await userManager.AddToRoleAsync(adminUser, "SuperAdmin");
    Log.Warning("Default SuperAdmin created: {Email}. MustChangePassword is set — the admin must change the bootstrap password on first login.", adminEmail);
}

// Provisions Dispute resolution admin accounts for every user holding a Disputes.Resolve role
// (SuperAdmin, SupportAgent, legacy Admin). SuperAdmins are seeded as senior (able to act on
// escalated/appealed disputes and meet the higher senior quorum); other roles seed as active
// non-senior. This is the source of truth the dual-control service re-validates against (C3).
static async Task SeedAdminAccountsAsync(
    UserManager<ApplicationUser> userManager,
    PayGuard.Dispute.Infrastructure.DisputeRepository disputeRepository)
{
    var byRole = new (string Role, bool Senior)[]
    {
        ("SuperAdmin", true),
        ("SupportAgent", false),
        ("Admin", false)
    };

    var senior = new HashSet<Guid>();
    var all = new HashSet<Guid>();
    foreach (var (role, isSeniorRole) in byRole)
    {
        IList<ApplicationUser> users;
        try { users = await userManager.GetUsersInRoleAsync(role); }
        catch (Exception ex) { Log.Warning(ex, "Could not enumerate users in role {Role}", role); continue; }
        foreach (var user in users)
        {
            all.Add(user.Id);
            if (isSeniorRole)
                senior.Add(user.Id);
        }
    }

    foreach (var adminId in all)
        await disputeRepository.UpsertAdminAccountAsync(adminId, active: true, isSenior: senior.Contains(adminId));

    Log.Information("Dispute resolution admin accounts seeded for {Count} admins ({Senior} senior)", all.Count, senior.Count);
}

try
{
    Log.Information("PayGuard AdminApi starting up");
    app.Run();
}
catch (Exception ex) { Log.Fatal(ex, "PayGuard AdminApi failed to start"); }
finally { Log.CloseAndFlush(); }

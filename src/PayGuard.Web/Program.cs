using System.IdentityModel.Tokens.Jwt;
using System.Text;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.IdentityModel.Tokens;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using PayGuard.Admin;
using PayGuard.Dispute;
using PayGuard.Escrow;
using PayGuard.Identity;
using PayGuard.Identity.Domain;
using PayGuard.KYC;
using PayGuard.Notifications;
using PayGuard.Payments;
using PayGuard.Shared.Enums;
using PayGuard.Wallet;
using PayGuard.Shared.Abstractions;
using PayGuard.Web.Hubs;
using PayGuard.Web.Infrastructure;
using PayGuard.Web.Middleware;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Serilog;
using StackExchange.Redis;

// Load .env file (if present) BEFORE the builder creates its configuration,
// so environment variables from .env override appsettings.json values.
// Production secrets (DB passwords, API keys) belong in .env, NOT in appsettings.json.
// See .env.example for the required variables.
// Looks first in the project root (CWD), then in the solution root (one level up).
var envFile = new[] { ".env", Path.Combine("..", ".env") }
    .Select(p => Path.GetFullPath(p))
    .FirstOrDefault(File.Exists);

if (envFile is not null)
    DotNetEnv.Env.Load(envFile);

var builder = WebApplication.CreateBuilder(args);

var loggerConfiguration = new LoggerConfiguration()
    .ReadFrom.Configuration(builder.Configuration)
    .Enrich.FromLogContext()
    .Enrich.WithProperty("Application", "PayGuard")
    .Enrich.WithProperty("Environment", builder.Environment.EnvironmentName);

// Seq — only enabled when Seq:ServerUrl is explicitly configured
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

// Built-in [ApiController] model validation handles DataAnnotations attributes automatically.

builder.Services.AddControllersWithViews(options =>
{
    // Prepend api/v1/ to all controller routes
    options.Conventions.Add(new VersionPrefixConvention());
    // Global input sanitization for POST/PUT/PATCH string fields
    options.Filters.Add<InputSanitizationFilter>();
});
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new()
    {
        Title = "PayGuard API",
        Version = "v1",
        Description = "Escrow payment platform API — manages transactions, disputes, KYC verification, wallets, and admin operations.",
        Contact = new()
        {
            Name = "PayGuard Support",
            Email = "support@payguard.com"
        }
    });

    // Add server URL for Postman import compatibility
    options.AddServer(new Microsoft.OpenApi.OpenApiServer
    {
        Url = "http://localhost:5001",
        Description = "Local development"
    });

    // Add JWT Bearer auth definition so Swagger UI shows the Authorize button.
    // Users click 'Authorize' and paste their token to authenticate all requests.
    options.AddSecurityDefinition("Bearer", new Microsoft.OpenApi.OpenApiSecurityScheme
    {
        Name = "Authorization",
        In = Microsoft.OpenApi.ParameterLocation.Header,
        Type = Microsoft.OpenApi.SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
        Description = "Enter your JWT token from login/register"
    });

    // Global security requirement — shows lock icons on all endpoints that need auth.
    // Uses a factory function as required by Swashbuckle 10.x / Microsoft.OpenApi v2 API.
    options.AddSecurityRequirement(doc => new Microsoft.OpenApi.OpenApiSecurityRequirement
    {
        { new Microsoft.OpenApi.OpenApiSecuritySchemeReference("Bearer"), new List<string>() }
    });
});

var jwtSecret = builder.Configuration["Jwt:Secret"]!;
if (string.IsNullOrEmpty(jwtSecret) || jwtSecret.Length < 32)
{
    Log.Warning("JWT Secret is missing or too short. Authentication will fail. Set Jwt:Secret in configuration.");
}

// ── Paystack key validation ───────────────────────────────────────────
var paystackSecretKey = builder.Configuration["Paystack:SecretKey"];
if (string.IsNullOrEmpty(paystackSecretKey))
{
    Log.Warning("Paystack SecretKey is not configured. Payment initialization and webhook validation will fail. Set Paystack:SecretKey in configuration.");
}

var paystackPublicKey = builder.Configuration["Paystack:PublicKey"];
if (string.IsNullOrEmpty(paystackPublicKey))
{
    Log.Information("Paystack PublicKey is not configured. Some client-side payment flows may not work. Set Paystack:PublicKey in configuration if needed.");
}

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = builder.Configuration["Jwt:Issuer"],
            ValidAudience = builder.Configuration["Jwt:Audience"],
            IssuerSigningKey = new SymmetricSecurityKey(
                Encoding.UTF8.GetBytes(jwtSecret))
        };

        // Check JWT blacklist on every authenticated request
        options.Events = new JwtBearerEvents
        {
            OnTokenValidated = async context =>
            {
                var jti = context.Principal?.FindFirst(JwtRegisteredClaimNames.Jti)?.Value;
                if (string.IsNullOrEmpty(jti))
                {
                    context.Fail("Token missing required jti claim");
                    return;
                }

                var blacklistService = context.HttpContext.RequestServices
                    .GetRequiredService<ITokenBlacklistService>();

                // Check individual JWT blacklist (logged out via logout-all)
                if (await blacklistService.IsJwtBlacklistedAsync(jti))
                {
                    context.Fail("Token has been revoked");
                    return;
                }

                // Check user-level blacklist (admin-revoked or account suspended)
                var subClaim = context.Principal?.FindFirst(JwtRegisteredClaimNames.Sub)?.Value;
                if (!string.IsNullOrEmpty(subClaim) && Guid.TryParse(subClaim, out var userId))
                {
                    if (await blacklistService.IsUserBlacklistedAsync(userId))
                    {
                        context.Fail("User tokens have been revoked. Please log in again.");
                    }
                }
            }
        };
    });

builder.Services.AddAuthorization(options =>
{
    // Admin role hierarchy policies — SuperAdmin has all access, others have scoped access.
    // The legacy "Admin" role is included in all policies for backward compatibility
    // with existing users and integration test infrastructure.
    options.AddPolicy("AdminOnly", policy =>
        policy.RequireRole("SuperAdmin", "SupportAgent", "Admin"));
    options.AddPolicy("AdminRead", policy =>
        policy.RequireRole("SuperAdmin", "SupportAgent", "FraudAnalyst", "Viewer", "Auditor", "Admin"));
    options.AddPolicy("AdminConfig", policy =>
        policy.RequireRole("SuperAdmin", "Admin"));
    options.AddPolicy("AdminAudit", policy =>
        policy.RequireRole("SuperAdmin", "Auditor", "Admin"));
    options.AddPolicy("AdminDispute", policy =>
        policy.RequireRole("SuperAdmin", "SupportAgent", "Admin"));
    options.AddPolicy("AdminKYC", policy =>
        policy.RequireRole("SuperAdmin", "SupportAgent", "Admin"));
    options.AddPolicy("AdminFraud", policy =>
        policy.RequireRole("SuperAdmin", "FraudAnalyst", "Admin"));
    options.AddPolicy("AdminWallet", policy =>
        policy.RequireRole("SuperAdmin", "SupportAgent", "Admin"));
});

builder.Services.AddSingleton<IConnectionMultiplexer>(sp =>
{
    var config = builder.Configuration.GetConnectionString("Redis");
    return ConnectionMultiplexer.Connect(config!);
});

builder.Services.AddScoped<IDistributedLockService, RedisDistributedLockService>();
builder.Services.AddScoped<ITokenBlacklistService, RedisTokenBlacklistService>();
builder.Services.AddScoped<IStepUpService, RedisStepUpService>();

// HTTP client for VPN detection API
builder.Services.AddHttpClient("VpnDetection", client =>
{
    client.BaseAddress = new Uri("https://ipapi.co");
    client.DefaultRequestHeaders.Add("User-Agent", "PayGuard/1.0");
    client.Timeout = TimeSpan.FromSeconds(5);
});

builder.Services.AddSignalR();

// ── OpenTelemetry ────────────────────────────────────────────────────
var otlpEndpoint = builder.Configuration["Otlp:Endpoint"];
var useOtlp = !string.IsNullOrEmpty(otlpEndpoint);

builder.Services.AddOpenTelemetry()
    .ConfigureResource(resource => resource
        .AddService("PayGuard", serviceVersion: "1.0.0"))
    .WithMetrics(metrics =>
    {
        metrics.AddAspNetCoreInstrumentation()
               .AddHttpClientInstrumentation()
               .AddRuntimeInstrumentation()
               .AddMeter("Microsoft.AspNetCore.Hosting", "Microsoft.AspNetCore.Server.Kestrel");

        if (useOtlp)
            metrics.AddOtlpExporter(options => options.Endpoint = new Uri(otlpEndpoint!));
        else if (builder.Environment.IsDevelopment())
            metrics.AddConsoleExporter();
    })
    .WithTracing(tracing =>
    {
        tracing.AddAspNetCoreInstrumentation()
               .AddHttpClientInstrumentation()
               .AddEntityFrameworkCoreInstrumentation();

        if (useOtlp)
            tracing.AddOtlpExporter(options => options.Endpoint = new Uri(otlpEndpoint!));
        else if (builder.Environment.IsDevelopment())
            tracing.AddConsoleExporter();
    });

// Read allowed CORS origins from config. Default to ["*"] (allow all) for development.
// Override in production with specific origins (e.g., ["https://app.payguard.com"]).
var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>()
    ?? ["*"];

builder.Services.AddCors(options =>
{
    options.AddPolicy("PayGuardCors", policy =>
    {
        if (allowedOrigins.Length == 1 && allowedOrigins[0] == "*")
        {
            // Development mode: allow any origin
            policy.AllowAnyOrigin()
                  .AllowAnyMethod()
                  .AllowAnyHeader();
        }
        else
        {
            // Production mode: restrict to configured origins
            policy.WithOrigins(allowedOrigins)
                  .AllowAnyMethod()
                  .AllowAnyHeader()
                  .AllowCredentials();
        }
    });
});

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = 429;

    options.AddFixedWindowLimiter("Global", opt =>
    {
        opt.PermitLimit = 200;
        opt.Window = TimeSpan.FromMinutes(1);
        opt.QueueProcessingOrder = QueueProcessingOrder.OldestFirst;
        opt.QueueLimit = 0;
    });

    options.AddFixedWindowLimiter("Auth", opt =>
    {
        opt.PermitLimit = 10;
        opt.Window = TimeSpan.FromMinutes(1);
        opt.QueueProcessingOrder = QueueProcessingOrder.OldestFirst;
        opt.QueueLimit = 0;
    });

    // Stricter limits for sensitive auth endpoints
    options.AddFixedWindowLimiter("AuthLogin", opt =>
    {
        opt.PermitLimit = 5;
        opt.Window = TimeSpan.FromMinutes(1);
        opt.QueueProcessingOrder = QueueProcessingOrder.OldestFirst;
        opt.QueueLimit = 0;
    });

    options.AddFixedWindowLimiter("AuthRegister", opt =>
    {
        opt.PermitLimit = 3;
        opt.Window = TimeSpan.FromMinutes(1);
        opt.QueueProcessingOrder = QueueProcessingOrder.OldestFirst;
        opt.QueueLimit = 0;
    });

    options.AddFixedWindowLimiter("AuthForgotPassword", opt =>
    {
        opt.PermitLimit = 3;
        opt.Window = TimeSpan.FromMinutes(5);
        opt.QueueProcessingOrder = QueueProcessingOrder.OldestFirst;
        opt.QueueLimit = 0;
    });

    options.AddFixedWindowLimiter("AuthResetPassword", opt =>
    {
        opt.PermitLimit = 5;
        opt.Window = TimeSpan.FromMinutes(5);
        opt.QueueProcessingOrder = QueueProcessingOrder.OldestFirst;
        opt.QueueLimit = 0;
    });

    // Webhook endpoint: 100 req/min — sufficient for Paystack retries while
    // preventing abuse. Paystack retries with exponential backoff on non-2xx.
    options.AddFixedWindowLimiter("Webhook", opt =>
    {
        opt.PermitLimit = 100;
        opt.Window = TimeSpan.FromMinutes(1);
        opt.QueueProcessingOrder = QueueProcessingOrder.OldestFirst;
        opt.QueueLimit = 0;
    });

    options.AddFixedWindowLimiter("Admin", opt =>
    {
        opt.PermitLimit = 300;
        opt.Window = TimeSpan.FromMinutes(1);
        opt.QueueProcessingOrder = QueueProcessingOrder.OldestFirst;
        opt.QueueLimit = 0;
    });

    // Payment Link endpoints: 20 req/min to prevent abuse
    options.AddFixedWindowLimiter("PayLink", opt =>
    {
        opt.PermitLimit = 20;
        opt.Window = TimeSpan.FromMinutes(1);
        opt.QueueProcessingOrder = QueueProcessingOrder.OldestFirst;
        opt.QueueLimit = 0;
    });
});

var connectionString = builder.Configuration.GetConnectionString("Default")!;
builder.Services.AddHealthChecks()
    .AddAsyncCheck("postgres", async ct =>
    {
        // Use a 5-second timeout to prevent hung health checks
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(5));
        var timeoutToken = timeoutCts.Token;

        try
        {
            await using var conn = new NpgsqlConnection(connectionString);
            await conn.OpenAsync(timeoutToken);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT 1";
            await cmd.ExecuteScalarAsync(timeoutToken);
            return Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult.Healthy("PostgreSQL is reachable");
        }
        catch (OperationCanceledException)
        {
            return Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult.Unhealthy("PostgreSQL health check timed out after 5 seconds");
        }
        catch (Exception ex)
        {
            return Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult.Unhealthy($"PostgreSQL: {ex.Message}");
        }
    })
    .AddCheck<PayGuard.Web.HealthChecks.RedisHealthCheck>("redis")
    .AddCheck<PayGuard.Web.HealthChecks.RabbitMQHealthCheck>("rabbitmq")
    .AddCheck<PayGuard.Web.HealthChecks.MinIOHealthCheck>("minio");

builder.Services.AddEscrowModule(builder.Configuration);
builder.Services.AddIdentityModule(builder.Configuration);
builder.Services.AddHostedService<TrustScoreCalculationService>();
builder.Services.AddHostedService<KycDocumentExpiryService>();
builder.Services.AddHostedService<PaymentLinkEventConsumer>();
builder.Services.AddWalletModule(builder.Configuration);
builder.Services.AddKYCModule(builder.Configuration);
builder.Services.AddDisputeModule(builder.Configuration);
builder.Services.AddAdminModule(builder.Configuration);
builder.Services.AddPaymentsModule(builder.Configuration);
builder.Services.AddNotificationsModule(builder.Configuration);
builder.Services.AddScoped<DashboardService>();

// Re-instate JWT Bearer as the default scheme (AddIdentity() overrides it to cookies).
// This must come AFTER AddIdentityModule() to fix the override.
builder.Services.AddAuthentication(options =>
{
    options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
    options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
});

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
    await SeedRolesAsync(roleManager);

    // Create any missing tables that were added in pending migrations.
    // Uses CREATE TABLE IF NOT EXISTS so it's safe on every startup — handles
    // stale migration history, fresh databases, and normal states equally.
    // Wrapped in try-catch because tests use InMemory provider (no relational DB).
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
        await notifCtx.Database.ExecuteSqlRawAsync(@"
            CREATE INDEX IF NOT EXISTS IX_device_tokens_Token ON notifications.device_tokens (""Token"")");
        await notifCtx.Database.ExecuteSqlRawAsync(@"
            CREATE INDEX IF NOT EXISTS IX_device_tokens_UserId ON notifications.device_tokens (""UserId"")");
        await notifCtx.Database.ExecuteSqlRawAsync(@"
            CREATE INDEX IF NOT EXISTS IX_device_tokens_UserId_IsActive ON notifications.device_tokens (""UserId"", ""IsActive"")");

        var disputeCtx = scope.ServiceProvider.GetRequiredService<PayGuard.Dispute.Infrastructure.DisputeDbContext>();
        await disputeCtx.Database.ExecuteSqlRawAsync(@"
            CREATE TABLE IF NOT EXISTS dispute.dispute_messages (
                ""Id"" uuid NOT NULL,
                ""DisputeId"" uuid NOT NULL,
                ""SenderId"" uuid NOT NULL,
                ""Message"" character varying(5000) NOT NULL,
                ""IsAdminMessage"" boolean NOT NULL DEFAULT false,
                ""CreatedAt"" timestamp with time zone NOT NULL,
                ""UpdatedAt"" timestamp with time zone NOT NULL,
                PRIMARY KEY (""Id""),
                CONSTRAINT FK_dispute_messages_disputes_DisputeId
                    FOREIGN KEY (""DisputeId"")
                    REFERENCES dispute.disputes(""Id"")
                    ON DELETE CASCADE
            )");
        await disputeCtx.Database.ExecuteSqlRawAsync(@"
            CREATE INDEX IF NOT EXISTS IX_dispute_messages_DisputeId ON dispute.dispute_messages (""DisputeId"")");
        await disputeCtx.Database.ExecuteSqlRawAsync(@"
            CREATE INDEX IF NOT EXISTS IX_dispute_messages_SenderId ON dispute.dispute_messages (""SenderId"")");
    }
    catch (Exception ex)
    {
        // Expected when using InMemory provider (tests), or if schemas are missing.
        // Tables will be created by EF migrations or test setup instead.
        Log.Warning(ex, "Could not bootstrap missing database tables (expected in test environment)");
    }
}

app.UseMiddleware<ApiVersioningMiddleware>();
app.UseMiddleware<SecurityHeadersMiddleware>();
app.UseMiddleware<ExceptionHandlingMiddleware>();
app.UseMiddleware<RequestLoggingMiddleware>();
// Blocks admin routes from non-local/VPN IPs (defense-in-depth)
app.UseMiddleware<AdminHostRestrictionMiddleware>();
// VPN/proxy detection — placed before auth so X-VPN-Detected header is available for step-up
app.UseMiddleware<VpnDetectionMiddleware>();

// Swagger is enabled in all environments for API exploration.
// All protected endpoints still require JWT Bearer authentication.
// To disable in production, wrap this block in an environment check or config flag.
app.UseSwagger();
app.UseSwaggerUI();

app.UseRateLimiter();
app.UseCors("PayGuardCors");
app.UseAuthentication();
app.UseAuthorization();

// Auto-audit logging: placed after auth/authorization so actor identity is available,
// and before MapControllers() so response status code is finalized.
app.UseMiddleware<AuditLoggingMiddleware>();

app.MapControllers();
app.MapHub<TransactionHub>("/hubs/transaction");
app.MapHub<NotificationHub>("/hubs/notification");
app.MapHub<AdminHub>("/hubs/admin");
app.MapHealthChecks("/api/health/ready");

static async Task SeedRolesAsync(RoleManager<IdentityRole<Guid>> roleManager)
{
    foreach (var role in Enum.GetNames<UserRole>())
    {
        if (!await roleManager.RoleExistsAsync(role))
        {
            await roleManager.CreateAsync(new IdentityRole<Guid>
            {
                Id = Guid.NewGuid(),
                Name = role,
                NormalizedName = role.ToUpperInvariant(),
                ConcurrencyStamp = Guid.NewGuid().ToString("N")
            });
        }
    }
}

try
{
    Log.Information("PayGuard starting up");
    app.Run();
}
catch (Exception ex)
{
    Log.Fatal(ex, "PayGuard failed to start");
}
finally
{
    Log.CloseAndFlush();
}

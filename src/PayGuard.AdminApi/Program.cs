using System.IdentityModel.Tokens.Jwt;
using System.Text;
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
using PayGuard.Identity;
using PayGuard.Identity.Domain;
using PayGuard.KYC;
using PayGuard.Notifications;
using PayGuard.Payments;
using PayGuard.Shared.Enums;
using PayGuard.Wallet;
using PayGuard.Shared.Abstractions;
using PayGuard.AdminApi.Authorization;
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

var loggerConfiguration = new LoggerConfiguration()
    .ReadFrom.Configuration(builder.Configuration)
    .Enrich.FromLogContext()
    .Enrich.WithProperty("Application", "PayGuard.AdminApi")
    .Enrich.WithProperty("Environment", builder.Environment.EnvironmentName);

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

// ── Controllers ────────────────────────────────────────────────────
builder.Services.AddControllers(options =>
{
    options.Conventions.Add(new VersionPrefixConvention());
});
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new()
    {
        Title = "PayGuard Admin API",
        Version = "v1",
        Description = "Internal admin API for PayGuard escrow platform — dashboard, user management, transactions, KYC, disputes, and audit.",
        Contact = new()
        {
            Name = "PayGuard Admin",
            Email = "admin@payguard.com"
        }
    });

    options.AddServer(new Microsoft.OpenApi.OpenApiServer
    {
        Url = "http://localhost:5002",
        Description = "Local development"
    });

    options.AddSecurityDefinition("Bearer", new Microsoft.OpenApi.OpenApiSecurityScheme
    {
        Name = "Authorization",
        In = Microsoft.OpenApi.ParameterLocation.Header,
        Type = Microsoft.OpenApi.SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
        Description = "Enter your admin JWT token from /api/admin/auth/login"
    });

    options.AddSecurityRequirement(doc => new Microsoft.OpenApi.OpenApiSecurityRequirement
    {
        { new Microsoft.OpenApi.OpenApiSecuritySchemeReference("Bearer"), new List<string>() }
    });
});

// ── JWT (separate issuer/secret for admin tokens) ──────────────────
var jwtSecret = builder.Configuration["Jwt:Secret"]!;
if (string.IsNullOrEmpty(jwtSecret) || jwtSecret.Length < 32)
{
    Log.Warning("JWT Secret is missing or too short. Set Jwt:Secret in configuration.");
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

                if (await blacklistService.IsJwtBlacklistedAsync(jti))
                {
                    context.Fail("Token has been revoked");
                    return;
                }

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

// ── Permission-based authorization ──────────────────────────────
// Each permission maps to roles that grant it via <see cref="RolePermissions"/>.
// Controllers use [RequirePermission(Permissions.XXX)] to enforce access.
// The legacy "AdminOnly" policy is kept for backward-compatible SignalR hub auth.
builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("AdminOnly", policy =>
        policy.RequireRole("SuperAdmin", "SupportAgent", "Admin"));

    // Register granular permission policies
    options.AddAdminPermissionPolicies();
});

// ── Redis ─────────────────────────────────────────────────────────
builder.Services.AddSingleton<IConnectionMultiplexer>(sp =>
{
    var config = builder.Configuration.GetConnectionString("Redis");
    return ConnectionMultiplexer.Connect(config!);
});

builder.Services.AddScoped<ITokenBlacklistService, RedisTokenBlacklistService>();
builder.Services.AddScoped<IDistributedLockService, RedisDistributedLockService>();

// ── SignalR ───────────────────────────────────────────────────────
builder.Services.AddSignalR();

// ── OpenTelemetry ─────────────────────────────────────────────────
var otlpEndpoint = builder.Configuration["Otlp:Endpoint"];
var useOtlp = !string.IsNullOrEmpty(otlpEndpoint);

builder.Services.AddOpenTelemetry()
    .ConfigureResource(resource => resource
        .AddService("PayGuard.AdminApi", serviceVersion: "1.0.0"))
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

// ── CORS (admin portal access from browser) ───────────────────────
var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>()
    ?? ["*"];

builder.Services.AddCors(options =>
{
    options.AddPolicy("AdminApiCors", policy =>
    {
        if (allowedOrigins.Length == 1 && allowedOrigins[0] == "*")
        {
            policy.AllowAnyOrigin()
                  .AllowAnyMethod()
                  .AllowAnyHeader();
        }
        else
        {
            policy.WithOrigins(allowedOrigins)
                  .AllowAnyMethod()
                  .AllowAnyHeader()
                  .AllowCredentials();
        }
    });
});

// ── Rate Limiting ────────────────────────────────────────────────
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = 429;

    options.AddFixedWindowLimiter("Global", opt =>
    {
        opt.PermitLimit = 300;
        opt.Window = TimeSpan.FromMinutes(1);
        opt.QueueProcessingOrder = QueueProcessingOrder.OldestFirst;
        opt.QueueLimit = 0;
    });

    options.AddFixedWindowLimiter("AdminLogin", opt =>
    {
        opt.PermitLimit = 10;
        opt.Window = TimeSpan.FromMinutes(1);
        opt.QueueProcessingOrder = QueueProcessingOrder.OldestFirst;
        opt.QueueLimit = 0;
    });
});

// ── Module registrations (shared business logic) ─────────────────
var connectionString = builder.Configuration.GetConnectionString("Default")!;
builder.Services.AddHealthChecks()
    .AddAsyncCheck("postgres", async ct =>
    {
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
    });

builder.Services.AddEscrowModule(builder.Configuration);
builder.Services.AddIdentityModule(builder.Configuration);
builder.Services.AddWalletModule(builder.Configuration);
builder.Services.AddKYCModule(builder.Configuration);
builder.Services.AddDisputeModule(builder.Configuration);
builder.Services.AddAdminModule(builder.Configuration);
builder.Services.AddPaymentsModule(builder.Configuration);
builder.Services.AddNotificationsModule(builder.Configuration);
builder.Services.AddScoped<DashboardService>();

// Re-instate JWT Bearer as the default scheme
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
}

// ── Middleware pipeline ──────────────────────────────────────────
app.UseDefaultFiles();
app.UseStaticFiles();

app.UseMiddleware<ApiVersioningMiddleware>();
app.UseMiddleware<SecurityHeadersMiddleware>();
app.UseMiddleware<ExceptionHandlingMiddleware>();
app.UseMiddleware<RequestLoggingMiddleware>();
// Blocks admin routes from non-local/VPN IPs (defense-in-depth)
app.UseMiddleware<AdminHostRestrictionMiddleware>();

app.UseSwagger();
app.UseSwaggerUI();

app.UseRateLimiter();
app.UseCors("AdminApiCors");
app.UseAuthentication();
app.UseAuthorization();

// Auto-audit logging: placed after auth/authorization
app.UseMiddleware<AuditLoggingMiddleware>();

app.MapControllers();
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
    Log.Information("PayGuard AdminApi starting up");
    app.Run();
}
catch (Exception ex)
{
    Log.Fatal(ex, "PayGuard AdminApi failed to start");
}
finally
{
    Log.CloseAndFlush();
}

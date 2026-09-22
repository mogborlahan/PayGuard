using PayGuard.Admin.Application;
using PayGuard.Admin.Domain;
using PayGuard.Admin.Infrastructure;
using System.Text.RegularExpressions;

namespace PayGuard.AdminApi.Middleware;

/// <summary>
/// Duplicated in PayGuard.Web.Middleware — keep in sync.
/// Middleware that checks system lockdown state before allowing operations
/// on restricted endpoints. Each lockdown aspect maps to specific route patterns:
///
///   lockdown.registration   → POST /api/v1/auth/register
///   lockdown.transactions   → POST /api/v1/escrow (create)
///   lockdown.releases       → POST /api/v1/escrow/{id}/confirm-delivery | /release | /auto-release
///   lockdown.disputes       → POST /api/v1/escrow/{id}/dispute, /api/v1/dispute/{transactionId},
///                             /api/v1/delivery/{id}/dispute-return (create only)
///
/// A pattern naming a route the app does not serve silently enforces NOTHING while still
/// appearing in EnforcedAspects. Keep these checked against the live route table.
///
/// The global lockdown (lockdown.global = true) blocks ALL aspects regardless
/// of individual settings.
///
/// Cache: reads are cached for 15 seconds to avoid hammering the config DB.
/// </summary>
public class LockdownMiddleware
{
    private readonly RequestDelegate _next;
    private readonly IServiceProvider _serviceProvider;
    private static readonly TimeSpan CacheDuration = TimeSpan.FromSeconds(15);
    private static readonly Dictionary<string, (bool? Value, DateTime CachedAt)> _cache = new();
    private static readonly SemaphoreSlim _cacheLock = new(1, 1);

    // Route patterns to lockdown aspect mapping
    private static readonly (Regex Pattern, string Aspect)[] _lockdownRoutes = new[]
    {
        (new Regex(@"^/api/(v1/)?auth/register$", RegexOptions.IgnoreCase | RegexOptions.Compiled), "registration"),
        (new Regex(@"^/api/(v1/)?escrow$", RegexOptions.IgnoreCase | RegexOptions.Compiled), "transactions"),
        (new Regex(@"^/api/(v1/)?escrow/[^/]+/(confirm-delivery|release|auto-release)$", RegexOptions.IgnoreCase | RegexOptions.Compiled), "releases"),
        (new Regex(@"^/api/(v1/)?escrow/[^/]+/dispute$", RegexOptions.IgnoreCase | RegexOptions.Compiled), "disputes"),
        (new Regex(@"^/api/(v1/)?dispute/[^/]+$", RegexOptions.IgnoreCase | RegexOptions.Compiled), "disputes"),
        (new Regex(@"^/api/(v1/)?delivery/[^/]+/dispute-return$", RegexOptions.IgnoreCase | RegexOptions.Compiled), "disputes"),
    };

    public LockdownMiddleware(RequestDelegate next, IServiceProvider serviceProvider)
    {
        _next = next;
        _serviceProvider = serviceProvider;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        // Only apply to POST/PUT/DELETE mutations
        if (context.Request.Method is "GET" or "HEAD" or "OPTIONS")
        {
            await _next(context);
            return;
        }

        var path = context.Request.Path.Value ?? "";
        var aspect = GetMatchingAspect(path);
        if (aspect is null)
        {
            await _next(context);
            return;
        }

        // Check lockdown state
        var isLocked = await IsAspectLockedAsync(aspect);
        if (!isLocked)
        {
            await _next(context);
            return;
        }

        // Check for admin override header (allows SuperAdmins to bypass during emergencies).
        // The bypass token is stored in the lockdown.bypass_token config entry and compared
        // against the RAW value in constant time — the masked read path returned "****" for
        // short secrets, which let any client bypass the lockdown by sending that literal.
        // See ConfigurationService.IsValidLockdownBypassTokenAsync.
        if (context.Request.Headers.TryGetValue("X-Lockdown-Override", out var overrideToken))
        {
            using var bypassScope = _serviceProvider.CreateScope();
            var bypassConfigService = bypassScope.ServiceProvider.GetRequiredService<ConfigurationService>();
            if (await bypassConfigService.IsValidLockdownBypassTokenAsync(overrideToken.ToString()))
            {
                await _next(context);
                return;
            }
        }

        // Check for break-glass emergency override (activated via admin SPA)
        try
        {
            using var bgScope = _serviceProvider.CreateScope();
            var breakGlassService = bgScope.ServiceProvider.GetRequiredService<BreakGlassService>();
            if (await breakGlassService.IsActiveForAspectAsync(BreakGlassAspect.LockdownOverride))
            {
                await _next(context);
                return;
            }
        }
        catch { /* Break-glass check is best-effort */ }

        // Block the request
        context.Response.StatusCode = 503;
        context.Response.ContentType = "application/json";
        await context.Response.WriteAsJsonAsync(new
        {
            error = "Service Unavailable",
            message = $"This operation is currently restricted due to an active system lockdown on '{aspect}'.",
            lockdownAspect = aspect,
            code = "LOCKDOWN_ACTIVE",
            timestamp = DateTime.UtcNow
        });
    }

    // internal rather than private so the route table can be tested directly (kept in sync
    // with PayGuard.Web.Middleware.LockdownMiddleware; the Web copy has the test).
    internal static string? GetMatchingAspect(string path)
    {
        foreach (var (pattern, aspect) in _lockdownRoutes)
        {
            if (pattern.IsMatch(path))
                return aspect;
        }
        return null;
    }

    private async Task<bool> IsAspectLockedAsync(string aspect)
    {
        // Check cache first
        var now = DateTime.UtcNow;
        if (_cache.TryGetValue(aspect, out var cached) && cached.CachedAt + CacheDuration > now && cached.Value.HasValue)
            return cached.Value.Value;

        using var scope = _serviceProvider.CreateScope();
        var configService = scope.ServiceProvider.GetRequiredService<ConfigurationService>();

        // Check global lockdown first
        var globalResult = await configService.GetConfigurationAsync("lockdown.global");
        if (globalResult is { IsSuccess: true } && globalResult.Value?.Value == "true")
        {
            await UpdateCacheAsync(aspect, true);
            return true;
        }

        // Check specific aspect
        var aspectResult = await configService.GetConfigurationAsync($"lockdown.{aspect}");
        var isLocked = aspectResult is { IsSuccess: true } && aspectResult.Value?.Value == "true";

        await UpdateCacheAsync(aspect, isLocked);
        return isLocked;
    }

    private static async Task UpdateCacheAsync(string aspect, bool value)
    {
        await _cacheLock.WaitAsync();
        try
        {
            _cache[aspect] = (value, DateTime.UtcNow);
        }
        finally
        {
            _cacheLock.Release();
        }
    }
}

/// <summary>
/// Extension method to register the lockdown middleware.
/// </summary>
public static class LockdownMiddlewareExtensions
{
    public static IApplicationBuilder UseLockdownMiddleware(this IApplicationBuilder builder)
    {
        return builder.UseMiddleware<LockdownMiddleware>();
    }
}

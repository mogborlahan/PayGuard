using PayGuard.Admin.Application;
using PayGuard.Admin.Domain;
using PayGuard.Admin.Infrastructure;
using System.Text.RegularExpressions;

namespace PayGuard.Web.Middleware;

/// <summary>
/// Duplicated in PayGuard.AdminApi.Middleware — keep in sync.
/// Middleware that checks system lockdown state before allowing write operations
/// on restricted endpoints. Each lockdown aspect maps to specific route patterns.
///
/// lockdown.registration   → POST /api/v1/auth/register
/// lockdown.transactions   → POST /api/v1/escrow (create)
/// lockdown.releases       → POST /api/v1/escrow/{id}/confirm-delivery | /release | /auto-release
/// lockdown.disputes       → POST /api/v1/escrow/{id}/dispute, /api/v1/dispute/{transactionId},
///                           /api/v1/delivery/{id}/dispute-return (create only)
///
/// A pattern that names a route the app does not serve silently enforces NOTHING while
/// still appearing in EnforcedAspects — so an operator who sets lockdown.releases during an
/// incident is told the aspect is enforced and funds are still released. Keep these patterns
/// checked against the live route table (scripts/check-api-path-contract.mjs covers clients;
/// Swagger covers the server).
///
/// Cache: reads cached for 15 seconds to avoid DB hammering.
/// </summary>
public class LockdownMiddleware
{
    private readonly RequestDelegate _next;
    private readonly IServiceProvider _serviceProvider;
    private static readonly TimeSpan CacheDuration = TimeSpan.FromSeconds(15);
    private static readonly Dictionary<string, (bool? Value, DateTime CachedAt)> _cache = new();
    private static readonly SemaphoreSlim _cacheLock = new(1, 1);

    private static readonly (Regex Pattern, string Aspect)[] _lockdownRoutes = new[]
    {
        (new Regex(@"^/api/(v1/)?auth/register$", RegexOptions.IgnoreCase | RegexOptions.Compiled), "registration"),
        (new Regex(@"^/api/(v1/)?escrow$", RegexOptions.IgnoreCase | RegexOptions.Compiled), "transactions"),
        (new Regex(@"^/api/(v1/)?escrow/[^/]+/(confirm-delivery|release|auto-release)$", RegexOptions.IgnoreCase | RegexOptions.Compiled), "releases"),
        (new Regex(@"^/api/(v1/)?escrow/[^/]+/dispute$", RegexOptions.IgnoreCase | RegexOptions.Compiled), "disputes"),
        (new Regex(@"^/api/(v1/)?dispute/[^/]+$", RegexOptions.IgnoreCase | RegexOptions.Compiled), "disputes"),
        (new Regex(@"^/api/(v1/)?delivery/[^/]+/dispute-return$", RegexOptions.IgnoreCase | RegexOptions.Compiled), "disputes"),
    };

    /// <summary>
    /// The lockdown aspects this middleware can actually enforce, derived from the route table
    /// above so a status endpoint cannot drift from what is enforced. A lockdown key that is not
    /// in this list (e.g. an operator-created `lockdown.something`) gates nothing.
    /// </summary>
    public static IReadOnlyList<string> EnforcedAspects { get; } =
        _lockdownRoutes.Select(r => r.Aspect).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    /// <summary>The configuration key holding the global lockdown flag.</summary>
    public const string GlobalLockdownKey = "lockdown.global";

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

        var isLocked = await IsAspectLockedAsync(aspect);
        if (!isLocked)
        {
            await _next(context);
            return;
        }

        // Check for admin override header. The token is compared against the RAW config value
        // in constant time — the masked read path returned "****" for short secrets, which let
        // any client bypass the lockdown by sending that literal. See
        // ConfigurationService.IsValidLockdownBypassTokenAsync.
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

        context.Response.StatusCode = 503;
        context.Response.ContentType = "application/json";
        await context.Response.WriteAsJsonAsync(new
        {
            error = "Service Unavailable",
            message = $"This operation is restricted due to active system lockdown on '{aspect}'.",
            lockdownAspect = aspect,
            code = "LOCKDOWN_ACTIVE",
            timestamp = DateTime.UtcNow
        });
    }

    // internal rather than private so the route table can be tested directly: a pattern
    // that names a route the app does not serve silently enforces nothing, and that is
    // invisible unless the table itself is asserted (see LockdownRouteTableTests).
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
        var now = DateTime.UtcNow;
        if (_cache.TryGetValue(aspect, out var cached) && cached.CachedAt + CacheDuration > now && cached.Value.HasValue)
            return cached.Value.Value;

        using var scope = _serviceProvider.CreateScope();
        var configService = scope.ServiceProvider.GetRequiredService<ConfigurationService>();

        var globalResult = await configService.GetConfigurationAsync(GlobalLockdownKey);
        if (globalResult is { IsSuccess: true } && globalResult.Value?.Value == "true")
        {
            await UpdateCacheAsync(aspect, true);
            return true;
        }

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

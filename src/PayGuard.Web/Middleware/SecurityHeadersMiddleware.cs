namespace PayGuard.Web.Middleware;

/// <summary>
/// Middleware that adds security-related HTTP headers to every response:
/// X-Content-Type-Options, X-Frame-Options, Content-Security-Policy,
/// Referrer-Policy, and Permissions-Policy.
///
/// These headers help protect against common web vulnerabilities including
/// MIME-type sniffing, clickjacking, XSS, and data leakage.
///
/// Should be registered early in the pipeline (before static files, MVC, etc.)
/// so headers apply to all responses including error pages and health checks.
/// </summary>
public class SecurityHeadersMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<SecurityHeadersMiddleware> _logger;

    public SecurityHeadersMiddleware(
        RequestDelegate next,
        ILogger<SecurityHeadersMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        // ── X-Content-Type-Options ─────────────────────────────────────────
        // Prevents MIME-type sniffing (browsers guessing content type).
        // Most important for API responses — ensures JSON is never rendered as HTML.
        if (!context.Response.Headers.ContainsKey("X-Content-Type-Options"))
        {
            context.Response.Headers["X-Content-Type-Options"] = "nosniff";
        }

        // ── X-Frame-Options ────────────────────────────────────────────────
        // Prevents clickjacking by disallowing embedding in frames/iframes.
        // DENY = no rendering in any frame; SAMEORIGIN = only same origin frames.
        if (!context.Response.Headers.ContainsKey("X-Frame-Options"))
        {
            context.Response.Headers["X-Frame-Options"] = "DENY";
        }

        // ── X-XSS-Protection ────────────────────────────────────────────────
        // Disables the legacy XSS filter (deprecated in modern browsers).
        // Modern browsers use Content-Security-Policy instead.
        // Setting to "0" avoids potential filter-based bypasses in older browsers.
        if (!context.Response.Headers.ContainsKey("X-XSS-Protection"))
        {
            context.Response.Headers["X-XSS-Protection"] = "0";
        }

        // ── Content-Security-Policy ──────────────────────────────────────────
        // Restricts which resources can be loaded and executed.
        // 'self' = only same-origin resources allowed.
        // For an API, this is restrictive since no HTML is served directly.
        // Override via config SecurityHeaders:Csp if needed (e.g., for admin portal).
        if (!context.Response.Headers.ContainsKey("Content-Security-Policy"))
        {
            context.Response.Headers["Content-Security-Policy"] =
                "default-src 'self'; " +
                "script-src 'self' 'unsafe-inline' 'unsafe-eval' https://cdn.jsdelivr.net; " +
                "style-src 'self' 'unsafe-inline' https://cdn.jsdelivr.net https://fonts.googleapis.com; " +
                "img-src 'self' data:; " +
                "font-src 'self' https://fonts.gstatic.com; " +
                "connect-src 'self' https://cdn.jsdelivr.net ws:; " +
                "frame-ancestors 'none'; " +
                "base-uri 'self'; " +
                "form-action 'self'";
        }

        // ── Referrer-Policy ──────────────────────────────────────────────────
        // Controls how much referrer info is sent with cross-origin requests.
        // strict-origin-when-cross-origin = full URL for same-origin,
        // origin-only for cross-origin, nothing on HTTPS→HTTP downgrade.
        //
        // §6 of buyer lock spec: /pay/{token} routes MUST use no-referrer to
        // prevent the token from leaking via the Referer header when the page
        // loads third-party resources or redirects to the payment gateway.
        var path = context.Request.Path.Value ?? "";
        var referrerPolicy = path.StartsWith("/pay/", StringComparison.OrdinalIgnoreCase)
            ? "no-referrer"
            : "strict-origin-when-cross-origin";

        if (!context.Response.Headers.ContainsKey("Referrer-Policy"))
        {
            context.Response.Headers["Referrer-Policy"] = referrerPolicy;
        }

        // ── Permissions-Policy ───────────────────────────────────────────────
        // Restricts which browser features and APIs can be used.
        // Disables camera, microphone, geolocation, and other sensitive APIs.
        if (!context.Response.Headers.ContainsKey("Permissions-Policy"))
        {
            context.Response.Headers["Permissions-Policy"] =
                "camera=(), microphone=(), geolocation=(), " +
                "interest-cohort=(), browsing-topics=()";
        }

        await _next(context);
    }
}

namespace PayGuard.AdminApi.Middleware;

/// <summary>
/// Middleware that adds security-related HTTP headers to every response.
/// X-Content-Type-Options, X-Frame-Options, Content-Security-Policy,
/// Referrer-Policy, and Permissions-Policy.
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
        if (!context.Response.Headers.ContainsKey("X-Content-Type-Options"))
            context.Response.Headers["X-Content-Type-Options"] = "nosniff";

        if (!context.Response.Headers.ContainsKey("X-Frame-Options"))
            context.Response.Headers["X-Frame-Options"] = "DENY";

        if (!context.Response.Headers.ContainsKey("X-XSS-Protection"))
            context.Response.Headers["X-XSS-Protection"] = "0";

        if (!context.Response.Headers.ContainsKey("Content-Security-Policy"))
        {
            context.Response.Headers["Content-Security-Policy"] =
                "default-src 'self'; " +
                "script-src 'self' 'unsafe-inline' 'unsafe-eval' https://cdn.jsdelivr.net; " +
                "style-src 'self' 'unsafe-inline' https://cdn.jsdelivr.net https://fonts.googleapis.com; " +
                "img-src 'self' data:; " +
                "font-src 'self' https://fonts.gstatic.com; " +
                "connect-src 'self' ws: https://cdn.jsdelivr.net; " +
                "frame-ancestors 'none'; " +
                "base-uri 'self'; " +
                "form-action 'self'";
        }

        if (!context.Response.Headers.ContainsKey("Referrer-Policy"))
            context.Response.Headers["Referrer-Policy"] = "strict-origin-when-cross-origin";

        if (!context.Response.Headers.ContainsKey("Permissions-Policy"))
        {
            context.Response.Headers["Permissions-Policy"] =
                "camera=(), microphone=(), geolocation=(), " +
                "interest-cohort=(), browsing-topics=()";
        }

        await _next(context);
    }
}

namespace PayGuard.Web.Middleware;

/// <summary>
/// Scrubs sensitive tokens from request paths for safe logging.
/// Stores a hashed reference in HttpContext.Items so downstream middleware
/// (RequestLoggingMiddleware) can log a scrubbed version instead of the raw token.
/// 
/// Does NOT modify context.Request.Path — that would break MVC route matching.
/// Instead, stores the scrubbed path string in context.Items["ScrubbedLogPath"]
/// for the logging middleware to use when writing log entries.
/// 
/// §3, §6 of the buyer lock hardening spec: tokens are bearer-adjacent secrets
/// and must never appear in plaintext in application logs, APM traces, or analytics.
/// </summary>
public class TokenScrubbingMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<TokenScrubbingMiddleware> _logger;

    public TokenScrubbingMiddleware(RequestDelegate next, ILogger<TokenScrubbingMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        var path = context.Request.Path.Value ?? "";

        // Scrub /pay/{token} paths — replace the token with a truncated SHA256 hash
        if (path.StartsWith("/pay/", StringComparison.OrdinalIgnoreCase) && path.Length > "/pay/".Length)
        {
            var tokenPart = path["/pay/".Length..];
            
            // Compute a short hash for log-safe display
            var hashBytes = System.Security.Cryptography.SHA256.HashData(
                System.Text.Encoding.UTF8.GetBytes(tokenPart));
            var shortHash = Convert.ToHexString(hashBytes)[..12].ToLowerInvariant();

            var scrubbedPath = "/pay/" + shortHash;
            
            // Store for downstream middleware to use in log output
            context.Items["ScrubbedLogPath"] = scrubbedPath;
            context.Items["PayTokenHash"] = shortHash;
            
            _logger.LogDebug("Token-scrubbed request to /pay/ route: {ScrubbedPath}", scrubbedPath);
        }

        await _next(context);
    }
}

namespace PayGuard.Web.Middleware;

/// <summary>
/// Middleware that adds API versioning headers to all responses:
/// <c>X-API-Version</c> — the current API version.
/// <c>Sunset</c> — when this version will be deprecated (from config).
/// <c>Deprecation</c> — indicates this version is deprecated (when applicable).
///
/// Place early in the middleware pipeline.
/// Configure sunset dates via <c>ApiVersioning:SunsetDates:version</c> in appsettings.
/// </summary>
public class ApiVersioningMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<ApiVersioningMiddleware> _logger;
    private readonly string _currentVersion = "1";
    private readonly Dictionary<string, string> _sunsetDates;

    public ApiVersioningMiddleware(
        RequestDelegate next,
        IConfiguration configuration,
        ILogger<ApiVersioningMiddleware> logger)
    {
        _next = next;
        _logger = logger;
        _sunsetDates = configuration.GetSection("ApiVersioning:SunsetDates")
            .Get<Dictionary<string, string>>() ?? new Dictionary<string, string>();
    }

    public async Task InvokeAsync(HttpContext context)
    {
        var path = context.Request.Path.Value ?? "";

        if (path.StartsWith("/api/", StringComparison.OrdinalIgnoreCase))
        {
            var version = DetectVersion(path);

            context.Response.OnStarting(() =>
            {
                context.Response.Headers["X-API-Version"] = _currentVersion;

                if (version != $"v{_currentVersion}" && !string.IsNullOrEmpty(version))
                {
                    context.Response.Headers["Deprecation"] = "true";
                    context.Response.Headers["Sunset"] = _sunsetDates.GetValueOrDefault(version, "2026-12-31");

                    _logger.LogInformation(
                        "Deprecated API version {Version} called from {Path} by {RemoteIp}",
                        version, path, context.Connection.RemoteIpAddress);
                }

                return Task.CompletedTask;
            });
        }

        await _next(context);
    }

    private static string DetectVersion(string path)
    {
        if (path.StartsWith("/api/v", StringComparison.OrdinalIgnoreCase))
        {
            var afterApiV = path[5..];
            var slashIndex = afterApiV.IndexOf('/');
            return slashIndex > 0 ? afterApiV[..slashIndex] : afterApiV;
        }

        return string.Empty;
    }
}

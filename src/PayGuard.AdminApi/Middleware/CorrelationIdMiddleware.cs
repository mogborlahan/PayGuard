using System.Diagnostics;

namespace PayGuard.AdminApi.Middleware;

/// <summary>
/// Middleware that generates or propagates a correlation ID for every request.
/// The correlation ID is:
/// - Read from the X-Correlation-Id request header if present
/// - Otherwise generated as a new GUID
/// - Attached to the response as X-Correlation-Id
/// - Stored in HttpContext.Items["CorrelationId"] for downstream use
/// </summary>
public class CorrelationIdMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<CorrelationIdMiddleware> _logger;

    public CorrelationIdMiddleware(RequestDelegate next, ILogger<CorrelationIdMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        var correlationId = context.Request.Headers.TryGetValue("X-Correlation-Id", out var existing)
            ? existing.ToString()
            : Guid.NewGuid().ToString("N");

        context.Items["CorrelationId"] = correlationId;
        context.Response.OnStarting(() =>
        {
            context.Response.Headers.TryAdd("X-Correlation-Id", correlationId);
            return Task.CompletedTask;
        });

        using (_logger.BeginScope(new Dictionary<string, object> { ["CorrelationId"] = correlationId }))
        {
            await _next(context);
        }
    }
}

/// <summary>
/// Helper to extract the correlation ID from HttpContext.
/// </summary>
public static class CorrelationIdHelper
{
    public static string GetCorrelationId(this HttpContext context)
    {
        return context.Items["CorrelationId"] as string ?? Activity.Current?.Id ?? Guid.NewGuid().ToString("N");
    }
}

using System.Net;
using System.Text.Json;
using PayGuard.Shared.Middleware;
using static PayGuard.AdminApi.Middleware.CorrelationIdHelper;

namespace PayGuard.AdminApi.Middleware;

/// <summary>
/// Exception handling middleware that translates exceptions into a standardized
/// error response by delegating to the central ErrorCatalog.
/// Follows the PayGuard Error Handling Architecture spec.
/// </summary>
public class ExceptionHandlingMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<ExceptionHandlingMiddleware> _logger;

    public ExceptionHandlingMiddleware(RequestDelegate next, ILogger<ExceptionHandlingMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await _next(context);
        }
        catch (Exception ex)
        {
            var correlationId = context.GetCorrelationId();
            _logger.LogError(ex, "Unhandled exception occurred (CorrelationId: {CorrelationId})", correlationId);
            await HandleExceptionAsync(context, ex, correlationId);
        }
    }

    private static async Task HandleExceptionAsync(HttpContext context, Exception exception, string correlationId)
    {
        context.Response.ContentType = "application/json";

        // Map exception type to HTTP status code
        var statusCode = exception switch
        {
            ArgumentException => HttpStatusCode.BadRequest,
            KeyNotFoundException => HttpStatusCode.NotFound,
            UnauthorizedAccessException => HttpStatusCode.Unauthorized,
            InvalidOperationException => HttpStatusCode.Conflict,
            TimeoutException => HttpStatusCode.ServiceUnavailable,
            HttpRequestException => HttpStatusCode.ServiceUnavailable,
            _ => HttpStatusCode.InternalServerError
        };

        // Look up error details from the central catalog
        var entry = ErrorCatalog.GetEntryForException(exception.GetType().Name);

        // For ArgumentException, use the exception's message instead of the generic catalog message
        // since it contains specific validation details
        var message = exception is ArgumentException && !string.IsNullOrEmpty(exception.Message)
            ? exception.Message
            : entry.Message;

        context.Response.StatusCode = (int)statusCode;

        var response = new
        {
            errorCode = ErrorCatalog.GetCodeForException(exception.GetType().Name),
            message,
            retryable = entry.Retryable,
            correlationId,
            nextAction = entry.NextAction
        };

        await context.Response.WriteAsync(JsonSerializer.Serialize(response));
    }
}

using System.Net;
using System.Text.Json;
using static PayGuard.AdminApi.Middleware.CorrelationIdHelper;

namespace PayGuard.AdminApi.Middleware;

/// <summary>
/// Exception handling middleware that translates exceptions into a standardized
/// error response with errorCode, correlationId, retryable flag, and nextAction.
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

        var (statusCode, errorCode, message, retryable, nextAction) = exception switch
        {
            ArgumentException e => (HttpStatusCode.BadRequest, "VALIDATION_ERROR", e.Message, false, "REVIEW_INPUT"),
            KeyNotFoundException e => (HttpStatusCode.NotFound, "NOT_FOUND", e.Message, false, "CONTACT_SUPPORT"),
            UnauthorizedAccessException => (HttpStatusCode.Unauthorized, "UNAUTHORIZED", "You are not authorized to perform this action", false, "NONE"),
            InvalidOperationException e => (HttpStatusCode.Conflict, "CONFLICT", e.Message, false, "REVIEW_INPUT"),
            TimeoutException => (HttpStatusCode.ServiceUnavailable, "SERVICE_TIMEOUT", "The request timed out. Please try again.", true, "RETRY"),
            HttpRequestException => (HttpStatusCode.ServiceUnavailable, "EXTERNAL_DOWN", "An external service is temporarily unavailable.", true, "RETRY"),
            _ => (HttpStatusCode.InternalServerError, "INTERNAL_ERROR", "An unexpected error occurred. Our team has been notified.", false, "CONTACT_SUPPORT")
        };

        context.Response.StatusCode = (int)statusCode;

        var response = new
        {
            errorCode,
            message,
            retryable,
            correlationId,
            nextAction
        };

        await context.Response.WriteAsync(JsonSerializer.Serialize(response));
    }
}

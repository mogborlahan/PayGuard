using System.Net;
using System.Text.Json;
using PayGuard.Admin.Domain;
using PayGuard.Admin.Infrastructure;
using PayGuard.Shared.Middleware;
using static PayGuard.Web.Middleware.CorrelationIdHelper;

namespace PayGuard.Web.Middleware;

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
            var statusCode = MapStatusCode(ex);

            // P8: exceptions that map to a 4xx are client errors (malformed/attacker-
            // controlled input), not server faults — log at Warning so they stay visible
            // in the error-events trail without polluting the server-error dashboard
            // (previously every FormatException from bad credential input surfaced as
            // an Error-level server event and a 500 response).
            var isClientError = (int)statusCode is >= 400 and < 500;
            if (isClientError)
                _logger.LogWarning("Client-error exception handled ({ExceptionType}, CorrelationId: {CorrelationId})", ex.GetType().Name, correlationId);
            else
                _logger.LogError(ex, "Unhandled exception occurred (CorrelationId: {CorrelationId})", correlationId);

            // Log to error events for trend analysis (best-effort, non-blocking)
            try
            {
                var errorService = context.RequestServices.GetService<ErrorEventsService>();
                if (errorService is not null)
                {
                    var category = MapExceptionToCategory(ex);
                    var userId = GetUserIdFromContext(context);
                    await errorService.LogErrorAsync(
                        ErrorSource.WebApi,
                        category,
                        isClientError ? ErrorSeverity.Warning : ErrorSeverity.Error,
                        ex.Message,
                        ex.GetType().Name,
                        ex.StackTrace,
                        correlationId,
                        userId,
                        context.Response.StatusCode > 0 ? (int)statusCode : 500);
                }
            }
            catch { /* Don't let error logging itself break the response */ }

            await HandleExceptionAsync(context, ex, correlationId, statusCode);
        }
    }

    private static ErrorCategory MapExceptionToCategory(Exception ex)
    {
        var typeName = ex.GetType().Name;
        return typeName switch
        {
            "UnauthorizedAccessException" => ErrorCategory.Authorization,
            "ArgumentException" or "ArgumentNullException" or "ArgumentOutOfRangeException" => ErrorCategory.Validation,
            "FormatException" or "InvalidDataException" => ErrorCategory.Validation,
            "KeyNotFoundException" => ErrorCategory.Internal,
            "TimeoutException" => ErrorCategory.ExternalService,
            "HttpRequestException" => ErrorCategory.ExternalService,
            "InvalidOperationException" => ErrorCategory.Internal,
            "NpgsqlException" or "PostgresException" => ErrorCategory.Database,
            "DbException" => ErrorCategory.Database,
            _ => ErrorCategory.Unknown
        };
    }

    /// <summary>Maps an exception to the HTTP status code the response should carry.
    /// Shared by the logging path (client-error classification) and the response writer
    /// so both always agree. FormatException → 400: the original 09-03 incident saw
    /// malformed base-64 credential input surface as a 500/server error.</summary>
    private static HttpStatusCode MapStatusCode(Exception exception) => exception switch
    {
        ArgumentException or FormatException => HttpStatusCode.BadRequest,
        KeyNotFoundException => HttpStatusCode.NotFound,
        UnauthorizedAccessException => HttpStatusCode.Unauthorized,
        InvalidOperationException => HttpStatusCode.Conflict,
        TimeoutException => HttpStatusCode.ServiceUnavailable,
        HttpRequestException => HttpStatusCode.ServiceUnavailable,
        _ => HttpStatusCode.InternalServerError
    };

    private static Guid? GetUserIdFromContext(HttpContext context)
    {
        var claim = context.User?.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier);
        if (claim is not null && Guid.TryParse(claim.Value, out var userId))
            return userId;
        return null;
    }

    private static async Task HandleExceptionAsync(
        HttpContext context, Exception exception, string correlationId, HttpStatusCode statusCode)
    {
        context.Response.ContentType = "application/json";

        // Look up error details from the central catalog
        var entry = ErrorCatalog.GetEntryForException(exception.GetType().Name);

        // In Production, never leak exception messages (may contain DB schema, connection details).
        // In Development/Staging, include the real message for debugging.
        var isProd = string.Equals(
            context.RequestServices.GetRequiredService<IHostEnvironment>().EnvironmentName,
            "Production", StringComparison.OrdinalIgnoreCase);

        var message = isProd
            ? entry.Message  // Generic catalog message — safe for production
            : exception is ArgumentException && !string.IsNullOrEmpty(exception.Message)
                ? exception.Message  // Include real message in dev/staging for debugging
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

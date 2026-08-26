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
                        ErrorSeverity.Error,
                        ex.Message,
                        ex.GetType().Name,
                        ex.StackTrace,
                        correlationId,
                        userId,
                        context.Response.StatusCode > 0 ? context.Response.StatusCode : 500);
                }
            }
            catch { /* Don't let error logging itself break the response */ }

            await HandleExceptionAsync(context, ex, correlationId);
        }
    }

    private static ErrorCategory MapExceptionToCategory(Exception ex)
    {
        var typeName = ex.GetType().Name;
        return typeName switch
        {
            "UnauthorizedAccessException" => ErrorCategory.Authorization,
            "ArgumentException" or "ArgumentNullException" or "ArgumentOutOfRangeException" => ErrorCategory.Validation,
            "KeyNotFoundException" => ErrorCategory.Internal,
            "TimeoutException" => ErrorCategory.ExternalService,
            "HttpRequestException" => ErrorCategory.ExternalService,
            "InvalidOperationException" => ErrorCategory.Internal,
            "NpgsqlException" or "PostgresException" => ErrorCategory.Database,
            "DbException" => ErrorCategory.Database,
            _ => ErrorCategory.Unknown
        };
    }

    private static Guid? GetUserIdFromContext(HttpContext context)
    {
        var claim = context.User?.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier);
        if (claim is not null && Guid.TryParse(claim.Value, out var userId))
            return userId;
        return null;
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

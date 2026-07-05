using System.Diagnostics;
using System.Security.Claims;
using PayGuard.Admin.Domain;
using PayGuard.Admin.Infrastructure;

namespace PayGuard.Web.Middleware;

/// <summary>
/// Middleware that automatically logs all mutating HTTP requests (POST, PUT, DELETE, PATCH)
/// to the <c>audit_logs</c> table. Captures the authenticated actor, action type,
/// entity type derived from the URL path, and request outcome.
///
/// Registration order matters: this should be placed after <c>UseAuthentication()</c>
/// and <c>UseAuthorization()</c> so that the actor identity is available, but before
/// <c>MapControllers()</c> so the response status code is finalized.
/// </summary>
public class AuditLoggingMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<AuditLoggingMiddleware> _logger;
    private static readonly HashSet<string> LoggedMethods = ["POST", "PUT", "DELETE", "PATCH"];

    // Path prefix to strip (everything before the entity name)
    private const string ApiPrefix = "/api/";

    public AuditLoggingMiddleware(
        RequestDelegate next,
        ILogger<AuditLoggingMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context, IServiceScopeFactory scopeFactory)
    {
        var method = context.Request.Method;

        // Only log mutating requests
        if (!LoggedMethods.Contains(method))
        {
            await _next(context);
            return;
        }

        var sw = Stopwatch.StartNew();

        try
        {
            await _next(context);
        }
        finally
        {
            sw.Stop();

            // Fire-and-forget the audit log write — never block the response
            _ = WriteAuditLogAsync(context, scopeFactory, method, sw.ElapsedMilliseconds);
        }
    }

    private async Task WriteAuditLogAsync(
        HttpContext context,
        IServiceScopeFactory scopeFactory,
        string method,
        long elapsedMs)
    {
        try
        {
            using var scope = scopeFactory.CreateScope();
            var repository = scope.ServiceProvider.GetRequiredService<AdminRepository>();

            var path = context.Request.Path.Value ?? "";
            var statusCode = context.Response.StatusCode;

            // Derive entity type and action from the URL path
            var (entityType, entityId) = ParsePath(path);

            // Extract the actor ID from JWT claims (if authenticated)
            var actorId = Guid.Empty;
            var nameIdClaim = context.User.FindFirst(ClaimTypes.NameIdentifier);
            if (nameIdClaim is not null && Guid.TryParse(nameIdClaim.Value, out var parsed))
            {
                actorId = parsed;
            }

            // Build a descriptive action string
            var action = $"{method} {path}";

            // Details include the HTTP status code and duration for observability
            var details = $"HTTP {statusCode} ({elapsedMs}ms)";

            var log = new AuditLog(
                adminId: actorId,
                action: action,
                entityType: entityType,
                entityId: entityId,
                details: details);

            await repository.AddAuditLogAsync(log);
        }
        catch (Exception ex)
        {
            // Never let audit logging failures affect the response
            _logger.LogWarning(ex, "Failed to write audit log for {Method} {Path}", method, context.Request.Path);
        }
    }

    /// <summary>
    /// Extracts the entity type and optional entity ID from the URL path.
    /// Examples:
    ///   /api/transactions          → ("Transaction", "")
    ///   /api/transactions/{id}     → ("Transaction", "{id}")
    ///   /api/admin/users/{id}/disable → ("Admin/User", "{id}")
    ///   /api/auth/register         → ("Auth", "")
    /// </summary>
    private static (string entityType, string entityId) ParsePath(string path)
    {
        if (!path.StartsWith(ApiPrefix, StringComparison.OrdinalIgnoreCase))
            return ("Other", "");

        var segments = path[ApiPrefix.Length..]
            .Trim('/')
            .Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        if (segments.Length == 0)
            return ("Other", "");

        // First segment is the controller name (plural) → singularize
        var entityType = Singularize(segments[0]);

        // If the second segment is a GUID, it's an entity ID
        var entityId = "";
        if (segments.Length >= 2)
        {
            var candidate = segments[1];
            if (Guid.TryParse(candidate, out _))
            {
                entityId = candidate;
            }

            // For sub-routes like admin/users/{id}/disable, prefix with parent entity
            if (segments.Length >= 3 && segments[0] == "admin" && segments.Length > 2)
            {
                entityType = $"Admin/{Singularize(segments[1])}";
            }
        }

        return (entityType, entityId);
    }

    /// <summary>
    /// Crudely singularizes English nouns by removing trailing 's', 'es', or 'ies'.
    /// </summary>
    private static string Singularize(string word)
    {
        if (word.EndsWith("ies", StringComparison.OrdinalIgnoreCase))
            return word[..^3] + "y";
        if (word.EndsWith("ses", StringComparison.OrdinalIgnoreCase) ||
            word.EndsWith("xes", StringComparison.OrdinalIgnoreCase) ||
            word.EndsWith("ches", StringComparison.OrdinalIgnoreCase) ||
            word.EndsWith("shes", StringComparison.OrdinalIgnoreCase))
            return word[..^2];
        if (word.EndsWith('s') && word.Length > 1)
            return word[..^1];
        return word;
    }
}

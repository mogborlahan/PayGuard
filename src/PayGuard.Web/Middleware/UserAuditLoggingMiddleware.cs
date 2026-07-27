using System.Diagnostics;
using System.Security.Claims;
using PayGuard.Admin.Domain;
using PayGuard.Admin.Infrastructure;

namespace PayGuard.Web.Middleware;

/// <summary>
/// Middleware that automatically logs user-side mutating HTTP requests (POST, PUT, DELETE, PATCH)
/// to the admin.audit_logs table with ActorType='User'.
/// Mirrors the Admin API's AuditLoggingMiddleware but captures user actions from the User API.
/// Placed after UseAuthentication/UseAuthorization so actor identity is available.
/// </summary>
public class UserAuditLoggingMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<UserAuditLoggingMiddleware> _logger;
    private static readonly HashSet<string> LoggedMethods = ["POST", "PUT", "DELETE", "PATCH"];
    private const string ApiPrefix = "/api/v1/";

    // Routes to skip — auth endpoints, health checks, webhooks, static files
    private static readonly HashSet<string> SkipPrefixes =
    [
        "/api/v1/auth/", "/api/health", "/swagger", "/api/v1/paystack",
        "/api/v1/payment-links/landing", "/api/v1/payment-links/error",
        "/api/v1/notifications/device-token"
    ];

    public UserAuditLoggingMiddleware(
        RequestDelegate next,
        ILogger<UserAuditLoggingMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context, IServiceScopeFactory scopeFactory)
    {
        var method = context.Request.Method;

        if (!LoggedMethods.Contains(method))
        {
            await _next(context);
            return;
        }

        var path = context.Request.Path.Value ?? "";

        // Skip noisy/non-action endpoints
        foreach (var prefix in SkipPrefixes)
        {
            if (path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                await _next(context);
                return;
            }
        }

        var sw = Stopwatch.StartNew();

        var (entityType, entityId) = ParsePath(path);
        var actorId = Guid.Empty;
        var nameIdClaim = context.User.FindFirst(ClaimTypes.NameIdentifier);
        if (nameIdClaim is not null && Guid.TryParse(nameIdClaim.Value, out var parsed))
            actorId = parsed;

        try
        {
            await _next(context);
        }
        finally
        {
            sw.Stop();
            // Write audit log inside finally so it executes even on exception
            var statusCode = context.Response.StatusCode;
            var action = $"{method} {path}";
            var details = $"HTTP {statusCode} ({sw.ElapsedMilliseconds}ms)";
            await WriteAuditLogAsync(scopeFactory, actorId, action, entityType, entityId, details);

            // Also write to Immudb if the service is available
            try
            {
                using var scope = scopeFactory.CreateScope();
                var immudb = scope.ServiceProvider.GetService<PayGuard.Admin.Infrastructure.ImmuDbAuditService>();
                if (immudb is not null)
                    await immudb.WriteAuditAsync(actorId, action, entityType, entityId, details);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to write user audit entry to immudb");
            }
        }
    }

    private async Task WriteAuditLogAsync(
        IServiceScopeFactory scopeFactory,
        Guid actorId,
        string action,
        string entityType,
        string entityId,
        string details)
    {
        try
        {
            using var scope = scopeFactory.CreateScope();
            var repository = scope.ServiceProvider.GetRequiredService<AdminRepository>();

            var log = new AuditLog(
                adminId: actorId,
                action: action,
                entityType: entityType,
                entityId: entityId,
                details: details,
                actorType: "User");

            await repository.AddAuditLogAsync(log);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to write user audit log for {Action}", action);
        }
    }

    private static (string entityType, string entityId) ParsePath(string path)
    {
        if (!path.StartsWith(ApiPrefix, StringComparison.OrdinalIgnoreCase))
            return ("Other", "");

        var segments = path[ApiPrefix.Length..]
            .Trim('/')
            .Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        if (segments.Length == 0)
            return ("Other", "");

        var entityType = Singularize(segments[0]);
        var entityId = "";

        if (segments.Length >= 2)
        {
            var candidate = segments[1];
            if (Guid.TryParse(candidate, out _))
                entityId = candidate;
        }

        return (entityType, entityId);
    }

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

using System.Diagnostics;
using System.Security.Claims;
using PayGuard.Admin.Domain;
using PayGuard.Admin.Infrastructure;
using PayGuard.AdminApi.Infrastructure;

namespace PayGuard.AdminApi.Middleware;

/// <summary>
/// Middleware that automatically logs all mutating HTTP requests (POST, PUT, DELETE, PATCH)
/// to both the PostgreSQL audit_logs table AND the immudb immutable audit store.
/// Placed after UseAuthentication/UseAuthorization so actor identity is available,
/// and before MapControllers() so the response status code is finalized.
/// Dual-write ensures availability even if immudb is temporarily unreachable.
/// </summary>
public class AuditLoggingMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<AuditLoggingMiddleware> _logger;
    private static readonly HashSet<string> LoggedMethods = ["POST", "PUT", "DELETE", "PATCH"];
    private const string ApiPrefix = "/api/v1/";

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

        if (!LoggedMethods.Contains(method))
        {
            await _next(context);
            return;
        }

        var sw = Stopwatch.StartNew();

        var path = context.Request.Path.Value ?? "";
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
            var immudb = scope.ServiceProvider.GetRequiredService<ImmuDbAuditService>();

            // PostgreSQL audit log (primary, durable)
            var log = new AuditLog(
                adminId: actorId,
                action: action,
                entityType: entityType,
                entityId: entityId,
                details: details,
                actorType: "Admin");

            await repository.AddAuditLogAsync(log);

            // immudb immutable audit (secondary, tamper-proof)
            _ = immudb.WriteAuditAsync(actorId, action, entityType, entityId, details);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to write audit log for {Action}", action);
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

            if (segments.Length >= 3 && segments[0] == "admin" && segments.Length > 2)
                entityType = $"Admin/{Singularize(segments[1])}";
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

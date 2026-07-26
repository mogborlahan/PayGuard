using System.Diagnostics;
using System.Security.Claims;
using PayGuard.Admin.Domain;
using PayGuard.Admin.Infrastructure;

namespace PayGuard.AdminApi.Middleware;

/// <summary>
/// Middleware that automatically logs all mutating HTTP requests (POST, PUT, DELETE, PATCH)
/// to the audit_logs table. Placed after UseAuthentication/UseAuthorization so actor identity
/// is available, and before MapControllers() so the response status code is finalized.
/// </summary>
public class AuditLoggingMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<AuditLoggingMiddleware> _logger;
    private static readonly HashSet<string> LoggedMethods = ["POST", "PUT", "DELETE", "PATCH"];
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
            var (entityType, entityId) = ParsePath(path);

            var actorId = Guid.Empty;
            var nameIdClaim = context.User.FindFirst(ClaimTypes.NameIdentifier);
            if (nameIdClaim is not null && Guid.TryParse(nameIdClaim.Value, out var parsed))
                actorId = parsed;

            var action = $"{method} {path}";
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
            _logger.LogWarning(ex, "Failed to write audit log for {Method} {Path}", method, context.Request.Path);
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

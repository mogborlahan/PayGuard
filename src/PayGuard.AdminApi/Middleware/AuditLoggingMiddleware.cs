using System.Diagnostics;
using System.Security.Claims;
using System.Text.RegularExpressions;
using PayGuard.Admin.Domain;
using PayGuard.Admin.Infrastructure;
using PayGuard.AdminApi.Infrastructure;

namespace PayGuard.AdminApi.Middleware;

/// <summary>
/// Masks personally identifiable information (PII) in strings before they are
/// written to the audit log. Ensures NIN, BVN, phone numbers, and email addresses
/// are not stored in plaintext in audit records.
/// Follows the PayGuard Audit Trail Architecture spec data sensitivity requirements.
/// </summary>
internal static class AuditPiiMasker
{
    // Nigerian NIN or BVN: exactly 11 digits (both use same pattern)
    private static readonly Regex ElevenDigitPattern = new(@"\b\d{11}\b", RegexOptions.Compiled);
    // Phone numbers: Nigerian mobile (0?80/81/90/70...) or international (+234...)
    private static readonly Regex PhonePattern = new(@"\+?234[0-9]{10}\b|0[789][01][0-9]{8}\b", RegexOptions.Compiled);
    // Email addresses
    private static readonly Regex EmailPattern = new(@"[a-zA-Z0-9._%+-]+@[a-zA-Z0-9.-]+\.[a-zA-Z]{2,}", RegexOptions.Compiled);

    /// <summary>
    /// Masks all PII patterns found in the input string.
    /// NIN/BVN: shows last 4 digits only (e.g. *******1234)
    /// Phone: shows last 4 digits only (e.g. +234********80)
    /// Email: shows first character and domain (e.g. j***@domain.com)
    /// </summary>
    public static string MaskPii(string? input)
    {
        if (string.IsNullOrEmpty(input)) return input ?? string.Empty;

        var result = input;

        // Mask phone numbers first (more specific pattern)
        result = PhonePattern.Replace(result, m =>
        {
            var v = m.Value;
            return v.Length >= 8
                ? v[..^4].ReplaceCharsWith('*') + v[^4..]
                : "****";
        });

        // Mask emails
        result = EmailPattern.Replace(result, m =>
        {
            var email = m.Value;
            var atIndex = email.IndexOf('@');
            if (atIndex <= 1) return "*" + email[atIndex..];
            return email[0] + "****" + email[atIndex..];
        });

        // Mask NIN/BVN (11-digit numbers not caught by phone patterns)
        result = ElevenDigitPattern.Replace(result, m =>
        {
            var v = m.Value;
            // Only mask if all digits (catches NIN and BVN)
            if (v.Length == 11 && v.All(char.IsDigit))
                return "*******" + v[^4..];
            return v;
        });

        return result;
    }

    private static string ReplaceCharsWith(this string s, char c)
    {
        return new string(c, s.Length);
    }
}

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

            // Mask PII before persisting to audit log — applied to action and entityId
            // as well as details, so identifiers (e.g. phone-number-keyed entity IDs)
            // cannot leak into the trail (§1 of PAYGUARD_AUDIT_TRAIL_ARCHITECTURE).
            var maskedAction = AuditPiiMasker.MaskPii(action);
            var maskedEntityId = AuditPiiMasker.MaskPii(entityId);
            var maskedDetails = AuditPiiMasker.MaskPii(details);

            // PostgreSQL audit log (primary, durable)
            var log = new AuditLog(
                adminId: actorId,
                action: maskedAction,
                entityType: entityType,
                entityId: maskedEntityId,
                details: maskedDetails,
                actorType: "Admin");

            await repository.AddAuditLogAsync(log);

            // immudb immutable audit (secondary, tamper-proof)
            _ = immudb.WriteAuditAsync(actorId, maskedAction, entityType, maskedEntityId, maskedDetails);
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

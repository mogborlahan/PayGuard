using System.Diagnostics;
using System.Security.Claims;
using System.Text.RegularExpressions;
using PayGuard.Admin.Domain;
using PayGuard.Admin.Infrastructure;

namespace PayGuard.Web.Middleware;

/// <summary>
/// Middleware that automatically logs user-side HTTP requests (POST, PUT, DELETE, PATCH, and key GET actions)
/// to the admin.audit_logs table with ActorType='User'.
/// Mirrors the Admin API's AuditLoggingMiddleware but captures user actions from the User API.
/// Also logs key read-only actions (escrow ID resolution, payment link views) that represent
/// meaningful user decisions, not just data fetches.
/// Placed after UseAuthentication/UseAuthorization so actor identity is available.
/// </summary>
/// <remarks>
/// §28 audit-inventory map (hardening roadmap R-6) — where each named event class is recorded:
/// <list type="bullet">
/// <item>Escrow-link creation (incl. directed/open type, authorization version) → PaymentLinksController "PaymentLinkCreated" row.</item>
/// <item>Escrow-link redemption (incl. open-link claimant) → PaymentLinksController "PaymentLinkRedeemed" row.</item>
/// <item>Escrow-link expiration → PaymentLinkService.ProcessExpiredLinksAsync marks links Expired; the creation row's expiresAt is the audit trail anchor.</item>
/// <item>Credential/authorization-version rotation → KYCController "CredentialsRotated" row (user-attributable per §27.12).</item>
/// <item>Transport facts (who called which mutating route, HTTP result, latency) → this middleware, one row per audited request.</item>
/// <item>Failed redemption attempts / lockout rejections → append-only LinkAccessAttempt rows (Escrow DbContext), not this chain.</item>
/// <item>Admin/operator actions → Admin API's AuditLoggingMiddleware (ActorType="Admin").</item>
/// </list>
/// §29: audit action strings carry route SHAPES, never secrets — payment-link tokens are
/// redacted to "&lt;redacted&gt;" below before a row is written.
/// </remarks>
public class UserAuditLoggingMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<UserAuditLoggingMiddleware> _logger;
    private static readonly HashSet<string> LoggedMethods = ["POST", "PUT", "DELETE", "PATCH"];
    private const string ApiPrefix = "/api/v1/";

    // Mutating GET routes that represent meaningful user actions (not just data fetches)
    // These routes are logged even though they use GET because they represent
    // intentional user decisions like verifying an escrow ID or viewing a payment link.
    private static readonly HashSet<string> AuditedGetPrefixes =
    [
        "/api/v1/escrow/resolve/",       // Seller verifies buyer's escrow ID
        "/api/v1/payment-links/"          // User views/verifies a payment link
    ];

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

        // Determine if this request should be audited
        // 1. All mutating methods (POST/PUT/DELETE/PATCH)
        // 2. Specific GET routes that represent meaningful user actions
        var isMutating = LoggedMethods.Contains(method);
        var isAuditedGet = method == "GET" && AuditedGetPrefixes.Any(p =>
            path.StartsWith(p, StringComparison.OrdinalIgnoreCase));

        if (!isMutating && !isAuditedGet)
        {
            await _next(context);
            return;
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
            var statusCode = context.Response.StatusCode;
            var redactedPath = RedactLinkTokens(path);
            var action = $"{method} {redactedPath}";
            var details = $"HTTP {statusCode} ({sw.ElapsedMilliseconds}ms)";

            // The repository transaction durably enqueues immutable delivery work.
            using var scope = scopeFactory.CreateScope();
            await WriteAuditLogAsync(scope, actorId, action, entityType, entityId, details);
        }
    }

    /// <summary>
    /// §29: payment-link tokens are 64-char lowercase hex (256-bit secrets, spec §6.1).
    /// A raw token arriving in a request path (redeem/decline/view routes, the hosted
    /// landing form) must never enter the hash-chained audit log — the chain is
    /// tamper-resistant and append-only, so a leaked secret could not even be edited
    /// out afterwards. The route shape (which is what operators need) is preserved.
    /// </summary>
    private static readonly Regex LinkTokenInPath = new(
        @"(?:/api/v1/payment-links/|/pay/)(?<token>[0-9a-f]{64})(?![0-9a-f])",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    internal static string RedactLinkTokens(string path) =>
        LinkTokenInPath.Replace(path, m => m.Value[..^64] + "<redacted>");

    private async Task WriteAuditLogAsync(
        IServiceScope scope,
        Guid actorId,
        string action,
        string entityType,
        string entityId,
        string details)
    {
        try
        {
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

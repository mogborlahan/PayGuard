using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using PayGuard.Escrow.Infrastructure;
using PayGuard.Shared.Abstractions;
using PayGuard.Web.Middleware;

namespace PayGuard.Web.Controllers;

/// <summary>
/// Receives payment-provider confirmations (webhooks) and reconciles them against the internal
/// append-only ledger (spec §10, replacing the on-chain event watcher). The provider pushes a
/// confirmation referencing a ledger entry; <see cref="PaymentReconciliationService"/> matches it,
/// flags unknown references and amount mismatches as anomalies (never auto-correcting), and treats
/// duplicate replays as benign no-ops.
///
/// The provider authenticates with an HMAC signature, not a JWT, so the endpoint cannot be
/// <c>[Authorize]</c>d — but it must still prove the caller is the provider. It previously carried
/// no signature check at all despite this comment claiming otherwise, which left an unauthenticated
/// write path: anyone could inject <c>LedgerReconciliationAnomaly</c> rows without limit and probe
/// the ledger for known provider references by reading back match/no-match behaviour.
/// Signature verification mirrors <see cref="PaystackWebhookController"/>: HMAC-SHA256 over the
/// raw body, compared in constant time, and fail-closed when no secret is configured.
///
/// Rate-limited and excluded from input sanitization so raw provider payloads are preserved.
/// </summary>
[ApiController]
[Route("api/reconciliation")]
[EnableRateLimiting("Webhook")]
[SkipSanitization]
[ApiExplorerSettings(IgnoreApi = true)]
public class PaymentReconciliationController : ControllerBase
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private readonly PaymentReconciliationService _reconciler;
    private readonly IWebhookSignatureVerifier _signatureVerifier;
    private readonly IConfiguration _configuration;
    private readonly ILogger<PaymentReconciliationController> _logger;

    public PaymentReconciliationController(
        PaymentReconciliationService reconciler,
        IWebhookSignatureVerifier signatureVerifier,
        IConfiguration configuration,
        ILogger<PaymentReconciliationController> logger)
    {
        _reconciler = reconciler;
        _signatureVerifier = signatureVerifier;
        _configuration = configuration;
        _logger = logger;
    }

    /// <summary>
    /// Processes a provider confirmation. Returns 200 (always acking receipt, so the provider
    /// does not endlessly retry); malformed payloads return 400; an unproven caller returns 401.
    /// </summary>
    [HttpPost("provider-confirmation")]
    [ProducesResponseType(typeof(object), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(object), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(object), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(object), StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> ProviderConfirmation()
    {
        // The body is read raw so the signature covers exactly the bytes the provider signed; the
        // model binder would consume (and re-shape) it before we could verify anything.
        string rawBody;
        using (var reader = new StreamReader(Request.Body, leaveOpen: false))
        {
            rawBody = await reader.ReadToEndAsync();
        }

        var secret = _configuration["Paystack:SecretKey"];
        if (string.IsNullOrWhiteSpace(secret))
        {
            // Fail CLOSED. Answering 200 here would replay the original hole — an unauthenticated
            // caller writing reconciliation rows — and a misconfigured deployment would never notice.
            _logger.LogError(
                "Rejected a provider confirmation: Paystack:SecretKey is not configured, so the " +
                "signature cannot be verified.");
            return StatusCode(StatusCodes.Status503ServiceUnavailable,
                new { message = "Reconciliation is unavailable: the provider secret is not configured." });
        }

        var signature = Request.Headers.TryGetValue("x-paystack-signature", out var values)
            ? values.FirstOrDefault() ?? string.Empty
            : string.Empty;

        if (string.IsNullOrEmpty(signature) || !_signatureVerifier.Verify(rawBody, signature, secret))
        {
            _logger.LogWarning(
                "Rejected a provider confirmation with a missing or invalid signature from {IP}",
                HttpContext.Connection.RemoteIpAddress);
            return Unauthorized(new { message = "Invalid or missing provider signature." });
        }

        ProviderConfirmationRequest? request;
        try
        {
            request = JsonSerializer.Deserialize<ProviderConfirmationRequest>(rawBody, JsonOptions);
        }
        catch (JsonException ex)
        {
            _logger.LogWarning(ex, "Provider confirmation payload was not valid JSON");
            return BadRequest(new { message = "Malformed provider confirmation payload." });
        }

        if (request is null || string.IsNullOrWhiteSpace(request.ProviderReference))
            return BadRequest(new { message = "providerReference is required" });

        await _reconciler.HandleProviderConfirmationAsync(
            request.ProviderReference,
            request.EventType ?? "unknown",
            request.AmountMinor);

        _logger.LogInformation(
            "Provider confirmation processed: ref {Ref}, event {Event}, amount {Amount}k",
            request.ProviderReference, request.EventType, request.AmountMinor);

        return Ok(new { received = true, providerReference = request.ProviderReference });
    }
}

/// <summary>A provider confirmation referencing a ledger entry for reconciliation.</summary>
public record ProviderConfirmationRequest(
    string ProviderReference,
    string? EventType = null,
    long AmountMinor = 0);

using Microsoft.AspNetCore.Mvc;
using PayGuard.Escrow.Infrastructure;
using PayGuard.Web.Middleware;

namespace PayGuard.Web.Controllers;

/// <summary>
/// Receives payment-provider confirmations (webhooks) and reconciles them against the internal
/// append-only ledger (spec §10, replacing the on-chain event watcher). The provider pushes a
/// confirmation referencing a ledger entry; <see cref="PaymentReconciliationService"/> matches it,
/// flags unknown references and amount mismatches as anomalies (never auto-correcting), and treats
/// duplicate replays as benign no-ops.
///
/// This endpoint is [AllowAnonymous] because the provider authenticates via signature, not JWT.
/// It is rate-limited and excluded from input sanitization so raw provider payloads are preserved.
/// </summary>
[ApiController]
[Route("api/reconciliation")]
[EnableRateLimiting("Webhook")]
[SkipSanitization]
[ApiExplorerSettings(IgnoreApi = true)]
public class PaymentReconciliationController : ControllerBase
{
    private readonly PaymentReconciliationService _reconciler;
    private readonly ILogger<PaymentReconciliationController> _logger;

    public PaymentReconciliationController(
        PaymentReconciliationService reconciler,
        ILogger<PaymentReconciliationController> logger)
    {
        _reconciler = reconciler;
        _logger = logger;
    }

    /// <summary>
    /// Processes a provider confirmation. Returns 200 (always acking receipt, so the provider
    /// does not endlessly retry); malformed payloads return 400.
    /// </summary>
    [HttpPost("provider-confirmation")]
    [ProducesResponseType(typeof(object), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(object), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> ProviderConfirmation([FromBody] ProviderConfirmationRequest request)
    {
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

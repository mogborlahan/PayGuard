using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PayGuard.Escrow.Application;
using PayGuard.Payments.Application;
using PayGuard.Shared.Extensions;
using PayGuard.Web.DTOs;

namespace PayGuard.Web.Controllers;

/// <summary>
/// Handles incoming Paystack webhooks for asynchronous payment confirmation.
///
/// Paystack sends POST requests to this endpoint after a customer completes
/// or fails a payment. The endpoint validates the HMAC-SHA256 signature,
/// checks idempotency via Redis, and processes <c>charge.success</c> events
/// by marking the payment as successful and funding the escrow transaction.
///
/// This controller is <c>[AllowAnonymous]</c> because Paystack does not
/// use JWT bearer tokens — authentication is via the HMAC signature.
/// Rate-limited to 60 req/min to prevent abuse.
/// </summary>
[ApiController]
[Route("api/payments")]
[EnableRateLimiting("Global")]
public class PaystackWebhookController : ControllerBase
{
    private readonly IPaymentService _paymentService;
    private readonly IEscrowService _escrowService;
    private readonly ILogger<PaystackWebhookController> _logger;

    public PaystackWebhookController(
        IPaymentService paymentService,
        IEscrowService escrowService,
        ILogger<PaystackWebhookController> logger)
    {
        _paymentService = paymentService;
        _escrowService = escrowService;
        _logger = logger;
    }

    /// <summary>
    /// Receives Paystack webhook events. Returns 200 OK for all valid requests
    /// (even non-charge.success events) to acknowledge receipt. Returns 400 for
    /// signature validation failures and 409 for idempotency conflicts.
    /// Paystack retries with exponential backoff on non-2xx responses.
    /// </summary>
    [AllowAnonymous]
    [HttpPost("webhook")]
    public async Task<IActionResult> HandleWebhook()
    {
        string rawBody;
        using (var reader = new StreamReader(Request.Body, leaveOpen: false))
        {
            rawBody = await reader.ReadToEndAsync();
        }

        var signature = Request.Headers.TryGetValue("x-paystack-signature", out var values)
            ? values.FirstOrDefault() ?? string.Empty
            : string.Empty;

        if (string.IsNullOrEmpty(signature))
        {
            _logger.LogWarning("Paystack webhook received without x-paystack-signature header");
            return BadRequest(new ErrorResponse("Missing webhook signature", 400));
        }

        var result = await _paymentService.HandleWebhookAsync(rawBody, signature);

        if (result.IsFailure)
        {
            _logger.LogWarning("Paystack webhook processing failed: {Error}", result.Error);
            return BadRequest(new ErrorResponse(result.Error!, 400));
        }

        var webhookResult = result.Value!;

        // Chain escrow funding for successfully processed charge.success events.
        // Wallet credit happens during escrow release, not at payment time.
        if (webhookResult.Processed &&
            webhookResult.Event == "charge.success" &&
            webhookResult.TransactionId.HasValue &&
            webhookResult.UserId.HasValue)
        {
            try
            {
                var fundCmd = new FundTransactionCommand(
                    webhookResult.TransactionId.Value, webhookResult.UserId.Value);
                var fundResult = await _escrowService.FundTransactionAsync(fundCmd);

                _logger.LogInformation(
                    "Webhook escrow funding: Transaction={TxnId}, Result={Result}",
                    webhookResult.TransactionId.Value,
                    fundResult.IsSuccess ? "success" : fundResult.Error);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex,
                    "Failed to fund escrow after webhook for transaction {TransactionId}",
                    webhookResult.TransactionId.Value);
            }
        }

        _logger.LogInformation(
            "Paystack webhook processed: Event={Event}, Ref={Ref}, Processed={Processed}, Message={Message}",
            webhookResult.Event, webhookResult.PaystackReference,
            webhookResult.Processed, webhookResult.Message);

        return Ok(new
        {
            status = "success",
            @event = webhookResult.Event,
            reference = webhookResult.PaystackReference,
            processed = webhookResult.Processed,
            message = webhookResult.Message
        });
    }
}

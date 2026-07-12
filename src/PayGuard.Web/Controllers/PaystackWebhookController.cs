using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PayGuard.Escrow.Application;
using PayGuard.Escrow.Infrastructure;
using PayGuard.Payments.Application;
using PayGuard.Payments.Infrastructure;
using PayGuard.Shared.Extensions;
using PayGuard.Shared.DTOs;
using PayGuard.Web.DTOs;
using PayGuard.Web.Middleware;
using PayGuard.Wallet.Application;
using PayGuard.Wallet.Infrastructure;
using PayGuard.Payments.Domain;

namespace PayGuard.Web.Controllers;

/// <summary>
/// Handles incoming Paystack webhooks for asynchronous payment confirmation.
///
/// Paystack sends POST requests to this endpoint after a customer completes
/// or fails a payment. The endpoint validates the HMAC-SHA256 signature,
/// checks idempotency via Redis, and processes <c>charge.success</c> events
/// by marking the payment as successful and funding the escrow transaction
/// or crediting the user's wallet for virtual account deposits.
///
/// This controller is <c>[AllowAnonymous]</c> because Paystack does not
/// use JWT bearer tokens — authentication is via the HMAC signature.
/// Rate-limited to 60 req/min to prevent abuse.
/// </summary>
[ApiController]
[Route("api/payments")]
[EnableRateLimiting("Webhook")]
[SkipSanitization]
[ApiExplorerSettings(IgnoreApi = true)]
public class PaystackWebhookController : ControllerBase
{
    private readonly PaymentService _paymentService;
    private readonly EscrowService _escrowService;
    private readonly WalletService _walletService;
    private readonly PaymentLinkService _paymentLinkService;
    private readonly ILogger<PaystackWebhookController> _logger;

    public PaystackWebhookController(
        PaymentService paymentService,
        EscrowService escrowService,
        WalletService walletService,
        PaymentLinkService paymentLinkService,
        ILogger<PaystackWebhookController> logger)
    {
        _paymentService = paymentService;
        _escrowService = escrowService;
        _walletService = walletService;
        _paymentLinkService = paymentLinkService;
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
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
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

        if (webhookResult.Processed &&
            webhookResult.Event == "charge.success" &&
            webhookResult.UserId.HasValue &&
            webhookResult.Amount.HasValue)
        {
            if (webhookResult.IsVirtualAccountFunding)
            {
                // Virtual account deposit — credit the user's wallet directly
                await CreditWalletFromVirtualAccountFundingAsync(webhookResult);
            }
            else if (webhookResult.TransactionId.HasValue)
            {
                // Standard escrow payment — fund the escrow transaction
                // Note: payment-link.paid events are published by PaymentService.HandleWebhookAsync
                await FundEscrowTransactionAsync(webhookResult);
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

    /// <summary>
    /// Credits the user's wallet from a virtual account deposit.
    /// The payment record has already been created by <see cref="PaymentService.HandleWebhookAsync"/>.
    /// </summary>
    private async Task CreditWalletFromVirtualAccountFundingAsync(WebhookResult webhookResult)
    {
        try
        {
            var creditCmd = new CreditWalletCommand(
                webhookResult.UserId!.Value,
                webhookResult.Amount!.Value,
                "NGN",
                $"DVA-{webhookResult.PaystackReference}"[..20],
                $"Virtual account deposit — ref: {webhookResult.PaystackReference}");

            var creditResult = await _walletService.CreditAsync(creditCmd);

            _logger.LogInformation(
                "Virtual account wallet credit: User={UserId}, Amount={Amount}, Result={Result}",
                webhookResult.UserId.Value,
                webhookResult.Amount.Value,
                creditResult.IsSuccess ? "success" : creditResult.Error);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex,
                "Failed to credit wallet from virtual account deposit for user {UserId}, ref {Ref}",
                webhookResult.UserId!.Value, webhookResult.PaystackReference);
        }
    }

    /// <summary>
    /// Funds an escrow transaction after a standard Paystack payment is confirmed.
    /// </summary>
    private async Task FundEscrowTransactionAsync(WebhookResult webhookResult)
    {
        try
        {
            var fundCmd = new FundTransactionCommand(
                webhookResult.TransactionId!.Value, webhookResult.UserId!.Value);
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
                webhookResult.TransactionId!.Value);
        }
    }
}

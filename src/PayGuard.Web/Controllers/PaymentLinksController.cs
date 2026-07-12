using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PayGuard.Escrow.Application;
using PayGuard.Escrow.Infrastructure;
using PayGuard.Payments.Application;
using PayGuard.Payments.Domain;
using PayGuard.Payments.Infrastructure;
using PayGuard.Shared.Extensions;
using PayGuard.Shared.DTOs;
using PayGuard.Web.DTOs;
using PayGuard.Web.Middleware;

using PayGuard.Web.Models;

namespace PayGuard.Web.Controllers;

/// <summary>
/// Manages the full payment link lifecycle: creation (seller), redemption (buyer),
/// listing, analytics, and the hosted landing page at /pay/{token}.
/// </summary>
[ApiController]
[Route("api/v1/payment-links")]
public class PaymentLinksController : BaseController
{
    private readonly PaymentLinkService _paymentLinkService;
    private readonly EscrowService _escrowService;
    private readonly ILogger<PaymentLinksController> _logger;

    public PaymentLinksController(
        PaymentLinkService paymentLinkService,
        EscrowService escrowService,
        ILogger<PaymentLinksController> logger)
    {
        _paymentLinkService = paymentLinkService;
        _escrowService = escrowService;
        _logger = logger;
    }

    /// <summary>
    /// Returns a fee preview — seller-side payout calculation without creating a link.
    /// Useful for showing real-time fee breakdown as the seller types.
    /// </summary>
    [HttpGet("fee-preview")]
    [Authorize(Roles = "Seller,SuperAdmin,SupportAgent,Admin")]
    [ProducesResponseType(typeof(FeePreviewResult), 200)]
    public IActionResult GetFeePreview(
        [FromQuery] decimal unitPrice,
        [FromQuery] int quantity = 1,
        [FromQuery] string currency = "NGN")
    {
        if (unitPrice <= 0)
            return BadRequest(new ErrorResponse("Unit price must be greater than zero", 400));
        if (quantity <= 0)
            return BadRequest(new ErrorResponse("Quantity must be greater than zero", 400));

        var preview = PaymentLinkService.GetFeePreview(unitPrice, quantity, currency.ToUpperInvariant());
        return Ok(preview);
    }

    /// <summary>Creates a new payment link (seller action).</summary>
    [HttpPost]
    [Authorize(Roles = "Seller,SuperAdmin,SupportAgent,Admin")]
    [ProducesResponseType(typeof(PaymentLinkResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> CreateLink([FromBody] CreatePaymentLinkRequest request)
    {
        var userId = GetUserId();
        var command = new CreatePaymentLinkCommand(
            userId, request.Description, request.DetailedDescription, request.Category,
            request.Quantity, request.UnitPrice, request.Currency ?? "NGN",
            request.ExpiresAt, request.InspectionWindowHours);

        var result = await _paymentLinkService.CreateLinkAsync(command);
        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        return Ok(result.Value!);
    }

    /// <summary>
    /// Retrieves a payment link by token and records a view.
    /// This is the API used by the hosted landing page.
    /// Rate-limited: 20/min.
    /// </summary>
    [HttpGet("{token}")]
    [EnableRateLimiting("PayLink")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(PaymentLinkResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 404)]
    public async Task<IActionResult> GetLink(string token)
    {
        var result = await _paymentLinkService.GetLinkAsync(token);
        if (result.IsFailure)
            return NotFound(new ErrorResponse(result.Error!, 404));

        return Ok(result.Value!);
    }

    /// <summary>
    /// Redeems a payment link — creates an escrow transaction for the linked item.
    /// The buyer must be authenticated. Rate-limited: 20/min.
    /// If the request is a browser form submission (Content-Type: form-urlencoded),
    /// redirects to the landing page with success feedback instead of returning JSON.
    /// </summary>
    [HttpPost("{token}/redeem")]
    [Authorize]
    [EnableRateLimiting("PayLink")]
    [ProducesResponseType(typeof(object), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> RedeemLink(string token)
    {
        var buyerId = GetUserId();

        // If the seller is redeeming their own link, reject it
        var link = await _paymentLinkService.GetLinkAsync(token);
        if (link.IsFailure)
            return BadRequest(new ErrorResponse(link.Error!, 400));

        var linkData = link.Value!;
        if (buyerId == linkData.SellerUserId)
            return BadRequest(new ErrorResponse("You cannot redeem your own payment link", 400));

        // Create an escrow transaction for the linked amount (excluding buyer fee)
        var createCmd = new CreateTransactionCommand(
            BuyerId: buyerId,
            SellerId: linkData.SellerUserId,
            Amount: linkData.EscrowAmount,
            Currency: linkData.Currency,
            Description: $"[{linkData.Category}] {linkData.Description} — {linkData.DetailedDescription}",
            TimelineDays: linkData.InspectionWindowHours > 0
                ? Math.Max(1, linkData.InspectionWindowHours / 24)
                : 7);

        var txnResult = await _escrowService.CreateTransactionAsync(createCmd);
        if (txnResult.IsFailure)
            return BadRequest(new ErrorResponse(txnResult.Error!, 400));

        var txn = txnResult.Value!;

        // Mark the link as redeemed (links to the new transaction)
        var redeemResult = await _paymentLinkService.RedeemLinkAsync(token, buyerId, txn.Id);
        if (redeemResult.IsFailure)
            return BadRequest(new ErrorResponse(redeemResult.Error!, 400));

        _logger.LogInformation(
            "Payment link {Token} redeemed: Transaction={TxnId}, Buyer={BuyerId}, Seller={SellerId}, Amount={Amount}",
            token, txn.Id, buyerId, linkData.SellerUserId, linkData.EscrowAmount);

        // Detect browser form submission — redirect to landing page with success feedback
        var isFormPost = Request.HasFormContentType;
        if (isFormPost)
        {
            return Redirect($"/pay/{token}?success=true&txn={txn.Id:N}");
        }

        return Ok(new
        {
            transactionId = txn.Id,
            reference = txn.Reference,
            amount = linkData.EscrowAmount,
            buyerFee = linkData.BuyerFee,
            total = linkData.TotalPrice,
            currency = linkData.Currency,
            sellerId = linkData.SellerUserId,
            description = linkData.Description,
            status = "awaiting_payment",
            message = "Escrow created. Please proceed to payment."
        });
    }

    /// <summary>Lists the authenticated seller's payment links with optional status filter.</summary>
    [HttpGet]
    [Authorize(Roles = "Seller,SuperAdmin,SupportAgent,Admin")]
    [ProducesResponseType(typeof(IReadOnlyList<PaymentLinkListItemResult>), 200)]
    public async Task<IActionResult> GetSellerLinks([FromQuery] PaymentLinkStatus? status = null)
    {
        var userId = GetUserId();
        var result = await _paymentLinkService.GetSellerLinksAsync(userId, status);
        return Ok(result.Value!);
    }

    /// <summary>Returns analytics for the authenticated seller's payment links.</summary>
    [HttpGet("analytics")]
    [Authorize(Roles = "Seller,SuperAdmin,SupportAgent,Admin")]
    [ProducesResponseType(typeof(PaymentLinkAnalyticsResult), 200)]
    public async Task<IActionResult> GetAnalytics()
    {
        var userId = GetUserId();
        var result = await _paymentLinkService.GetAnalyticsAsync(userId);
        return Ok(result.Value!);
    }

    /// <summary>Cancels/deactivates a payment link (seller action).</summary>
    [HttpDelete("{id:guid}")]
    [Authorize(Roles = "Seller,SuperAdmin,SupportAgent,Admin")]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> CancelLink(Guid id)
    {
        var userId = GetUserId();
        var result = await _paymentLinkService.CancelLinkAsync(id, userId);
        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        return Ok(new { message = "Payment link cancelled" });
    }

    /// <summary>
    /// Serves the hosted escrow landing page at /pay/{token}.
    /// Shows item details, fee breakdown, and payment status.
    /// Supports query params ?success=true&amp;txn={id} after a successful redemption redirect.
    /// This is the buyer's entry point when they receive a payment link.
    /// </summary>
    [HttpGet("~/pay/{token}")]
    [AllowAnonymous]
    [EnableRateLimiting("PayLink")]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 404)]
    public async Task<IActionResult> LandingPage(string token, [FromQuery] bool? success = null, [FromQuery] Guid? txn = null)
    {
        var result = await _paymentLinkService.GetLinkAsync(token);
        if (result.IsFailure)
        {
            return View("PaymentLinkError", new ErrorResponse(result.Error!, 404));
        }

        var model = new PaymentLinkLandingViewModel(result.Value!)
        {
            RedeemedSuccessfully = success ?? false,
            TransactionId = txn
        };

        return View("PaymentLinkLanding", model);
    }

    /// <summary>
    /// Serves the seller dashboard at /seller/payment-links.
    /// Shows all payment links with management actions and analytics.
    /// </summary>
    [HttpGet("~/seller/payment-links")]
    [Authorize(Roles = "Seller,SuperAdmin,SupportAgent,Admin")]
    [ProducesResponseType(200)]
    public async Task<IActionResult> Dashboard()
    {
        var userId = GetUserId();

        var linksResult = await _paymentLinkService.GetSellerLinksAsync(userId);
        var analyticsResult = await _paymentLinkService.GetAnalyticsAsync(userId);

        var model = new PaymentLinkDashboardViewModel
        {
            Links = (linksResult.Value ?? new List<PaymentLinkListItemResult>()).ToList(),
            Analytics = analyticsResult.Value!,
            UserId = userId
        };

        return View("Dashboard", model);
    }

    /// <summary>Extends the expiry of a payment link (seller action, default +7 days).</summary>
    [HttpPatch("{id:guid}/extend")]
    [Authorize(Roles = "Seller,SuperAdmin,SupportAgent,Admin")]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> ExtendLinkExpiry(Guid id, [FromBody] ExtendPaymentLinkRequest request)
    {
        var userId = GetUserId();
        var extension = request.ExtensionDays.HasValue
            ? TimeSpan.FromDays(request.ExtensionDays.Value)
            : TimeSpan.FromDays(7);

        var result = await _paymentLinkService.ExtendLinkExpiryAsync(id, userId, extension);
        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        return Ok(new { message = $"Payment link expiry extended by {extension.TotalDays} days" });
    }

    // ── Dashboard Form Actions ────────────────────────────────────────────────

    /// <summary>
    /// Dashboard form-based cancel. Accepts POST from the seller dashboard form
    /// and redirects back to /seller/payment-links with a status message.
    /// </summary>
    [HttpPost("{id:guid}/dashboard-cancel")]
    [Authorize(Roles = "Seller,SuperAdmin,SupportAgent,Admin")]
    [ProducesResponseType(302)]
    public async Task<IActionResult> DashboardCancelLink(Guid id)
    {
        var userId = GetUserId();
        var result = await _paymentLinkService.CancelLinkAsync(id, userId);
        if (result.IsFailure)
            return Redirect("/seller/payment-links?error=" + Uri.EscapeDataString(result.Error!));

        return Redirect("/seller/payment-links?success=Link+cancelled");
    }

    /// <summary>
    /// Dashboard form-based extend. Accepts POST from the seller dashboard form
    /// and redirects back to /seller/payment-links with a status message.
    /// </summary>
    [HttpPost("{id:guid}/dashboard-extend")]
    [Authorize(Roles = "Seller,SuperAdmin,SupportAgent,Admin")]
    [ProducesResponseType(302)]
    public async Task<IActionResult> DashboardExtendLink(Guid id, [FromForm] int extensionDays = 7)
    {
        var userId = GetUserId();
        var extension = TimeSpan.FromDays(Math.Clamp(extensionDays, 1, 365));
        var result = await _paymentLinkService.ExtendLinkExpiryAsync(id, userId, extension);
        if (result.IsFailure)
            return Redirect("/seller/payment-links?error=" + Uri.EscapeDataString(result.Error!));

        return Redirect("/seller/payment-links?success=Expiry+extended+by+" + extensionDays + "+days");
    }
}

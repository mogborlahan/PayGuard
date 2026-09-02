using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PayGuard.Escrow.Application;
using PayGuard.Escrow.Domain;
using PayGuard.Escrow.Infrastructure;
using PayGuard.Identity.Domain;
using PayGuard.Payments.Application;
using PayGuard.Payments.Domain;
using PayGuard.Payments.Infrastructure;
using PayGuard.Shared.Extensions;
using PayGuard.Shared.DTOs;
using PayGuard.Shared.Infrastructure;
using PayGuard.Web.DTOs;
using PayGuard.Web.Middleware;
using PayGuard.Web.Models;
using System.Security.Cryptography;
using System.Text;

namespace PayGuard.Web.Controllers;

/// <summary>
/// Manages the full payment link lifecycle: creation (seller), redemption (buyer),
/// listing, analytics, and the hosted landing page at /pay/{token}.
/// Also handles buyer ID resolution and auth-gated link access (§4 of buyer lock spec).
/// </summary>
[ApiController]
[Route("api/v1/payment-links")]
public class PaymentLinksController : BaseController
{
    private readonly PaymentLinkService _paymentLinkService;
    private readonly EscrowService _escrowService;
    private readonly EscrowRepository _escrowRepository;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly ILogger<PaymentLinksController> _logger;

    public PaymentLinksController(
        PaymentLinkService paymentLinkService,
        EscrowService escrowService,
        EscrowRepository escrowRepository,
        UserManager<ApplicationUser> userManager,
        ILogger<PaymentLinksController> logger)
    {
        _paymentLinkService = paymentLinkService;
        _escrowService = escrowService;
        _escrowRepository = escrowRepository;
        _userManager = userManager;
        _logger = logger;
    }

    /// <summary>
    /// Returns a fee preview — seller-side payout calculation without creating a link.
    /// </summary>
    [HttpGet("fee-preview")]
    [Authorize]
    [ProducesResponseType(typeof(FeePreviewResult), 200)]
    public async Task<IActionResult> GetFeePreview(
        [FromQuery] decimal unitPrice,
        [FromQuery] int quantity = 1,
        [FromQuery] string currency = "NGN",
        [FromQuery] decimal deliveryFee = 0)
    {
        if (unitPrice <= 0)
            return BadRequest(new ErrorResponse("Unit price must be greater than zero", 400));
        if (quantity <= 0)
            return BadRequest(new ErrorResponse("Quantity must be greater than zero", 400));

        // Use the live config-registry fee rates (1% fallback) so the preview
        // matches what will be snapshotted when the link is actually created.
        var preview = await _paymentLinkService.GetFeePreviewAsync(
            unitPrice, quantity, currency.ToUpperInvariant(), deliveryFee);
        return Ok(preview);
    }

    // ── Escrow ID Resolve (unified buyer/seller lookup) ─────────────────

    /// <summary>
    /// Resolves a user's Escrow ID to verified name + banded trust score.
    /// Works for both buyer and seller roles — the Escrow ID is a unified identifier.
    /// Rate-limited per seller and per IP (§5).
    /// Used during payment link creation to confirm the buyer's identity.
    /// </summary>
    [HttpGet("~/api/v1/escrow/resolve/{escrowId}")]
    [Authorize]
    [EnableRateLimiting("BuyerIdLookup")]
    [ProducesResponseType(typeof(BuyerResolveResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 404)]
    [ProducesResponseType(typeof(ErrorResponse), 429)]
    public async Task<IActionResult> ResolveByEscrowId(string escrowId)
    {
        // Validate checksum first (fast failure)
        var cleanId = escrowId.Replace("-", "").Trim();
        if (!EscrowIdGenerator.Validate(cleanId))
            return NotFound(new ErrorResponse("User not found with that Escrow ID", 404));

        // Find user by Escrow ID (checks both seller EscrowId and buyer BuyerEscrowId)
        var user = await _userManager.Users
            .Where(u => u.EscrowId == cleanId || u.BuyerEscrowId == cleanId)
            .FirstOrDefaultAsync();

        if (user is null)
            return NotFound(new ErrorResponse("User not found with that Escrow ID", 404));

        // Check account is active and verified
        if (user.KYCStatus != Shared.Enums.KYCStatus.Verified)
            return BadRequest(new ErrorResponse("Account has not completed identity verification", 400));

        if (user.LockoutEnd.HasValue && user.LockoutEnd > DateTimeOffset.UtcNow)
            return BadRequest(new ErrorResponse("Account is currently suspended", 400));

        // Return verified name from NIN-verified record + banded trust score
        var band = user.TrustScore switch
        {
            >= 75 => "Excellent",
            >= 40 => "Average",
            _ => "Low"
        };

        return Ok(new BuyerResolveResult(
            user.Id,
            user.FirstName,
            user.LastName,
            band,
            user.TrustScore));
    }

    /// <summary>Creates a new payment link (seller action). Requires seller active role.</summary>
    [HttpPost]
    [Authorize]
    [RequireRole("Seller")] // Payment links are the seller's escrow-creation path — buyers redeem links, they do not create them.
    [ProducesResponseType(typeof(PaymentLinkResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> CreateLink([FromBody] CreatePaymentLinkRequest request)
    {
        var userId = GetUserId();

        // Verify seller has completed KYC and has an EscrowID — unverified sellers cannot create payment links.
        // Uses the derived component check (BVN verified + payout bank account) so a self-healed Verified
        // seller is never wrongly blocked by a lagging stored status, matching RedeemLink/GetLink.
        var seller = await _userManager.FindByIdAsync(userId.ToString());
        if (seller is null)
            return BadRequest(new ErrorResponse("Seller account not found", 400));

        if (!seller.HasCompleteKycComponents)
            return BadRequest(new ErrorResponse(
                "You must complete KYC verification before generating payment links. Visit your dashboard to start verification.", 400));

        if (string.IsNullOrEmpty(seller.EscrowId))
            return BadRequest(new ErrorResponse(
                "Your account is not fully activated. Please contact support to receive your Escrow ID before generating payment links.", 400));

        // Resolve buyer by Escrow ID
        if (string.IsNullOrWhiteSpace(request.BuyerPublicId))
            return BadRequest(new ErrorResponse("Buyer Escrow ID is required. Every payment link must lock to a specific buyer.", 400));

        var cleanBuyerId = request.BuyerPublicId.Replace("-", "").Trim();
        if (!EscrowIdGenerator.Validate(cleanBuyerId))
            return BadRequest(new ErrorResponse("Invalid Escrow ID format", 400));

        var buyer = await _userManager.Users
            .Where(u => u.EscrowId == cleanBuyerId || u.BuyerEscrowId == cleanBuyerId)
            .FirstOrDefaultAsync();

        if (buyer is null)
            return BadRequest(new ErrorResponse("Buyer not found. Please double-check the Escrow ID.", 400));

        if (!buyer.HasCompleteKycComponents)
            return BadRequest(new ErrorResponse("Buyer has not completed identity verification", 400));

        var command = new CreatePaymentLinkCommand(
            userId, request.Description, request.DetailedDescription, request.Category,
            request.Quantity, request.UnitPrice, request.Currency ?? "NGN",
            request.ExpiresAt, request.InspectionWindowHours,
            request.ImageUrls,
            DeliveryFee: Math.Max(request.DeliveryFee, 0))
        {
            // Lock the buyer at creation time
            LockedBuyerId = buyer.Id
        };

        var result = await _paymentLinkService.CreateLinkAsync(command);
        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        return Ok(result.Value!);
    }

    /// <summary>
    /// Retrieves a payment link by token and records a view.
    /// Enriches the result with seller profile info (name, username, phone, trust score).
    /// Rate-limited: 20/min.
    /// </summary>
    [HttpGet("{token}")]
    [EnableRateLimiting("PayLink")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(PaymentLinkResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 404)]
    public async Task<IActionResult> GetLink(string token)
    {
        // KYC gate for the verify step (buyer inspects a link via GET /payment-links/{token}
        // before accepting). Anonymous browsers may still preview the hosted landing page
        // (pay/{token}), but an AUTHENTICATED user who has not completed KYC must not verify
        // payment links. Uses the derived component check (BVN + payout bank) so a self-healed
        // Verified user is never wrongly blocked.
        if (User.Identity?.IsAuthenticated == true)
        {
            var currentUserId = GetUserId();
            var currentUser = await _userManager.FindByIdAsync(currentUserId.ToString());
            if (currentUser is null)
                return Unauthorized(new ErrorResponse("Authenticated account not found", 401));

            if (!currentUser.HasCompleteKycComponents)
                return StatusCode(403, new ErrorResponse(
                    "Complete your KYC verification before you can accept payment links.", 403));
        }

        var result = await _paymentLinkService.GetLinkAsync(token);
        if (result.IsFailure)
            return NotFound(new ErrorResponse(result.Error!, 404));

        var enriched = await EnrichWithSellerProfile(result.Value!);
        return Ok(enriched);
    }

    /// <summary>
    /// Redeems a payment link — creates an escrow transaction for the linked item.
    /// The buyer must be authenticated. Rate-limited: 20/min.
    /// Validates that the authenticated user matches the locked buyer (§4).
    /// </summary>
    [HttpPost("{token}/redeem")]
    [Authorize]
    [EnableRateLimiting("PayLink")]
    [ProducesResponseType(typeof(object), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    [ProducesResponseType(typeof(ErrorResponse), 403)]
    public async Task<IActionResult> RedeemLink(string token)
    {
        var buyerId = GetUserId();

        // Verify the buyer has completed KYC and has an EscrowID.
        // Uses the derived component check (BVN verified + payout bank account) so a
        // self-healed Verified user is never wrongly blocked by a lagging stored status.
        var buyer = await _userManager.FindByIdAsync(buyerId.ToString());
        if (buyer is null)
            return BadRequest(new ErrorResponse("Buyer account not found", 400));

        if (!buyer.HasCompleteKycComponents)
            return BadRequest(new ErrorResponse(
                "You must complete KYC verification before you can redeem payment links.", 400));

        if (string.IsNullOrEmpty(buyer.EscrowId))
            return BadRequest(new ErrorResponse(
                "Your account is not fully activated. Please contact support to receive your Escrow ID.", 400));

        var link = await _paymentLinkService.GetLinkAsync(token);
        if (link.IsFailure)
            return BadRequest(new ErrorResponse(link.Error!, 400));

        var linkData = link.Value!;

        // Buyer lock check (§4): verify the authenticated user is the locked buyer
        var lockedBuyerId = await _paymentLinkService.GetLockedBuyerIdAsync(token);
        if (lockedBuyerId.HasValue && lockedBuyerId.Value != buyerId)
        {
            _logger.LogWarning(
                "Payment link {Token} redemption attempt by non-locked buyer {BuyerId}. Locked to {LockedBuyerId}",
                token, buyerId, lockedBuyerId.Value);
            return StatusCode(403, new ErrorResponse("This link is not provisioned for you", 403));
        }

        // If the seller is redeeming their own link, reject it
        if (buyerId == linkData.SellerUserId)
            return BadRequest(new ErrorResponse("You cannot redeem your own payment link", 400));

        // If the linked transaction was cancelled (e.g. auto-cancelled while unfunded),
        // the link is dead — disable it and refuse redemption.
        if (await IsLinkedTransactionCancelled(linkData, token))
            return BadRequest(new ErrorResponse(
                "This payment link is no longer available — the associated escrow transaction was cancelled", 400));

        // Create an escrow transaction for the FULL amount the buyer pays (escrow + buyer fee + delivery fee).
        // The delivery fee is collected into escrow at funding so it can be settled to the seller at release,
        // making the actual payout match the SellerPayout quoted at link creation.
        var createCmd = new CreateTransactionCommand(
            BuyerId: buyerId,
            SellerId: linkData.SellerUserId,
            Amount: linkData.TotalPrice,
            Currency: linkData.Currency,
            Description: $"[{linkData.Category}] {linkData.Description} — {linkData.DetailedDescription}",
            TimelineDays: linkData.InspectionWindowHours > 0
                ? Math.Max(1, linkData.InspectionWindowHours / 24)
                : 7,
            DeliveryFee: linkData.DeliveryFee,
            SellerFeeBps: linkData.SellerFeeBps,
            EscrowAmount: linkData.EscrowAmount);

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
            token, txn.Id, buyerId, linkData.SellerUserId, linkData.TotalPrice);

        var isFormPost = Request.HasFormContentType;
        if (isFormPost)
        {
            return Redirect($"/pay/{token}?success=true&txn={txn.Id:N}");
        }

        return Ok(new
        {
            transactionId = txn.Id,
            reference = txn.Reference,
            amount = linkData.TotalPrice,
            escrowAmount = linkData.EscrowAmount,
            buyerFee = linkData.BuyerFee,
            deliveryFee = linkData.DeliveryFee,
            total = linkData.TotalPrice,
            currency = linkData.Currency,
            sellerId = linkData.SellerUserId,
            description = linkData.Description,
            status = "awaiting_payment",
            message = "Escrow created. Please proceed to payment."
        });
    }

    /// <summary>
    /// Buyer declines an active payment link, marking it Cancelled so the seller
    /// sees the declined status on their payment-links screen. Rate-limited: 20/min.
    /// Only the locked buyer may decline (§4 buyer lock).
    /// </summary>
    [HttpPost("{token}/decline")]
    [Authorize]
    [EnableRateLimiting("PayLink")]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    [ProducesResponseType(typeof(ErrorResponse), 403)]
    public async Task<IActionResult> DeclineLink(string token)
    {
        var buyerId = GetUserId();
        var result = await _paymentLinkService.DeclineLinkAsync(token, buyerId);
        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        _logger.LogInformation("Payment link {Token} declined by buyer {BuyerId}", token, buyerId);
        return Ok(new { message = "Payment link declined" });
    }

    /// <summary>Lists the authenticated user's payment links with optional status filter.</summary>
    [HttpGet]
    [Authorize]
    [ProducesResponseType(typeof(IReadOnlyList<PaymentLinkListItemResult>), 200)]
    public async Task<IActionResult> GetSellerLinks([FromQuery] PaymentLinkStatus? status = null)
    {
        var userId = GetUserId();
        var result = await _paymentLinkService.GetSellerLinksAsync(userId, status);
        return Ok(result.Value!);
    }

    /// <summary>Returns analytics for the authenticated user's payment links.</summary>
    [HttpGet("analytics")]
    [Authorize]
    [ProducesResponseType(typeof(PaymentLinkAnalyticsResult), 200)]
    public async Task<IActionResult> GetAnalytics()
    {
        var userId = GetUserId();
        var result = await _paymentLinkService.GetAnalyticsAsync(userId);
        return Ok(result.Value!);
    }

    /// <summary>Cancels/deactivates a payment link (owner action).</summary>
    [HttpDelete("{id:guid}")]
    [Authorize]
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

    // ── Auth-Gated Landing Page (§4) ───────────────────────────────────

    /// <summary>
    /// Serves the hosted escrow landing page at /pay/{token}.
    /// Per §4 of the buyer lock hardening spec:
    ///   - Unauthenticated visitors see only a generic preview (no amount/product/seller info)
    ///   - Authenticated visitors who match the locked buyer see full details
    ///   - Authenticated visitors who DON'T match get a clear rejection
    ///   - Already-funded/cancelled/expired links show appropriate status
    ///   - Response includes Referrer-Policy: no-referrer
    /// </summary>
    [HttpGet("~/pay/{token}")]
    [AllowAnonymous]
    [EnableRateLimiting("PayLink")]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 404)]
    public async Task<IActionResult> LandingPage(string token, [FromQuery] bool? success = null, [FromQuery] Guid? txn = null)
    {
        // Record access attempt for audit/fraud detection (§4, §7)
        var ipAddress = HttpContext.Connection.RemoteIpAddress?.ToString();
        var userAgent = Request.Headers.UserAgent.ToString();

        var link = await _paymentLinkService.GetLinkAsync(token);
        if (link.IsFailure)
        {
            await RecordAccessAttempt(token, null, null, LinkAccessResult.Expired, ipAddress, userAgent);
            return View("PaymentLinkError", new ErrorResponse(link.Error!, 404));
        }

        var linkData = link.Value!;
        var userId = User.Identity?.IsAuthenticated == true ? GetUserId() : (Guid?)null;

        // Check link/transaction status first
        if (linkData.Status == "Expired" || linkData.Status == "Cancelled")
        {
            await RecordAccessAttempt(token, linkData.TransactionId, userId, LinkAccessResult.Expired, ipAddress, userAgent);
            return View("PaymentLinkError", new ErrorResponse(
                linkData.Status == "Expired"
                    ? "This payment link has expired"
                    : "This payment link has been cancelled", 410));
        }

        // A redeemed link whose escrow transaction was cancelled must be disabled too.
        // Covers auto-cancel (unfunded past its timeline) and admin-override cancels,
        // which do not run through the buyer-facing cancel endpoint.
        if (await IsLinkedTransactionCancelled(linkData, token))
        {
            await RecordAccessAttempt(token, linkData.TransactionId, userId, LinkAccessResult.Cancelled, ipAddress, userAgent);
            return View("PaymentLinkError", new ErrorResponse(
                "This payment link is no longer available — the associated escrow transaction was cancelled", 410));
        }

        if (linkData.Status == "Used" && linkData.PaidAt.HasValue)
        {
            // Used + Paid = already funded
            await RecordAccessAttempt(token, linkData.TransactionId, userId, LinkAccessResult.AlreadyFunded, ipAddress, userAgent);
            var model = new PaymentLinkLandingViewModel(linkData)
            {
                AlreadyPaid = true,
                RedeemedSuccessfully = success ?? false,
                TransactionId = txn
            };
            return View("PaymentLinkLanding", model);
        }

        if (!User.Identity?.IsAuthenticated == true)
        {
            // §4.1 step 3: Unauthenticated → generic preview only
            await RecordAccessAttempt(token, linkData.TransactionId, null, LinkAccessResult.Unauthenticated, ipAddress, userAgent);
            var model = new PaymentLinkLandingViewModel(linkData)
            {
                RequiresAuth = true,
                RedeemedSuccessfully = success ?? false,
                TransactionId = txn
            };
            return View("PaymentLinkLanding", model);
        }

        // Authenticated — check buyer match (§4.1 step 4)
        var lockedBuyerId = await _paymentLinkService.GetLockedBuyerIdAsync(token);
        if (lockedBuyerId.HasValue && lockedBuyerId.Value != userId!.Value)
        {
            await RecordAccessAttempt(token, linkData.TransactionId, userId, LinkAccessResult.Mismatch, ipAddress, userAgent);
            _logger.LogWarning(
                "Payment link {Token} accessed by non-locked account {UserId}. Locked to {LockedBuyerId}",
                token, userId, lockedBuyerId.Value);

            // §4.1 step 4: Explicit rejection — show "not provisioned for you"
            return View("PaymentLinkError", new ErrorResponse("This link is not provisioned for you", 403));
        }

        // Match! — show full details
        await RecordAccessAttempt(token, linkData.TransactionId, userId, LinkAccessResult.Match, ipAddress, userAgent);

        // Even on match, re-check buyer's account status (§4.1 step 5)
        if (userId.HasValue)
        {
            var buyer = await _userManager.FindByIdAsync(userId.Value.ToString());
            if (buyer is null || !buyer.HasCompleteKycComponents)
            {
                return View("PaymentLinkError", new ErrorResponse(
                    "Your account needs to complete identity verification before accessing this link", 403));
            }
        }

        var viewModel = new PaymentLinkLandingViewModel(linkData)
        {
            RedeemedSuccessfully = success ?? false,
            TransactionId = txn
        };
        return View("PaymentLinkLanding", viewModel);
    }

    /// <summary>
    /// Serves the payment links dashboard.
    /// </summary>
    [HttpGet("~/seller/payment-links")]
    [Authorize]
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

    /// <summary>Extends the expiry of a payment link (owner action, default +7 days).</summary>
    [HttpPatch("{id:guid}/extend")]
    [Authorize]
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

    // ── Dashboard Form Actions ─────────────────────────────────────────

    [HttpPost("{id:guid}/dashboard-cancel")]
    [Authorize]
    [ProducesResponseType(302)]
    public async Task<IActionResult> DashboardCancelLink(Guid id)
    {
        var userId = GetUserId();
        var result = await _paymentLinkService.CancelLinkAsync(id, userId);
        if (result.IsFailure)
            return Redirect("/seller/payment-links?error=" + Uri.EscapeDataString(result.Error!));

        return Redirect("/seller/payment-links?success=Link+cancelled");
    }

    [HttpPost("{id:guid}/dashboard-extend")]
    [Authorize]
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

    // ── Private Helpers ────────────────────────────────────────────────

    private async Task<PaymentLinkResult> EnrichWithSellerProfile(PaymentLinkResult link)
    {
        var seller = await _userManager.FindByIdAsync(link.SellerUserId.ToString());
        if (seller is null)
            return link;

        return link with
        {
            SellerName = $"{seller.FirstName} {seller.LastName}",
            SellerUsername = seller.Username,
            SellerPhone = seller.PhoneNumber,
            SellerTrustScore = seller.TrustScore
        };
    }

    /// <summary>
    /// Returns true when the link's linked escrow transaction has been cancelled,
    /// marking the link Cancelled so no redeem/pay path can proceed and the seller's
    /// list reflects the disabled state. Covers auto-cancel and admin-override cancels.
    /// Best-effort: a failure to read the transaction never blocks the link.
    /// </summary>
    private async Task<bool> IsLinkedTransactionCancelled(PaymentLinkResult linkData, string token)
    {
        if (linkData.TransactionId is not { } txnId)
            return false;

        try
        {
            var txn = await _escrowRepository.GetByIdAsync(txnId);
            if (txn is { Status: Shared.Enums.TransactionStatus.Cancelled })
            {
                await _paymentLinkService.CancelLinkByTransactionAsync(txnId);
                return true;
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to check linked transaction status for payment link {Token}", token);
        }

        return false;
    }

    /// <summary>
    /// Records a payment link access attempt for audit and fraud detection (§4, §7).
    /// </summary>
    private async Task RecordAccessAttempt(
        string token,
        Guid? transactionId,
        Guid? attemptedAccountId,
        LinkAccessResult result,
        string? ipAddress,
        string? userAgent)
    {
        try
        {
            var tokenHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
            var attempt = new LinkAccessAttempt(
                tokenHash, transactionId, attemptedAccountId, result, ipAddress, userAgent);

            await _escrowRepository.AddLinkAccessAttemptAsync(attempt);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to record link access attempt for token");
        }
    }
}

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PayGuard.Escrow.Application;
using PayGuard.Escrow.Domain;
using PayGuard.Escrow.Infrastructure;
using PayGuard.Identity.Application;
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
using PayGuard.Admin.Domain;
using PayGuard.Admin.Infrastructure;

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
    private readonly PayGuard.Admin.Infrastructure.AdminRepository _adminAudit;
    private readonly DelegationService _delegationService;
    private readonly ILogger<PaymentLinksController> _logger;

    public PaymentLinksController(
        PaymentLinkService paymentLinkService,
        EscrowService escrowService,
        EscrowRepository escrowRepository,
        UserManager<ApplicationUser> userManager,
        PayGuard.Admin.Infrastructure.AdminRepository adminAudit,
        DelegationService delegationService,
        ILogger<PaymentLinksController> logger)
    {
        _paymentLinkService = paymentLinkService;
        _escrowService = escrowService;
        _escrowRepository = escrowRepository;
        _userManager = userManager;
        _adminAudit = adminAudit;
        _delegationService = delegationService;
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
    /// Resolves a user's escrow identity to verified name + banded trust score.
    /// Works for both buyer and seller roles — one escrow identity per user
    /// (spec §2.1); the buyer/seller role never creates a second identity.
    /// Rate-limited per seller and per IP. Used during DIRECTED link creation to
    /// confirm the intended buyer's identity.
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

        // Find user by their single escrow identity (never an authorization token —
        // spec §3.2/§26: knowledge of the identity grants nothing by itself).
        var user = await _userManager.Users
            .Where(u => u.EscrowIdentityId == cleanId)
            .FirstOrDefaultAsync();

        if (user is null)
            return NotFound(new ErrorResponse("User not found with that Escrow ID", 404));

        // Check account is active and verified (derived component check so a
        // self-healed Verified user is never wrongly blocked)
        if (!user.HasCompleteKycComponents)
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
            user.Username ?? user.Id.ToString()[..8],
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

        if (string.IsNullOrEmpty(seller.EscrowIdentityId))
            return BadRequest(new ErrorResponse(
                "Your account is not fully activated. Please contact support to receive your Escrow ID before generating payment links.", 400));

        // Explicit link-type classification (spec §5.3) — never implicit.
        var linkType = ParseLinkType(request.LinkType);
        if (linkType is null)
            return BadRequest(new ErrorResponse(
                "Link type must be \"Directed\" (locked to a specific buyer) or \"Open\" (first verified buyer to accept claims it).", 400));

        Guid? intendedBuyerId = null;
        if (linkType == PayGuard.Payments.Domain.EscrowLinkType.Directed)
        {
            // A DIRECTED link is bound to a specific intended buyer, resolved from
            // their public escrow identity (server-side; the client never submits a
            // user ID and never grants itself a role).
            if (string.IsNullOrWhiteSpace(request.BuyerPublicId))
                return BadRequest(new ErrorResponse(
                    "Buyer Escrow ID is required for a directed escrow link — every directed link must lock to a specific buyer.", 400));

            var cleanBuyerId = request.BuyerPublicId.Replace("-", "").Trim();
            if (!EscrowIdGenerator.Validate(cleanBuyerId))
                return BadRequest(new ErrorResponse("Invalid Escrow ID format", 400));

            var buyer = await _userManager.Users
                .Where(u => u.EscrowIdentityId == cleanBuyerId)
                .FirstOrDefaultAsync();

            if (buyer is null)
                return BadRequest(new ErrorResponse("Buyer not found. Please double-check the Escrow ID.", 400));

            if (!buyer.HasCompleteKycComponents)
                return BadRequest(new ErrorResponse("Buyer has not completed identity verification", 400));

            intendedBuyerId = buyer.Id;
        }

        // ── Reputation sponsorship (spec §17/§18, roadmap D-2/D-3/D-4) ────────
        // When the client submits a sponsor's PUBLIC Escrow ID, the server resolves
        // the sponsor and runs the full §18 validation chain (CreateEscrowLink scope)
        // BEFORE any sponsorship attaches (§25 pattern). ANY failed check blocks
        // creation (§33). The validated delegation is stamped on the link so a later
        // delegation revocation invalidates un-redeemed sponsored links (D-4).
        DelegationService.ValidatedDelegation? sponsorValidation = null;
        if (!string.IsNullOrWhiteSpace(request.SponsorPublicId))
        {
            var validation = await _delegationService.ValidateForOperationAsync(
                new DelegationService.ValidateForOperationCommand(
                    DelegateUserId: userId,
                    SponsorPublicId: request.SponsorPublicId,
                    RequiredScope: DelegationScope.CreateEscrowLink));
            if (validation.IsFailure)
                return BadRequest(new ErrorResponse(validation.Error!, 400));
            sponsorValidation = validation.Value!;

            _logger.LogInformation(
                "Escrow link creation sponsored: delegate={DelegateId}, sponsor={SponsorId}, " +
                "delegation={DelegationId}, authorizationVersion={Version}",
                userId, sponsorValidation.SponsorUserId,
                sponsorValidation.Delegation.Id,
                sponsorValidation.Delegation.AuthorizationVersion);
        }

        var command = new CreatePaymentLinkCommand(
            userId, request.Description, request.DetailedDescription, request.Category,
            request.Quantity, request.UnitPrice, request.Currency ?? "NGN",
            request.ExpiresAt, request.InspectionWindowHours,
            request.ImageUrls,
            DeliveryFee: Math.Max(request.DeliveryFee, 0))
        {
            LinkType = linkType.Value,
            // Bind the intended buyer at creation for DIRECTED links; OPEN links
            // carry no intended buyer and are claimed by the first verified buyer.
            LockedBuyerId = intendedBuyerId,
            // Snapshot the creator's authorization version so credential rotation
            // can invalidate this link if it is still outstanding (spec §7.2).
            AuthorizationVersion = seller.CredentialVersion,
            // D-3/D-4: the validated delegation stamps the sponsor + delegation id
            // so the link truthfully labels sponsor ≠ participant and the revocation
            // cascade can invalidate it while outstanding.
            SponsorUserId = sponsorValidation?.SponsorUserId,
            DelegationId = sponsorValidation?.Delegation.Id
        };

        var result = await _paymentLinkService.CreateLinkAsync(command);
        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        // ── §19 authorization-chain audit (roadmap D-3) ────────────────
        // Explicit domain audit event (roadmap R-6, spec §28): escrow-link creation
        // including link type (directed/open), the authorization version minted into
        // the link, and — when sponsored — the delegation that authorized it.
        var auditDetails = $"linkType={command.LinkType}; creator={userId}; authorizationVersion={command.AuthorizationVersion}; " +
            $"lockedBuyer={(command.LockedBuyerId?.ToString() ?? "none")}; expiresAt={result.Value!.ExpiresAt:O}";
        if (sponsorValidation is not null)
        {
            auditDetails += $"; sponsor={sponsorValidation.SponsorUserId}; delegation={sponsorValidation.Delegation.Id}";

            // §16 "whenever it is exercised": the reputation owner is notified so an
            // abused sponsorship is detected quickly. Best-effort, detection aid only.
            await _delegationService.NotifyExercisedAsync(
                sponsorValidation, Guid.Empty, $"link:{result.Value!.Id}");
        }

        await WriteLinkAuditAsync(
            "PaymentLinkCreated",
            result.Value!.Id,
            auditDetails);

        // §27.11/T-1: user-facing anti-phishing guidance on directed-link creation.
        // A directed link is bound to the intended buyer, so it must be sent ONLY to
        // them — a forwarded directed link is worthless to a non-intended recipient
        // (identity match) but the guidance reduces the phishing surface anyway.
        var created = result.Value!;
        if (linkType == PayGuard.Payments.Domain.EscrowLinkType.Directed)
        {
            created = created with
            {
                CreationNotice =
                    "This is a directed link — send it ONLY to the intended buyer. " +
                    "If forwarded, only the intended buyer can open or redeem it."
            };
        }

        return Ok(created);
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

        if (string.IsNullOrEmpty(buyer.EscrowIdentityId))
            return BadRequest(new ErrorResponse(
                "Your account is not fully activated. Please contact support to receive your Escrow ID.", 400));

        var link = await _paymentLinkService.GetLinkAsync(token);
        if (link.IsFailure)
        {
            await RecordRedemptionRejection(
                token, null, buyerId, LinkAccessResult.FailedRedeem, "link_not_found");
            return RedemptionRejected();
        }

        var linkData = link.Value!;

        // ── Redemption failure homogeneity (spec §29, Test 21; roadmap R-4) ──
        // Every rejection below returns the SAME generic status + body via
        // RedemptionRejected(). The true reason is audited via RecordRedemptionRejection
        // (which wraps the append-only LinkAccessAttempt path) and is visible only to
        // operators. Distinguishable responses (400 not-found vs 403 mismatch vs 400
        // stale …) would be a credential-probing oracle — an attacker could classify
        // tokens without ever redeeming one.

        // Buyer lock check (§4): verify the authenticated user is the locked buyer
        var lockedBuyerId = await _paymentLinkService.GetLockedBuyerIdAsync(token);
        if (lockedBuyerId.HasValue && lockedBuyerId.Value != buyerId)
        {
            _logger.LogWarning(
                "Payment link {TokenHashPrefix} redemption attempt by non-locked buyer {BuyerId}. Locked to {LockedBuyerId}",
                ComputeTokenHash(token)[..12], buyerId, lockedBuyerId.Value);
            await RecordRedemptionRejection(
                token, linkData.TransactionId, buyerId, LinkAccessResult.Mismatch, "buyer_lock_mismatch");
            return RedemptionRejected();
        }

        // If the seller is redeeming their own link, reject it
        if (buyerId == linkData.SellerUserId)
        {
            await RecordRedemptionRejection(
                token, linkData.TransactionId, buyerId, LinkAccessResult.FailedRedeem, "own_link");
            return RedemptionRejected();
        }

        // OPEN links must not be own-link-redeemable either, and carry stricter
        // brute-force resistance (spec §5.3/§6.3) — track + throttle redemption
        // failures per link so a guessed credential can never be mass-tried.
        // R-3: the gate FAILS CLOSED — if the attempt counter cannot be read, all
        // redemption attempts on this link are rejected until the counter read
        // recovers (first successful read reopens redemption). Failing open on a
        // telemetry outage would leave OPEN links — the only surface with no
        // identity backstop — unthrottled (spec §6.3 MUST, roadmap R-3).
        var isOpenLink = linkData.LinkType == "Open";
        if (isOpenLink)
        {
            var (lockoutEngaged, counterReadable) = await IsRedeemRateLimited(token);
            if (lockoutEngaged || !counterReadable)
            {
                await RecordRedemptionRejection(
                    token, linkData.TransactionId, buyerId, LinkAccessResult.RateLimited,
                    counterReadable ? "rate_limited" : "lockout_counter_unreadable_fail_closed");
                return RedemptionRejected();
            }
        }

        // Stale-authorization gate (spec §7.2/§23): if the creator rotated their
        // credentials after minting this link, an outstanding link under the old
        // authorization version must not fund a NEW operation. Historical
        // transactions are unaffected (§7.4).
        var seller = await _userManager.FindByIdAsync(linkData.SellerUserId.ToString());
        if (seller is not null && linkData.AuthorizationVersion < seller.CredentialVersion)
        {
            await _paymentLinkService.RevokeLinkAsync(linkData.Id, linkData.SellerUserId);
            await RecordRedemptionRejection(
                token, linkData.TransactionId, buyerId, LinkAccessResult.FailedRedeem, "stale_authorization");
            return RedemptionRejected();
        }

        // If the linked transaction was cancelled (e.g. auto-cancelled while unfunded),
        // the link is dead — disable it and refuse redemption.
        if (await IsLinkedTransactionCancelled(linkData, token))
        {
            await RecordRedemptionRejection(
                token, linkData.TransactionId, buyerId, LinkAccessResult.Cancelled, "linked_transaction_cancelled");
            return RedemptionRejected();
        }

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

        // Atomic claim (spec §22): a single conditional UPDATE flips the link from
        // ACTIVE to REDEEMED with the claiming buyer + transaction. If a concurrent
        // request won the race, this attempt loses and must not leave its escrow
        // behind — cancel the just-created (unfunded) transaction so exactly one
        // redemption ever survives.
        var claimResult = await _paymentLinkService.ClaimLinkAsync(token, buyerId, txn.Id);
        if (claimResult.IsFailure)
        {
            await CancelUnclaimedTransactionAsync(txn.Id, buyerId);
            await RecordRedemptionRejection(
                token, linkData.TransactionId, buyerId, LinkAccessResult.FailedRedeem, "lost_claim");
            return RedemptionRejected();
        }

        _logger.LogInformation(
            "Payment link {TokenHashPrefix} redeemed ({LinkType}): Transaction={TxnId}, Buyer={BuyerId}, Seller={SellerId}, Amount={Amount}",
            PaymentLink.ComputeTokenHash(token)[..12], linkData.LinkType, txn.Id, buyerId, linkData.SellerUserId, linkData.TotalPrice);

        // Explicit domain audit event (roadmap R-6, spec §28): escrow-link redemption,
        // including the claimant (the redeeming buyer) for open links — the §5.3
        // "claimedByUserId" forensics live here, keyed by link id.
        await WriteLinkAuditAsync(
            "PaymentLinkRedeemed",
            linkData.Id,
            $"linkType={linkData.LinkType}; claimant={buyerId}; transaction={txn.Id}; creator={linkData.SellerUserId}; " +
            $"amount={linkData.TotalPrice} {linkData.Currency}");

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

        _logger.LogInformation("Payment link declined by buyer {BuyerId}, LinkHashPrefix={TokenHashPrefix}",
            buyerId, PaymentLink.ComputeTokenHash(token)[..12]);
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

        // §27.11/T-1: seller-visible mismatch handling — enrich each DIRECTED link
        // with the number of wrong-recipient access attempts (from the append-only
        // LinkAccessAttempt audit rows). The buyer never sees this; the seller does,
        // so a forwarded/mishandled link surfaces as a red flag instead of staying
        // invisible until someone reports it.
        var links = result.Value!;
        var tokenHashes = links
            .Where(l => l.LinkType == "Directed" && l.ShareUrl.Contains('/'))
            .Select(l => ComputeTokenHash(l.ShareUrl.Split('/').Last()))
            .Distinct()
            .ToList();

        IReadOnlyDictionary<string, int> mismatchCounts =
            new Dictionary<string, int>();
        try
        {
            mismatchCounts = await _escrowRepository.CountLinkAccessAttemptsByTokenHashesAsync(
                tokenHashes, PayGuard.Escrow.Domain.LinkAccessResult.Mismatch);
        }
        catch (Exception ex)
        {
            // Best-effort enrichment — link listing must never fail because the
            // attempt counter is unavailable.
            _logger.LogWarning(ex, "Failed to enrich seller links with mismatch counts");
        }

        var enriched = links
            .Select(l => l.LinkType == "Directed" && l.ShareUrl.Contains('/')
                ? l with { MismatchAttemptCount = mismatchCounts.GetValueOrDefault(ComputeTokenHash(l.ShareUrl.Split('/').Last())) }
                : l)
            .ToList();

        return Ok(enriched);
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

        // Authenticated — check buyer match (§4.1 step 4). Only DIRECTED links are
        // bound to an intended buyer; OPEN links are claimable by any verified buyer
        // (spec §5.3), so no identity match is required here.
        var isDirected = linkData.LinkType == "Directed";
        var lockedBuyerId = isDirected
            ? await _paymentLinkService.GetLockedBuyerIdAsync(token)
            : null;
        if (lockedBuyerId.HasValue && lockedBuyerId.Value != userId!.Value)
        {
            await RecordAccessAttempt(token, linkData.TransactionId, userId, LinkAccessResult.Mismatch, ipAddress, userAgent);
            _logger.LogWarning(
                "Payment link {Token} accessed by non-intended account {UserId}. Intended for {LockedBuyerId}",
                token, userId, lockedBuyerId.Value);

            // §4.1 step 4: Explicit rejection — show "not provisioned for you"
            return View("PaymentLinkError", new ErrorResponse("This link is not provisioned for you", 403));
        }

        // Match / open claim — show full details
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

    /// <summary>
    /// Parses the explicit link-type classification sent by the client
    /// (spec §5.3). Directed is the default; anything unrecognized is rejected.
    /// </summary>
    private static PayGuard.Payments.Domain.EscrowLinkType? ParseLinkType(string? raw) =>
        raw?.Trim().ToLowerInvariant() switch
        {
            "directed" => PayGuard.Payments.Domain.EscrowLinkType.Directed,
            "open" => PayGuard.Payments.Domain.EscrowLinkType.Open,
            _ => null
        };

    /// <summary>
    /// Per-link brute-force resistance for OPEN links (spec §6.3/§36): when failed
    /// redemption attempts on a single link exceed the threshold within the window,
    /// redemption is locked out regardless of identity — no identity check backstops
    /// a guessed credential on an OPEN link.
    /// </summary>
    /// <returns>
    /// (lockoutEngaged, counterReadable). lockoutEngaged = threshold reached.
    /// counterReadable = false means the attempt counter could not be read — the
    /// caller MUST fail closed (reject redemption) rather than allow an unthrottled
    /// attempt (roadmap R-3 decision, spec §6.3).
    /// </returns>
    private async Task<(bool lockoutEngaged, bool counterReadable)> IsRedeemRateLimited(string token)
    {
        const int MaxFailedRedeemAttemptsPerWindow = 10;
        try
        {
            var since = DateTime.UtcNow.AddMinutes(-5);
            var failures = await _escrowRepository.CountRecentLinkAttemptsAsync(
                ComputeTokenHash(token), PayGuard.Escrow.Domain.LinkAccessResult.FailedRedeem, since);
            return (failures >= MaxFailedRedeemAttemptsPerWindow, counterReadable: true);
        }
        catch (Exception ex)
        {
            // R-3 fail-closed: an unreadable counter means the brute-force gate is
            // unavailable, so the caller rejects attempts until the read recovers.
            // Logged at Error — this is a security-control outage, not noise.
            _logger.LogError(ex, "Failed to read redemption attempt counter for open link — lockout gate failing CLOSED");            return (lockoutEngaged: false, counterReadable: false);
        }
    }

    /// <summary>
    /// The single generic response for every failed redemption (roadmap R-4, spec
    /// §29/Test 21): identical status and body regardless of the underlying reason.
    /// The true reason lives in the append-only audit row, not the response.
    /// </summary>
    private static IActionResult RedemptionRejected() =>
        new BadRequestObjectResult(new ErrorResponse(
            "This payment link cannot be redeemed", 400));

    /// <summary>
    /// Writes a hash-chained audit row for a link lifecycle event (roadmap R-6, spec §28):
    /// creation (with link type + authorization version), redemption (with claimant),
    /// and revocation fallout. ActorType="User" — the actor is the authenticated
    /// account holder. Best-effort: an audit failure must never fail the user's operation.
    /// </summary>
    private async Task WriteLinkAuditAsync(string action, Guid linkId, string details)
    {
        try
        {
            await _adminAudit.AddAuditLogAsync(new AuditLog(
                adminId: GetUserId(),
                action: action,
                entityType: "PaymentLink",
                entityId: linkId.ToString(),
                details: details,
                actorType: "User"));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to write {Action} audit event for link {LinkId}", action, linkId);
        }
    }

    /// <summary>
    /// Records a failed/filtered redemption attempt for audit and brute-force
    /// resistance (best-effort — audit must never fail the request). The reason is
    /// an operator-facing classification only; it never reaches the HTTP response
    /// (roadmap R-4). The audit result feeds the OPEN-link lockout counter only
    /// via FailedRedeem — RateLimited/lockout rejections are audited but not
    /// counted, so lockout cannot extend its own window.
    /// </summary>
    private async Task RecordRedemptionRejection(
        string token, Guid? transactionId, Guid? buyerId,
        PayGuard.Escrow.Domain.LinkAccessResult result, string reason)
    {
        try
        {
            var attempt = new PayGuard.Escrow.Domain.LinkAccessAttempt(
                ComputeTokenHash(token), transactionId, buyerId, result,
                HttpContext.Connection.RemoteIpAddress?.ToString(),
                Request.Headers.UserAgent.ToString());
            await _escrowRepository.AddLinkAccessAttemptAsync(attempt);
            _logger.LogInformation(
                "Redemption rejected for link {TokenHashPrefix}: {Reason}, Buyer={BuyerId}, AuditResult={AuditResult}",
                attempt.TokenHash[..12], reason, buyerId, result);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to record failed redemption attempt");
        }
    }

    /// <summary>
    /// Cancels the escrow transaction created by a redemption attempt that LOST the
    /// atomic claim race, so exactly one redemption ever survives (spec §22). The
    /// transaction is freshly created and unfunded; cancellation is safe. If the
    /// cancel itself fails (best-effort), the unfunded transaction remains and is
    /// closed by the standard unfunded-transaction sweep.
    /// </summary>
    private async Task CancelUnclaimedTransactionAsync(Guid transactionId, Guid actorBuyerId)
    {
        var cancelResult = await _escrowService.CancelTransactionAsync(new CancelTransactionCommand(
            transactionId, actorBuyerId,
            "Concurrent redemption claim lost — escrow cancelled to keep exactly one redemption"));
        if (cancelResult.IsFailure)
        {
            _logger.LogWarning(
                "Failed to cancel unclaimed escrow {TxnId} after lost redemption claim: {Error}",
                transactionId, cancelResult.Error);
        }
    }

    /// <summary>SHA-256 hex of a raw link token, matching the append-only access-audit table.</summary>
    private static string ComputeTokenHash(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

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
            _logger.LogWarning(ex, "Failed to check linked transaction status for payment link {TokenHashPrefix}",
                ComputeTokenHash(token)[..12]);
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

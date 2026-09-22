using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using PayGuard.Identity.Application;
using PayGuard.Identity.Domain;
using PayGuard.Payments.Infrastructure;
using PayGuard.Shared.Abstractions;
using PayGuard.Shared.DTOs;
using PayGuard.Shared.Extensions;

namespace PayGuard.Web.Controllers;

/// <summary>
/// Trusted-user delegation endpoints (EscrowID_Hardening spec §9–§16, roadmap D-1).
///
/// All actions are performed by the AUTHENTICATED delegator (§11) — knowing a
/// delegation's id, the delegate's id, or any public identifier never confers
/// authority (§27.4). The delegate is targeted by their PUBLIC Escrow ID, which the
/// server resolves (§25 pattern); clients never submit internal user IDs for
/// authorization decisions.
/// </summary>
[ApiController]
[Route("api/v1/delegations")]
[Authorize]
[EnableRateLimiting("Global")]
public class DelegationsController : BaseController
{
    private readonly DelegationService _delegationService;
    private readonly PaymentLinkService _paymentLinkService;
    private readonly IStepUpService _stepUpService;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly ILogger<DelegationsController> _logger;

    public DelegationsController(
        DelegationService delegationService,
        PaymentLinkService paymentLinkService,
        IStepUpService stepUpService,
        UserManager<ApplicationUser> userManager,
        ILogger<DelegationsController> logger)
    {
        _delegationService = delegationService;
        _paymentLinkService = paymentLinkService;
        _stepUpService = stepUpService;
        _userManager = userManager;
        _logger = logger;
    }

    /// <summary>
    /// Creates a delegation (§11): the authenticated user grants a scoped,
    /// time-bounded authority to the account owning the given public Escrow ID.
    /// Governance: expiry ceiling and concurrent-active cap (§16); re-delegation
    /// is not supported at v1.
    /// </summary>
    [HttpPost]
    [ProducesResponseType(typeof(DelegationService.DelegationResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Create([FromBody] CreateDelegationRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Purpose) ||
            request.Purpose.Trim().Length < DelegationRequestLimits.MinPurposeLength ||
            request.Purpose.Trim().Length > DelegationRequestLimits.MaxPurposeLength)
            return BadRequest(new ErrorResponse(
                $"Purpose is required and must be {DelegationRequestLimits.MinPurposeLength}–{DelegationRequestLimits.MaxPurposeLength} characters", 400));

        // ── G-1 step-up (spec §16, roadmap G-1) ────────────────────────────
        // Creating a HIGH-RISK delegation (USE_REPUTATION, or unrestricted
        // CREATE_ESCROW) requires a fresh step-up credential beyond the session
        // authentication — reusing the platform's existing OTP-backed step-up
        // (IStepUpService, the same primitive RequireStepUpAttribute enforces on
        // release/dispute). This bounds the §27.10 hijacked-session scenario: a
        // stolen session cannot mint reputation-backed authority without a fresh
        // OTP/password. Lower-risk scopes issue without step-up.
        if (IsHighRiskScope(request.Scope))
        {
            var stepUpResult = await VerifyStepUpAsync(GetUserId(), ControllerContext.HttpContext);
            if (stepUpResult is not null)
                return stepUpResult;
        }

        var result = await _delegationService.CreateAsync(new DelegationService.CreateDelegationCommand(
            DelegatorUserId: GetUserId(),
            DelegatePublicId: request.DelegatePublicId,
            Purpose: request.Purpose,
            Scope: request.Scope,
            RequestedExpiry: request.ExpiresAt,
            AllowRedelegation: request.AllowRedelegation,
            ParentDelegationId: request.ParentDelegationId));

        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        return Ok(result.Value!);
    }

    /// <summary>Lists delegations the authenticated user has GRANTED (§16 management surface).</summary>
    [HttpGet("granted")]
    [ProducesResponseType(typeof(IReadOnlyList<DelegationService.DelegationResult>), 200)]
    public async Task<IActionResult> GetGranted()
    {
        var result = await _delegationService.GetGrantedAsync(GetUserId());
        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));
        return Ok(result.Value!);
    }

    /// <summary>Lists delegations the authenticated user has RECEIVED.</summary>
    [HttpGet("received")]
    [ProducesResponseType(typeof(IReadOnlyList<DelegationService.DelegationResult>), 200)]
    public async Task<IActionResult> GetReceived()
    {
        var result = await _delegationService.GetReceivedAsync(GetUserId());
        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));
        return Ok(result.Value!);
    }

    /// <summary>
    /// Revokes a delegation (§14). Delegator-only — the delegate cannot revoke the
    /// authority granted to them, and a leaked delegation id confers no authority (§27.4).
    /// Future operations using the delegation fail immediately; completed transactions
    /// stay governed by their own state machine (§14, Test 16). Outstanding (un-redeemed)
    /// sponsored links created under the delegation are invalidated (roadmap D-4
    /// disposition); redeemed/paid links keep their own lifecycle.
    /// </summary>
    [HttpDelete("{id:guid}")]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> Revoke(Guid id)
    {
        var result = await _delegationService.RevokeAsync(id, GetUserId());
        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        // D-4: revoking the delegation invalidates un-redeemed sponsored links created
        // under it. Best-effort: link bookkeeping must never fail the revocation.
        try
        {
            var revokedLinks = await _paymentLinkService.RevokeActiveLinksByDelegationAsync(id);
            if (revokedLinks > 0)
            {
                _logger.LogInformation(
                    "Delegation {DelegationId} revocation invalidated {Count} outstanding sponsored links",
                    id, revokedLinks);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex,
                "Failed to invalidate sponsored links for revoked delegation {DelegationId}", id);
        }

        return Ok(new { message = "Delegation revoked" });
    }

    /// <summary>
    /// §16/G-1: a delegation scope is HIGH-RISK when it lends the delegator's
    /// reputation (USE_REPUTATION) or grants unrestricted escrow creation — the
    /// two scopes an attacker would mint under a hijacked session (§27.10).
    /// Scoped grants (SpecificTransaction/SpecificCounterparty) and plain
    /// CreateEscrowLink are lower-risk and issue without step-up.
    /// </summary>
    private static bool IsHighRiskScope(DelegationScope scope)
    {
        if (scope.HasFlag(DelegationScope.UseReputation))
            return true;

        // Unrestricted CreateEscrow (no transaction/counterparty pin) is high-risk.
        if (scope == DelegationScope.CreateEscrow)
            return true;

        return false;
    }

    /// <summary>
    /// Verifies the step-up credential for a high-risk delegation issuance, mirroring
    /// RequireStepUpAttribute's two accepted proofs: a fresh OTP-derived step-up token
    /// in <c>X-Step-Up-Token</c>, or the account password in <c>X-Step-Up-Password</c>.
    /// Returns null on success (continue the action), or an error result to return.
    /// </summary>
    private async Task<IActionResult?> VerifyStepUpAsync(Guid userId, HttpContext httpContext)
    {
        var password = httpContext.Request.Headers["X-Step-Up-Password"].FirstOrDefault();
        if (!string.IsNullOrEmpty(password))
        {
            var user = await _userManager.FindByIdAsync(userId.ToString());
            if (user is not null && await _userManager.CheckPasswordAsync(user, password))
                return null; // password verified — fresh proof of control

            return Unauthorized(new ErrorResponse(
                "Step-up password verification failed. Try again or call POST /api/v1/auth/step-up/initiate for OTP.", 401));
        }

        var token = httpContext.Request.Headers["X-Step-Up-Token"].FirstOrDefault();
        if (string.IsNullOrEmpty(token))
            return Unauthorized(new ErrorResponse(
                "Step-up authentication required for this delegation scope. Provide X-Step-Up-Password or call POST /api/v1/auth/step-up/initiate.", 401));

        var isValid = await _stepUpService.ValidateStepUpTokenAsync(userId, token, "create_delegation");
        if (!isValid)
            return Unauthorized(new ErrorResponse(
                "Step-up token is invalid or expired. Call POST /api/v1/auth/step-up/initiate to get a new one.", 401));

        return null; // token valid
    }

    /// <summary>Length bounds for the free-form purpose string (audit + display text).</summary>
    private static class DelegationRequestLimits
    {
        public const int MinPurposeLength = 5;
        public const int MaxPurposeLength = 500;
    }
}

/// <summary>Request body for delegation creation.</summary>
public record CreateDelegationRequest(
    string DelegatePublicId,
    string Purpose,
    DelegationScope Scope,
    DateTime? ExpiresAt,
    // §15 (roadmap D-5): whether the delegate may re-delegate this grant (default
    // false — non-transitive). Set only when issuing a grant meant to be extended.
    bool AllowRedelegation = false,
    // §15: when set, this is a RE-delegation derived from the named parent grant —
    // scope must be ⊆ parent scope, expiry ≤ parent expiry, and the parent must
    // allow re-delegation (the parent's delegate is the authenticated issuer).
    Guid? ParentDelegationId = null);

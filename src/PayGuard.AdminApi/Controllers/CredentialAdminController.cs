using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using PayGuard.Admin.Domain;
using PayGuard.Admin.Infrastructure;
using PayGuard.AdminApi.Authorization;
using PayGuard.Identity.Domain;
using PayGuard.Payments.Infrastructure;
using PayGuard.Shared.DTOs;
using PayGuard.Shared.Extensions;

namespace PayGuard.AdminApi.Controllers;

/// <summary>
/// Admin credential-rotation surface (spec §7/§30, §27.12; roadmap T-2): an
/// authorized operator may rotate a user's credential/authorization version ON
/// BEHALF of that user (e.g. suspected compromise, support escalation). The
/// hash-chained audit row records BOTH the acting operator (<c>AdminId</c>) and
/// the structured on-behalf-of subject (<c>OnBehalfOfUserId</c>) — two distinct
/// identities, never conflated with the user's own self-initiated rotation
/// (which is attributed to the user directly, ActorType="User").
/// </summary>
[ApiController]
[Route("api/credential-admin")]
[Authorize]
[Authorize(Policy = "AdminOnly")]
[EnableRateLimiting("Global")]
public class CredentialAdminController : AdminBaseController
{
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly PaymentLinkService _paymentLinkService;
    private readonly AdminRepository _adminRepository;
    private readonly ILogger<CredentialAdminController> _logger;

    public CredentialAdminController(
        UserManager<ApplicationUser> userManager,
        PaymentLinkService paymentLinkService,
        AdminRepository adminRepository,
        ILogger<CredentialAdminController> logger)
    {
        _userManager = userManager;
        _paymentLinkService = paymentLinkService;
        _adminRepository = adminRepository;
        _logger = logger;
    }

    /// <summary>
    /// Rotates a user's credential version ON BEHALF of that user (§27.12).
    /// Identical security semantics to the user's self-initiated rotation
    /// (POST /api/v1/kyc/rotate-credentials): version bumped, outstanding links
    /// under the old version revoked, escrow identity unchanged. The T-2 audit
    /// row carries the operator AND the subject, hashed into the chain.
    /// POST /api/v1/credential-admin/{userId}/rotate
    /// </summary>
    [HttpPost("{userId:guid}/rotate")]
    [Authorize(Policy = Permissions.CredentialRotation)]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    [ProducesResponseType(typeof(ErrorResponse), 404)]
    public async Task<IActionResult> RotateOnBehalf(Guid userId)
    {
        var adminId = GetUserId();
        var user = await _userManager.FindByIdAsync(userId.ToString());
        if (user is null)
            return NotFound(new ErrorResponse("User not found", 404));

        if (string.IsNullOrEmpty(user.EscrowIdentityId))
            return BadRequest(new ErrorResponse(
                "No escrow identity to rotate — complete KYC verification first", 400));

        var oldVersion = user.CredentialVersion;
        var escrowIdentityId = user.EscrowIdentityId;

        // Same semantics as the user-initiated path: bump the authorization
        // version; the escrow identity itself is untouched (§7.3).
        user.CredentialVersion = oldVersion + 1;
        await _userManager.UpdateAsync(user);

        var newVersion = user.CredentialVersion;
        var revokedCount = 0;
        try
        {
            revokedCount = await _paymentLinkService.RevokeOutstandingLinksAsync(userId, newVersion);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex,
                "Failed to revoke outstanding escrow links during on-behalf rotation for user {UserId}",
                userId);
        }

        _logger.LogInformation(
            "Credential rotation ON BEHALF: operator {AdminId} rotated user {UserId} " +
            "version {OldVersion} -> {NewVersion} ({RevokedCount} links revoked)",
            adminId, userId, oldVersion, newVersion, revokedCount);

        // T-2: hash-chained row records the operator (AdminId) AND the subject
        // (OnBehalfOfUserId = rotated user) — distinct from the user's own
        // self-initiated rotation row (ActorType="User", no on-behalf subject).
        await WriteRotationAuditAsync(adminId, userId, oldVersion, newVersion, revokedCount, escrowIdentityId);

        return Ok(new
        {
            message = "Credentials rotated on behalf of the user. All outstanding escrow links created under the previous authorization version have been revoked.",
            userId,
            escrowIdentityId,
            credentialVersion = user.CredentialVersion,
            revokedLinkCount = revokedCount
        });
    }

    /// <summary>
    /// Writes the §27.12/T-2 on-behalf audit record. Best-effort — audit failure
    /// must never fail the security operation itself.
    /// </summary>
    private async Task WriteRotationAuditAsync(
        Guid adminId, Guid userId, int oldVersion, int newVersion, int revokedCount, string escrowIdentityId)
    {
        try
        {
            await _adminRepository.AddAuditLogAsync(new AuditLog(
                adminId: adminId,
                action: "CredentialsRotatedOnBehalf",
                entityType: "User",
                entityId: userId.ToString(),
                details: $"credentialVersion {oldVersion} -> {newVersion}; outstanding links revoked: {revokedCount}; escrowIdentityId unchanged",
                actorType: "Admin",
                onBehalfOfUserId: userId));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex,
                "Failed to write on-behalf credential-rotation audit event for user {UserId}", userId);
        }
    }
}
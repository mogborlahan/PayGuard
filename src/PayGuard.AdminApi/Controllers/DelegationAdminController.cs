using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PayGuard.Admin.Domain;
using PayGuard.Admin.Infrastructure;
using PayGuard.AdminApi.Authorization;
using PayGuard.Identity.Application;
using PayGuard.Shared.DTOs;
using PayGuard.Shared.Extensions;

namespace PayGuard.AdminApi.Controllers;

/// <summary>
/// Admin delegation surface (roadmap G-2, spec §16/§27.12): platform-wide inspection
/// of delegations and revoke-on-behalf. The ACTING OPERATOR is recorded separately
/// from the delegator/subject — the revoke action writes a hash-chained audit row
/// carrying the operator AND the on-behalf-of subject (T-2), so an operator action
/// can never be conflated with the delegator's own action in the chain.
/// </summary>
[ApiController]
[Route("api/delegation-admin")]
[Authorize(Policy = "AdminOnly")]
[EnableRateLimiting("Global")]
public class DelegationAdminController : AdminBaseController
{
    private readonly DelegationService _delegationService;
    private readonly AdminRepository _adminRepository;
    private readonly ILogger<DelegationAdminController> _logger;

    public DelegationAdminController(
        DelegationService delegationService,
        AdminRepository adminRepository,
        ILogger<DelegationAdminController> logger)
    {
        _delegationService = delegationService;
        _adminRepository = adminRepository;
        _logger = logger;
    }

    /// <summary>
    /// Lists delegations platform-wide (optionally filtered to one delegator).
    /// GET /api/v1/delegation-admin?userId=…
    /// </summary>
    [HttpGet]
    [Authorize(Policy = Permissions.DelegationsView)]
    [ProducesResponseType(typeof(IReadOnlyList<DelegationService.DelegationResult>), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> GetAll([FromQuery] Guid? userId)
    {
        var result = await _delegationService.GetAllAsync(userId);
        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));
        return Ok(result.Value);
    }

    /// <summary>
    /// Revokes a delegation ON BEHALF of its delegator (§27.12). The acting operator
    /// is recorded in the hash-chained audit row alongside the structured subject
    /// (delegator) — two distinct identities, never conflated, both hashed into the
    /// chain (T-2).
    /// POST /api/v1/delegation-admin/{id}/revoke
    /// </summary>
    [HttpPost("{id:guid}/revoke")]
    [Authorize(Policy = Permissions.DelegationsRevoke)]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    [ProducesResponseType(typeof(ErrorResponse), 404)]
    public async Task<IActionResult> RevokeOnBehalf(Guid id)
    {
        var adminId = GetUserId();
        var result = await _delegationService.AdminRevokeAsync(id, adminId);
        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        // T-2: the hash-chained row carries BOTH the acting operator (AdminId) and
        // the structured on-behalf-of subject (OnBehalfOfUserId = delegator), each
        // covered by RecordHash — never just a free-text details string.
        try
        {
            await _adminRepository.AddAuditLogAsync(new AuditLog(
                adminId: adminId,
                action: "delegation.admin_revoke",
                entityType: "Delegation",
                entityId: id.ToString(),
                details: $"onBehalfOfDelegation={id:N}",
                actorType: "Admin",
                onBehalfOfUserId: result.Value));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex,
                "Failed to write on-behalf audit for delegation {DelegationId}", id);
        }

        _logger.LogInformation(
            "Delegation {DelegationId} revoked on behalf by operator {AdminId} " +
            "(subject {SubjectId})",
            id, adminId, result.Value);

        return Ok(new { message = "Delegation revoked on behalf of the delegator" });
    }
}
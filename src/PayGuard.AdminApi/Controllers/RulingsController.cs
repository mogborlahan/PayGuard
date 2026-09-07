using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PayGuard.Admin.Application;
using PayGuard.Admin.Infrastructure;
using PayGuard.AdminApi.Authorization;
using PayGuard.Dispute.Application;
using PayGuard.Dispute.Domain;
using PayGuard.Dispute.Infrastructure;
using PayGuard.Escrow.Application;
using PayGuard.Escrow.Infrastructure;
using PayGuard.Shared.Enums;
using PayGuard.Shared.Extensions;

namespace PayGuard.AdminApi.Controllers;

/// <summary>
/// Dual-control dispute rulings under DB-enforced approval quorum. A ruling states how the
/// escrowed funds are disposed of (full buyer refund / full seller release / split) plus the
/// fault decision. Every ruling is proposed by one admin and requires a distinct second admin's
/// approval before it is executed — there is no low-value auto-confirm; a single admin can never
/// move funds alone. On quorum, execution both resolves the dispute record AND routes the escrow
/// money movement through the payment outbox (§9).
/// </summary>
[ApiController]
[Route("api/admin/[controller]")]
[Authorize(Policy = "AdminOnly")]
[EnableRateLimiting("Global")]
public class RulingsController : AdminBaseController
{
    private readonly DisputeService _disputeService;
    private readonly DisputeRepository _disputeRepository;
    private readonly DisputeResolutionService _resolutionService;
    private readonly EscrowService _escrowService;
    private readonly BondSettlementService _bondSettlement;
    private readonly AdminService _adminService;
    private readonly ILogger<RulingsController> _logger;

    public RulingsController(
        DisputeService disputeService,
        DisputeRepository disputeRepository,
        DisputeResolutionService resolutionService,
        EscrowService escrowService,
        BondSettlementService bondSettlement,
        AdminService adminService,
        ILogger<RulingsController> logger)
    {
        _disputeService = disputeService;
        _disputeRepository = disputeRepository;
        _resolutionService = resolutionService;
        _escrowService = escrowService;
        _bondSettlement = bondSettlement;
        _adminService = adminService;
        _logger = logger;
    }

    /// <summary>
    /// Proposes a ruling on an active dispute. Every ruling requires quorum: the proposer's own
    /// approval is recorded as the first vote, and a distinct second admin must confirm before
    /// the ruling is applied. The response is always 202 (pending) — there is no low-value path.
    /// Rulings on an escalated (senior-tier) dispute are restricted to senior admins and are final.
    /// </summary>
    [HttpPost("disputes/{disputeId:guid}")]
    [Authorize(Policy = Permissions.DisputesResolve)]
    [ProducesResponseType(typeof(AdminPendingRulingResult), 202)]
    [ProducesResponseType(400)]
    [ProducesResponseType(403)]
    public async Task<IActionResult> Propose(Guid disputeId, [FromBody] ProposeRulingRequest request)
    {
        var adminId = GetUserId();

        var disputeResult = await _disputeService.GetDisputeAsync(disputeId);
        if (disputeResult.IsFailure || disputeResult.Value is null)
            return NotFound(new { message = "Dispute not found" });

        var dispute = disputeResult.Value;
        if (dispute.Status is not ("Open" or "UnderReview" or "Escalated"))
            return BadRequest(new { message = $"Cannot rule on a dispute in status {dispute.Status}" });

        // G11 (spec §18): escalated disputes live on the senior tier — only a SuperAdmin may
        // propose (and later approve) a ruling, because that ruling is FINAL (no appeal window).
        if (dispute.Escalated && !User.IsInRole("SuperAdmin"))
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                message = "This dispute is escalated to the senior review tier — only a senior admin (SuperAdmin) can rule on it."
            });

        if (string.IsNullOrWhiteSpace(request.Resolution) || request.Resolution.Trim().Length < 20)
            return BadRequest(new { message = "A written rationale (min 20 characters) is required before ruling" });

        // Split rulings require buyer + seller basis points that sum to 10000.
        var type = request.ResolutionType;
        int buyerBps;
        int sellerBps;
        if (type == DisputeResolutionType.Split)
        {
            if (!request.BuyerBps.HasValue || !request.SellerBps.HasValue
                || request.BuyerBps + request.SellerBps != 10000)
                return BadRequest(new { message = "Split rulings require buyer + seller basis points to sum to 10000" });
            buyerBps = request.BuyerBps.Value;
            sellerBps = request.SellerBps.Value;
        }
        else
        {
            buyerBps = type == DisputeResolutionType.BuyerFull ? 10000 : 0;
            sellerBps = type == DisputeResolutionType.SellerFull ? 10000 : 0;
        }

        var notes = ComposeNotes(request);
        var rationale = request.Resolution.Trim();

        DisputeResolutionProposal proposal;
        try
        {
            (proposal, _) = await _resolutionService.ProposeResolutionAsync(
                disputeId, adminId, buyerBps, sellerBps, rationale, request.Severity, request.FaultParty);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or KeyNotFoundException)
        {
            return BadRequest(new { message = ex.Message });
        }

        await _adminService.LogAdminActionAsync(new LogAdminActionCommand(
            adminId, "DisputeResolutionProposed", "Dispute", disputeId.ToString(),
            $"Resolution proposed awaiting quorum (buyer {buyerBps}/seller {sellerBps}): {type}"));

        _logger.LogWarning("Resolution {ProposalId} proposed on dispute {DisputeId} by admin {AdminId} — awaiting further admins",
            proposal.Id, disputeId, adminId);

        return Accepted(await ToPendingResultAsync(proposal, adminId));
    }

    /// <summary>
    /// Second-admin confirmation of a proposed resolution. The confirming admin must be distinct
    /// (the proposer's vote is already the first approval). On confirmation the ruling is applied
    /// once quorum is met: dispute resolved AND escrow money moved via the payment outbox.
    /// </summary>
    [HttpPost("{proposalId:guid}/confirm")]
    [Authorize(Policy = Permissions.DisputesResolve)]
    [ProducesResponseType(typeof(AdminRulingApplyResult), 200)]
    [ProducesResponseType(typeof(AdminPendingRulingResult), 202)]
    [ProducesResponseType(400)]
    [ProducesResponseType(409)]
    public async Task<IActionResult> Confirm(Guid proposalId)
    {
        var adminId = GetUserId();

        var proposal = await _disputeRepository.GetProposalWithApprovalsAsync(proposalId);
        if (proposal is null)
            return NotFound(new { message = "Resolution not found" });
        if (proposal.Executed)
            return Conflict(new { message = "Resolution has already been executed" });
        if (proposal.Rejected)
            return Conflict(new { message = "Resolution has been rejected and cannot be approved" });
        if (proposal.Approvals.Any(a => a.AdminId == adminId))
            return Conflict(new { message = "This admin has already approved this resolution" });

        // G11: same senior-only gate on confirmation — an escalated dispute's ruling is final,
        // so every approving admin must be a senior admin too.
        var confirmDispute = await _disputeService.GetDisputeAsync(proposal.DisputeId);
        if (confirmDispute.IsSuccess && confirmDispute.Value?.Escalated == true && !User.IsInRole("SuperAdmin"))
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                message = "This dispute is escalated to the senior review tier — only a senior admin (SuperAdmin) can approve its ruling."
            });

        var executed = await _resolutionService.ApproveResolutionAsync(proposalId, adminId);

        await _adminService.LogAdminActionAsync(new LogAdminActionCommand(
            adminId, "DisputeResolutionApproved", "Dispute", proposal.DisputeId.ToString(),
            $"Admin {adminId} approved resolution {proposalId} (executed: {executed})"));

        if (!executed)
        {
            var pending = await _disputeRepository.GetProposalWithApprovalsAsync(proposalId);
            return Accepted(await ToPendingResultAsync(pending!, adminId));
        }

        // Quorum met — the dispute was resolved inside the service; now route the escrow money.
        var applied = await EnqueueEscrowMovementAsync(proposal);
        if (applied.IsFailure)
            return BadRequest(new { message = applied.Error ?? "Failed to apply ruling" });

        // A ruling on an escalated/appealed dispute is FINAL (no appeal window) — settle the
        // disputant's bond immediately (spec §9.1). Non-escalated rulings settle after the
        // appeal window via AppealWindowExpiryService.
        try
        {
            var finalDispute = await _disputeService.GetDisputeAsync(proposal.DisputeId);
            if (finalDispute.IsSuccess && finalDispute.Value?.Status == "Finalized")
            {
                await _bondSettlement.EnqueueBondSettlementAsync(
                    proposal.DisputeId, finalDispute.Value.TransactionId, finalDispute.Value.OpenedBy,
                    proposal.BuyerBps, proposal.SellerBps);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex,
                "Failed to enqueue bond settlement for finalised dispute {DisputeId}",
                proposal.DisputeId);
        }

        return Ok(applied.Value);
    }

    /// <summary>Any admin can withdraw/reject a pending resolution before it is executed.</summary>
    [HttpPost("{proposalId:guid}/reject")]
    [Authorize(Policy = Permissions.DisputesDismiss)]
    [ProducesResponseType(204)]
    [ProducesResponseType(409)]
    public async Task<IActionResult> Reject(Guid proposalId, [FromBody] RejectRulingRequest? request = null)
    {
        var adminId = GetUserId();

        var proposal = await _disputeRepository.GetProposalWithApprovalsAsync(proposalId);
        if (proposal is null)
            return NotFound(new { message = "Resolution not found" });
        if (proposal.Executed)
            return Conflict(new { message = "An executed resolution cannot be rejected" });

        await _resolutionService.RejectResolutionAsync(proposalId, adminId);

        await _adminService.LogAdminActionAsync(new LogAdminActionCommand(
            adminId, "DisputeResolutionRejected", "Dispute", proposal.DisputeId.ToString(),
            request?.Note ?? "Resolution withdrawn before quorum was met"));
        return NoContent();
    }

    /// <summary>Latest pending (awaiting quorum) resolution for a dispute — drives the confirmation banner.</summary>
    [HttpGet("disputes/{disputeId:guid}/pending")]
    [Authorize(Policy = Permissions.DisputesView)]
    [ProducesResponseType(typeof(AdminPendingRulingResult), 200)]
    public async Task<IActionResult> GetPending(Guid disputeId)
    {
        var pending = await _disputeRepository.GetPendingProposalAsync(disputeId);
        if (pending is null)
            return Ok((AdminPendingRulingResult?)null);
        return Ok(await ToPendingResultAsync(pending, GetUserId()));
    }

    /// <summary>
    /// All proposals awaiting a second admin's approval across every dispute (spec §11 F).
    /// This is the admin queue the SPA polls to show the "Rulings to Approve" dashboard.
    /// </summary>
    [HttpGet("pending")]
    [Authorize(Policy = Permissions.DisputesView)]
    [ProducesResponseType(typeof(IReadOnlyList<AdminPendingRulingResult>), 200)]
    public async Task<IActionResult> GetAllPending()
    {
        var all = await _disputeRepository.GetAllPendingProposalsAsync();
        var currentAdmin = GetUserId();
        var mapped = new List<AdminPendingRulingResult>();
        foreach (var p in all)
            mapped.Add(await ToPendingResultAsync(p, currentAdmin));
        return Ok(mapped);
    }

    /// <summary>
    /// Full proposal detail with approvals, for the confirmation dialog.
    /// </summary>
    [HttpGet("{proposalId:guid}")]
    [Authorize(Policy = Permissions.DisputesView)]
    [ProducesResponseType(typeof(AdminPendingRulingResult), 200)]
    [ProducesResponseType(404)]
    public async Task<IActionResult> GetProposal(Guid proposalId)
    {
        var proposal = await _disputeRepository.GetProposalByIdAsync(proposalId);
        if (proposal is null)
            return NotFound(new { message = "Resolution not found" });
        return Ok(await ToPendingResultAsync(proposal, GetUserId()));
    }

    // ── Escrow money movement (payment outbox) ─────────────────────────

    /// <summary>
    /// Routes the escrowed money for an executed (quorum-met) resolution through the payment
    /// outbox (§9): full seller release, full buyer refund, or a variable-percentage split
    /// captured into two legs. The executor performs the actual capture against the provider.
    /// </summary>
    private async Task<Result<AdminRulingApplyResult>> EnqueueEscrowMovementAsync(DisputeResolutionProposal proposal)
    {
        try
        {
            var disputeResult = await _disputeService.GetDisputeAsync(proposal.DisputeId);
            if (disputeResult.IsFailure || disputeResult.Value is null)
                return Result.Failure<AdminRulingApplyResult>("Dispute not found");
            var dispute = disputeResult.Value;

            var buyerBps = proposal.BuyerBps;
            var sellerBps = proposal.SellerBps;
            var type = buyerBps == 10000 || sellerBps == 0 ? DisputeResolutionType.BuyerFull
                : buyerBps == 0 || sellerBps == 10000 ? DisputeResolutionType.SellerFull
                : DisputeResolutionType.Split;

            if (type == DisputeResolutionType.SellerFull)
            {
                var settlementRef = $"ADM-{Guid.NewGuid():N}"[..12].ToUpperInvariant();
                var escrowResult = await _escrowService.ResolveDisputeForSellerAsync(
                    new ResolveDisputeForSellerCommand(dispute.TransactionId, dispute.Id,
                        proposal.ProposedByAdminId, settlementRef));
                if (escrowResult.IsFailure)
                    return Result.Failure<AdminRulingApplyResult>($"Failed to release escrow to seller: {escrowResult.Error}");
            }
            else if (type == DisputeResolutionType.BuyerFull)
            {
                var escrowResult = await _escrowService.ResolveDisputeForBuyerAsync(
                    new ResolveDisputeForBuyerCommand(dispute.TransactionId, dispute.Id,
                        proposal.ProposedByAdminId, $"Refund per resolution: {proposal.Notes}"));
                if (escrowResult.IsFailure)
                    return Result.Failure<AdminRulingApplyResult>($"Failed to refund buyer: {escrowResult.Error}");
            }
            else
            {
                var escrowResult = await _escrowService.ResolveDisputeSplitAsync(
                    dispute.TransactionId, dispute.Id, proposal.ProposedByAdminId, buyerBps, sellerBps);
                if (escrowResult.IsFailure)
                    return Result.Failure<AdminRulingApplyResult>($"Failed to execute split: {escrowResult.Error}");
            }

            var resolved = await _disputeService.GetDisputeAsync(proposal.DisputeId);
            var final = resolved.Value!;
            return Result.Success(new AdminRulingApplyResult(
                final.Id, final.TransactionId, final.Status, final.Resolution,
                final.ResolutionType, final.ResolutionBuyerBps, final.ResolutionSellerBps, null));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to apply resolution {ProposalId} on dispute {DisputeId}", proposal.Id, proposal.DisputeId);
            return Result.Failure<AdminRulingApplyResult>($"Failed to apply ruling: {ex.Message}");
        }
    }

    private static string? ComposeNotes(ProposeRulingRequest request)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(request.AdminNotes))
            parts.Add(request.AdminNotes.Trim());
        if (!string.IsNullOrWhiteSpace(request.RubricJson))
        {
            try
            {
                var rubric = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(request.RubricJson);
                if (rubric is { Count: > 0 })
                    parts.Add("Rubric: " + string.Join("; ", rubric.Select(kv => $"{kv.Key}: {kv.Value}")));
            }
            catch { /* unstructured rubric — ignore */ }
        }
        return parts.Count > 0 ? string.Join(" | ", parts) : null;
    }

    internal static string ResolutionTypeLabel(int buyerBps, int sellerBps) =>
        buyerBps == 10000 || sellerBps == 0 ? DisputeResolutionType.BuyerFull.ToString()
        : buyerBps == 0 || sellerBps == 10000 ? DisputeResolutionType.SellerFull.ToString()
        : DisputeResolutionType.Split.ToString();

    private async Task<AdminPendingRulingResult> ToPendingResultAsync(DisputeResolutionProposal proposal, Guid currentAdminId)
    {
        var required = await _resolutionService.RequiredApprovalsForDisputeAsync(proposal.DisputeId);
        return new AdminPendingRulingResult(
            proposal.Id, proposal.DisputeId, proposal.ProposedByAdminId,
            proposal.ProposedByAdminId == currentAdminId,
            ResolutionTypeLabel(proposal.BuyerBps, proposal.SellerBps),
            proposal.BuyerBps, proposal.SellerBps,
            proposal.Notes, proposal.Severity.ToString(), proposal.FaultParty.ToString(),
            null, proposal.Notes, proposal.CreatedAt, proposal.Approvals.Count,
            required);
    }
}

/// <summary>Admin proposes a ruling on a dispute.</summary>
public record ProposeRulingRequest(
    string Resolution,
    DisputeSeverity Severity,
    FaultParty FaultParty,
    DisputeResolutionType? ResolutionType = null,
    int? BuyerBps = null,
    int? SellerBps = null,
    string? RubricJson = null,
    string? AdminNotes = null);

/// <summary>Withdrawal of a proposed resolution.</summary>
public record RejectRulingRequest(string? Note);

/// <summary>Outcome of an applied resolution.</summary>
public record AdminRulingApplyResult(
    Guid DisputeId,
    Guid TransactionId,
    string DisputeStatus,
    string? Resolution,
    string? ResolutionType,
    int? BuyerBps,
    int? SellerBps,
    string? ManualStep);

/// <summary>A proposed resolution awaiting a second admin's confirmation (quorum).</summary>
public record AdminPendingRulingResult(
    Guid Id,
    Guid DisputeId,
    Guid ProposedBy,
    bool IsMine,
    string ResolutionType,
    int? BuyerBps,
    int? SellerBps,
    string Resolution,
    string Severity,
    string FaultParty,
    string? RubricJson,
    string? AdminNotes,
    DateTime CreatedAt,
    int ApprovalCount = 1,
    int RequiredApprovals = 2);

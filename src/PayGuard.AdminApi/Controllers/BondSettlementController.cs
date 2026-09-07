using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PayGuard.AdminApi.Authorization;
using PayGuard.Dispute.Infrastructure;
using PayGuard.Escrow.Infrastructure;

namespace PayGuard.AdminApi.Controllers;

/// <summary>
/// Settles a resolved dispute's bond (spec §9.1). After the appeal window closes on an executed
/// ruling, the bond placed on the disputant is either slashed (frivolous dispute: 30% to the
/// platform treasury, the rest to the innocent counterparty) or released back to the disputant.
/// The outcome is derived from the executed resolution's bps; the money movement itself is routed
/// through the payment outbox by <see cref="BondSettlementService"/> — this endpoint never moves
/// funds directly.
/// </summary>
[ApiController]
[Route("api/admin/reconciliation")]
[Authorize(Policy = "AdminOnly")]
[EnableRateLimiting("Global")]
public class BondSettlementController : AdminBaseController
{
    private readonly DisputeService _disputeService;
    private readonly DisputeRepository _disputeRepository;
    private readonly BondSettlementService _bondSettlement;
    private readonly ILogger<BondSettlementController> _logger;

    public BondSettlementController(
        DisputeService disputeService,
        DisputeRepository disputeRepository,
        BondSettlementService bondSettlement,
        ILogger<BondSettlementController> logger)
    {
        _disputeService = disputeService;
        _disputeRepository = disputeRepository;
        _bondSettlement = bondSettlement;
        _logger = logger;
    }

    /// <summary>
    /// Enqueues the bond settlement for a resolved dispute using its executed ruling. When
    /// <c>BondHoldId</c> is omitted the placed bond is located automatically from the outbox
    /// (the BondHold op recorded at dispute-open); the fields remain as a manual reconciliation
    /// override. The disputant/counterparty split is derived from the executed proposal's bps
    /// and the transaction's parties.
    /// </summary>
    [HttpPost("disputes/{disputeId:guid}/settle-bond")]
    [Authorize(Policy = Permissions.DisputesResolve)]
    [ProducesResponseType(202)]
    [ProducesResponseType(400)]
    [ProducesResponseType(404)]
    [ProducesResponseType(409)]
    public async Task<IActionResult> SettleBond(Guid disputeId, [FromBody] SettleBondRequest? request = null)
    {
        request ??= new SettleBondRequest();

        var proposal = await _disputeRepository.GetExecutedProposalAsync(disputeId);
        if (proposal is null)
            return NotFound(new { message = "No executed resolution exists for this dispute — settle the dispute first" });

        var disputeResult = await _disputeService.GetDisputeAsync(disputeId);
        if (disputeResult.IsFailure || disputeResult.Value is null)
            return NotFound(new { message = "Dispute not found" });
        var dispute = disputeResult.Value;

        try
        {
            var manualHoldId = string.IsNullOrWhiteSpace(request.BondHoldId) ? null : request.BondHoldId;
            if (manualHoldId is not null)
            {
                if (request.BondAmountMinor <= 0)
                    return BadRequest(new { message = "BondAmountMinor must be > 0 when BondHoldId is provided" });

                await _bondSettlement.EnqueueBondSettlementAsync(
                    disputeId,
                    dispute.TransactionId,
                    openedByUserId: dispute.OpenedBy,
                    executedBuyerBps: proposal.BuyerBps,
                    executedSellerBps: proposal.SellerBps,
                    bondHoldId: manualHoldId,
                    bondAmountMinor: request.BondAmountMinor);
            }
            else
            {
                // Automated path: the bond hold recorded at dispute-open is located from the outbox.
                await _bondSettlement.EnqueueBondSettlementAsync(
                    disputeId,
                    dispute.TransactionId,
                    openedByUserId: dispute.OpenedBy,
                    executedBuyerBps: proposal.BuyerBps,
                    executedSellerBps: proposal.SellerBps);
            }
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new { message = ex.Message });
        }

        _logger.LogInformation(
            "Bond settlement enqueued for dispute {DisputeId} (buyer {BuyerBps}/seller {SellerBps})",
            disputeId, proposal.BuyerBps, proposal.SellerBps);

        return Accepted(new { disputeId, status = "bond-settlement-enqueued" });
    }
}

/// <summary>Request to settle a resolved dispute's bond (spec §9.1). Fields optional: when omitted
/// the placed bond hold is located automatically from the outbox.</summary>
public record SettleBondRequest(string? BondHoldId = null, long BondAmountMinor = 0);

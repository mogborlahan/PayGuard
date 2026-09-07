using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PayGuard.Dispute.Domain;
using PayGuard.Escrow.Infrastructure;
using PayGuard.Shared.Enums;

namespace PayGuard.Dispute.Infrastructure;

/// <summary>
/// DB-enforced dual-control resolution. No single admin can move funds: a resolution
/// must be proposed by one admin and then approved by a distinct second (or higher)
/// quorum before it is executed. Every proposal and approval is an append-only,
/// non-deletable row — the off-chain analog of the design's 2-of-3 arbitration.
/// Escalated/appealed disputes require senior admins (AdminAccount.IsSenior) and a
/// higher quorum, re-validated here at the service layer as defense in depth.
/// </summary>
public class DisputeResolutionService
{
    private readonly DisputeRepository _repository;
    private readonly EscrowDbContext? _escrow;
    private readonly ILogger<DisputeResolutionService> _logger;

    private const int DefaultRequiredApprovals = 2;
    private const int SeniorRequiredApprovals = 3;
    // High-value tier (spec §8): an escrow of at least this many minor units (kobo —
    // ≈ ₦10,000,000, the spec's US$10k tier) requires the same quorum as an escalated
    // dispute. Looked up from the escrow transaction so the DB-enforced execution
    // threshold can never be lower than the ruling tier the admins were told about.
    public const long HighValueThresholdMinor = 1_000_000_000L;

    /// <summary>
    /// Synchronous quorum rule shared with the admin read-models: escalated disputes and
    /// high-value escrows (≥ <see cref="HighValueThresholdMinor"/> minor units) both
    /// require the senior/high-value quorum; everything else the default quorum.
    /// </summary>
    public static int QuorumFor(long amountMinor, bool escalated) =>
        escalated || amountMinor >= HighValueThresholdMinor
            ? SeniorRequiredApprovals
            : DefaultRequiredApprovals;

    /// <summary>
    /// Legacy constructor kept for callers/tests that construct the service without the
    /// escrow context (the high-value quorum tier is inert without it — the amount lookup
    /// is skipped and non-escalated disputes keep the default quorum).
    /// </summary>
    public DisputeResolutionService(
        DisputeRepository repository,
        ILogger<DisputeResolutionService> logger)
        : this(repository, escrow: null, logger)
    {
    }

    /// <summary>
    /// DI constructor. The escrow context supplies the deal amount so high-value disputes
    /// require a three-admin quorum even when they were never escalated.
    /// </summary>
    public DisputeResolutionService(
        DisputeRepository repository,
        EscrowDbContext? escrow,
        ILogger<DisputeResolutionService> logger)
    {
        _repository = repository;
        _escrow = escrow;
        _logger = logger;
    }

    /// <summary>
    /// Creates a resolution proposal and records the proposer's own vote as the first
    /// approval. The proposal is not executed until a distinct second admin also approves.
    /// </summary>
    public async Task<(DisputeResolutionProposal Proposal, bool Executed)> ProposeResolutionAsync(
        Guid disputeId, Guid adminId, int buyerBps, int sellerBps, string notes,
        DisputeSeverity severity, FaultParty faultParty)
    {
        var dispute = await _repository.GetByIdAsync(disputeId)
            ?? throw new KeyNotFoundException($"Dispute {disputeId} not found");

        if (dispute.Status is not (DisputeStatus.Open or DisputeStatus.UnderReview or DisputeStatus.Escalated))
            throw new InvalidOperationException($"Dispute is not ready for resolution (status: {dispute.Status})");
        if (buyerBps + sellerBps != 10000)
            throw new ArgumentException("Bps must total 10000");
        if (string.IsNullOrWhiteSpace(notes) || notes.Trim().Length < 20)
            throw new ArgumentException("Written rationale (min 20 chars) is required");

        await EnsureEligibleAsync(adminId, dispute.Escalated);

        var proposal = new DisputeResolutionProposal
        {
            DisputeId = disputeId,
            ProposedByAdminId = adminId,
            BuyerBps = buyerBps,
            SellerBps = sellerBps,
            Severity = severity,
            FaultParty = faultParty,
            Notes = notes.Trim(),
            EvidenceMerkleRootAtProposal = ComputeEvidenceRoot(dispute, buyerBps, sellerBps, notes.Trim())
        };

        await _repository.AddProposalAsync(proposal);
        _logger.LogInformation("Resolution proposal {ProposalId} created on dispute {DisputeId} by admin {AdminId}",
            proposal.Id, disputeId, adminId);

        // Proposer's own approval is recorded as the first vote (mirrors on-chain
        // proposeResolution auto-confirming). With the default 2-admin quorum this still
        // requires one more distinct admin before the proposal is executed, so no single
        // admin can move funds alone.
        var approved = await ApproveResolutionAsync(proposal.Id, adminId);
        return (proposal, approved);
    }

    /// <summary>
    /// Records a distinct admin's approval. Once the required number of distinct approvals
    /// is met, the proposal is executed (dispute resolved) and the method returns true.
    /// </summary>
    public async Task<bool> ApproveResolutionAsync(Guid proposalId, Guid adminId)
    {
        var proposal = await _repository.GetProposalWithApprovalsAsync(proposalId)
            ?? throw new KeyNotFoundException($"Proposal {proposalId} not found");

        if (proposal.Executed)
            throw new InvalidOperationException("Proposal already executed");
        if (proposal.Rejected)
            throw new InvalidOperationException("Proposal has been rejected and cannot be approved");

        var dispute = await _repository.GetByIdAsync(proposal.DisputeId)
            ?? throw new KeyNotFoundException($"Dispute {proposal.DisputeId} not found");
        await EnsureEligibleAsync(adminId, dispute.Escalated);

        proposal.AddApproval(adminId);
        await _repository.UpdateProposalAsync(proposal);

        var required = await RequiredApprovalsForAsync(dispute);
        var currentCount = proposal.Approvals.Count;
        if (currentCount < required)
        {
            _logger.LogInformation("Approval {AdminId} recorded on proposal {ProposalId} ({Current}/{Required})",
                adminId, proposalId, currentCount, required);
            return false;
        }

        return await TryExecuteAsync(proposal);
    }

    /// <summary>Withdraws/rejects a pending proposal before it is executed (never applied).</summary>
    public async Task RejectResolutionAsync(Guid proposalId, Guid adminId)
    {
        var proposal = await _repository.GetProposalWithApprovalsAsync(proposalId)
            ?? throw new KeyNotFoundException($"Proposal {proposalId} not found");

        if (proposal.Executed)
            throw new InvalidOperationException("An executed proposal cannot be rejected");

        proposal.Reject();
        await _repository.UpdateProposalAsync(proposal);
        _logger.LogInformation("Resolution proposal {ProposalId} rejected by admin {AdminId}", proposalId, adminId);
    }

    /// <summary>Number of distinct approvals required before a proposal is executed.</summary>
    public async Task<int> RequiredApprovalsForDisputeAsync(Guid disputeId)
    {
        var dispute = await _repository.GetByIdAsync(disputeId);
        if (dispute is null)
            throw new KeyNotFoundException($"Dispute {disputeId} not found");
        return await RequiredApprovalsForAsync(dispute);
    }

    /// <summary>
    /// Quorum required before a proposal executes. Escalated disputes require the senior
    /// quorum; non-escalated high-value deals (≥ <see cref="HighValueThresholdMinor"/> in
    /// minor units) require the high-value quorum; everything else the default quorum.
    /// The escrow lookup is best-effort — if the transaction cannot be read (or no escrow
    /// context is wired) the dispute keeps the default quorum, so no path ever returns
    /// fewer approvals than the pre-tier behaviour.
    /// </summary>
    private async Task<int> RequiredApprovalsForAsync(Domain.Dispute dispute)
    {
        long amountMinor = 0;
        if (_escrow is not null)
        {
            var txn = await _escrow.Transactions.AsNoTracking()
                .FirstOrDefaultAsync(t => t.Id == dispute.TransactionId);
            if (txn is not null)
                amountMinor = ToMinor(txn.Amount);
        }
        return QuorumFor(amountMinor, dispute.Escalated);
    }

    private static long ToMinor(decimal majorAmount)
    {
        try { return (long)(majorAmount * 100); }
        catch (OverflowException) { return long.MaxValue; }
    }

    /// <summary>
    /// Defense-in-depth eligibility check against AdminAccount: the admin must be active for any
    /// ruling, and escalated/appealed disputes additionally require a senior admin.
    /// </summary>
    private async Task EnsureEligibleAsync(Guid adminId, bool escalated)
    {
        var admin = await _repository.GetAdminAccountAsync(adminId);
        if (admin is null || !admin.Active)
            throw new UnauthorizedAccessException("Not an active admin");
        if (escalated && !admin.IsSenior)
            throw new UnauthorizedAccessException("Escalated disputes require a senior admin");
    }

    private async Task<bool> TryExecuteAsync(DisputeResolutionProposal proposal)
    {
        var dispute = await _repository.GetByIdAsync(proposal.DisputeId)
            ?? throw new KeyNotFoundException($"Dispute {proposal.DisputeId} not found");
        if (dispute.Status is DisputeStatus.Resolved or DisputeStatus.Dismissed or DisputeStatus.Finalized)
            return false;

        // Full outcomes map bps to the canonical type so the dispute record carries the
        // decision the escrow executor acts on. C2 wires the escrow money movement enqueue.
        var type = proposal.BuyerBps == 10000 || proposal.SellerBps == 0
            ? DisputeResolutionType.BuyerFull
            : proposal.BuyerBps == 0 || proposal.SellerBps == 10000
                ? DisputeResolutionType.SellerFull
                : DisputeResolutionType.Split;

        dispute.Resolve(
            proposal.ProposedByAdminId,
            proposal.Notes,
            proposal.Severity,
            proposal.FaultParty,
            proposal.Notes,
            type,
            proposal.BuyerBps,
            proposal.SellerBps,
            proposal.EvidenceMerkleRootAtProposal);
        await _repository.UpdateAsync(dispute);

        proposal.Executed = true;
        await _repository.UpdateProposalAsync(proposal);
        _logger.LogInformation("Resolution proposal {ProposalId} executed on dispute {DisputeId} ({Type}, buyer {BuyerBps}/seller {SellerBps})",
            proposal.Id, proposal.DisputeId, type, proposal.BuyerBps, proposal.SellerBps);

        return true;
    }

    /// <summary>
    /// Deterministic tamper-evident root over every evidence + message + the proposed
    /// resolution, anchored at proposal time so the parties can later prove what the
    /// arbitrators saw. Each item is hashed into its own leaf and the leaves are combined
    /// into a real merkle root via <see cref="MerkleTreeHelper"/> (C5).
    /// </summary>
    public static string ComputeEvidenceRoot(Domain.Dispute dispute, int buyerBps, int sellerBps, string notes)
    {
        var leaves = new List<string>();

        foreach (var ev in dispute.Evidence.OrderBy(e => e.CreatedAt))
        {
            var contentHash = !string.IsNullOrWhiteSpace(ev.FileHash)
                ? ev.FileHash
                : MerkleTreeHelper.Hash($"evidence|{ev.Id:N}|{ev.FileUrl}");
            leaves.Add(MerkleTreeHelper.Hash($"evidence|{ev.Id:N}|{ev.UploadedBy:N}|{contentHash}"));
        }

        foreach (var m in dispute.Messages.OrderBy(m => m.CreatedAt))
        {
            leaves.Add(MerkleTreeHelper.Hash($"message|{m.Id:N}|{m.SenderId:N}|{MerkleTreeHelper.Hash(m.Message)}|{m.CreatedAt:O}"));
        }

        leaves.Add(MerkleTreeHelper.Hash($"resolution|{buyerBps}|{sellerBps}|{notes}"));

        return MerkleTreeHelper.ComputeRoot(leaves);
    }
}

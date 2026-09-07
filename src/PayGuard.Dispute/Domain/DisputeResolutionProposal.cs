namespace PayGuard.Dispute.Domain;

using PayGuard.Shared.Enums;

/// <summary>
/// An admin's proposed resolution of a dispute under DB-enforced dual control.
/// Funds are never moved by a single admin: this proposal only becomes effective once
/// the required number of distinct, approving admins (the quorum) have each recorded a
/// permanent <see cref="DisputeResolutionApproval"/> row. This is the DB analog of the
/// design's on-chain 2-of-3 arbitration — the proposal and its approvals are
/// append-only, non-deletable rows.
/// </summary>
public class DisputeResolutionProposal
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid DisputeId { get; set; }
    public Guid ProposedByAdminId { get; set; }

    /// <summary>Buyer share in basis points (Split rulings; must sum to 10000 with seller).</summary>
    public int BuyerBps { get; set; }

    /// <summary>Seller share in basis points (Split rulings).</summary>
    public int SellerBps { get; set; }

    /// <summary>Severity classification set at proposal time (required by the scoring engine).</summary>
    public DisputeSeverity Severity { get; set; }

    /// <summary>Which party was found at fault (required by the scoring engine).</summary>
    public FaultParty FaultParty { get; set; }

    /// <summary>Written decision rationale (required, min length enforced at the service layer).</summary>
    public string Notes { get; set; } = string.Empty;

    /// <summary>
    /// Merkle root over the evidence + message set that was present when the proposal was
    /// created, so the parties can later prove what the arbitrators saw. Populated by the
    /// service (C5 wires the deterministic computation).
    /// </summary>
    public string? EvidenceMerkleRootAtProposal { get; set; }

    /// <summary>True once the proposal has met quorum and been applied to the escrow + dispute.</summary>
    public bool Executed { get; set; }

    /// <summary>True once the proposal has been withdrawn/rejected — it is never applied.</summary>
    public bool Rejected { get; set; }

    public DateTime? RejectedAt { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    private readonly List<DisputeResolutionApproval> _approvals = [];
    public IReadOnlyCollection<DisputeResolutionApproval> Approvals => _approvals.AsReadOnly();

    public void AddApproval(Guid adminId)
    {
        if (_approvals.Any(a => a.AdminId == adminId))
            throw new InvalidOperationException("This admin has already approved this proposal");
        if (Executed)
            throw new InvalidOperationException("This proposal has already been executed");
        if (Rejected)
            throw new InvalidOperationException("This proposal has already been rejected");

        _approvals.Add(new DisputeResolutionApproval
        {
            ProposalId = Id,
            AdminId = adminId,
            CreatedAt = DateTime.UtcNow
        });
    }

    public void Reject()
    {
        if (Executed)
            throw new InvalidOperationException("An executed proposal cannot be rejected");
        if (Rejected)
            throw new InvalidOperationException("This proposal has already been rejected");

        Rejected = true;
        RejectedAt = DateTime.UtcNow;
    }
}

/// <summary>
/// A permanent, per-admin vote on a <see cref="DisputeResolutionProposal"/>. The
/// (ProposalId, AdminId) pair is unique — an admin can approve a given proposal at most
/// once, and the row cannot be deleted (append-only). Mirrors an on-chain signature.
/// </summary>
public class DisputeResolutionApproval
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ProposalId { get; set; }
    public Guid AdminId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public DisputeResolutionProposal? Proposal { get; set; }
}

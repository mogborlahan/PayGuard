using PayGuard.Shared.Abstractions;
using PayGuard.Shared.Enums;

namespace PayGuard.Dispute.Domain;

public class Dispute : BaseEntity
{
    public Guid TransactionId { get; private set; }
    public Guid OpenedBy { get; private set; }
    public string Reason { get; private set; }
    public DisputeStatus Status { get; private set; }
    public Guid? ResolvedBy { get; private set; }
    public DateTime? ResolvedAt { get; private set; }
    public string? Resolution { get; private set; }
    public string? AdminNotes { get; private set; }

    // ── Arbitration lifecycle (time-boxed phases) ───────────────────
    /// <summary>Window during which the parties may submit evidence. Set at open.</summary>
    public DateTime? EvidenceDeadline { get; private set; }

    /// <summary>Window within which the assigned admin must act; auto-escalates past this.</summary>
    public DateTime? SlaDeadline { get; private set; }

    /// <summary>Admin currently handling the case (round-robin assignment at open).</summary>
    public Guid? AssignedAdminId { get; private set; }

    /// <summary>True once the dispute has been raised to the senior tier (appeal).</summary>
    public bool Escalated { get; private set; }

    /// <summary>True once a party has used their one-time appeal.</summary>
    public bool Appealed { get; private set; }

    /// <summary>Deadline for filing an appeal after resolution/dismissal. After this the ruling is final.</summary>
    public DateTime? AppealDeadline { get; private set; }

    // ── Ruling outcome ──────────────────────────────────────────────
    /// <summary>How the escrow funds were disposed of (full buyer / full seller / split).</summary>
    public DisputeResolutionType? ResolutionType { get; private set; }

    /// <summary>Buyer share in basis points (Split rulings; must sum to 10000 with seller).</summary>
    public int? ResolutionBuyerBps { get; private set; }

    /// <summary>Seller share in basis points (Split rulings).</summary>
    public int? ResolutionSellerBps { get; private set; }

    /// <summary>Merkle root over all evidence + message hashes at ruling time.</summary>
    public string? EvidenceMerkleRoot { get; private set; }

    // ── Trust Score Integration (§4) ────────────────────────────────
    /// <summary>Severity classification set at resolve time. Required by the scoring engine.</summary>
    public DisputeSeverity? Severity { get; private set; }

    /// <summary>Which party was found at fault. Required by the scoring engine.</summary>
    public FaultParty? FaultParty { get; private set; }

    private readonly List<DisputeEvidence> _evidence = [];
    public IReadOnlyCollection<DisputeEvidence> Evidence => _evidence.AsReadOnly();

    private readonly List<DisputeMessage> _messages = [];
    public IReadOnlyCollection<DisputeMessage> Messages => _messages.AsReadOnly();

    private Dispute()
    {
        Reason = string.Empty;
    }

    public Dispute(Guid transactionId, Guid openedBy, string reason)
    {
        TransactionId = transactionId;
        OpenedBy = openedBy;
        Reason = reason;
        Status = DisputeStatus.Open;
        SetDeadlines();
    }

    /// <summary>
    /// Creates a dispute with an explicit id. Used when the escrow module opens a
    /// dispute first (stamping the id on the transaction) and then persists the
    /// supporting Dispute record here, so the transaction's DisputeId always points
    /// at a real row in the Dispute module (admin + seller lists read this table).
    /// </summary>
    public Dispute(Guid id, Guid transactionId, Guid openedBy, string reason)
        : base(id)
    {
        TransactionId = transactionId;
        OpenedBy = openedBy;
        Reason = reason;
        Status = DisputeStatus.Open;
        SetDeadlines();
    }

    /// <summary>Default phase windows: 72h evidence collection, 7-day admin SLA, 7-day appeal window.</summary>
    private const int EvidenceWindowHours = 72;
    private const int SlaWindowDays = 7;
    private const int AppealWindowDays = 7;

    private void SetDeadlines()
    {
        var now = DateTime.UtcNow;
        EvidenceDeadline = now.AddHours(EvidenceWindowHours);
        SlaDeadline = now.AddDays(SlaWindowDays);
    }

    public void AddEvidence(Guid uploadedBy, string fileUrl, string? description = null, string? fileHash = null)
    {
        if (Status is DisputeStatus.Resolved or DisputeStatus.Dismissed or DisputeStatus.Finalized)
            throw new InvalidOperationException(
                $"Cannot add evidence to a dispute that is already {Status}");

        _evidence.Add(new DisputeEvidence(Id, uploadedBy, fileUrl, description, fileHash));
        UpdatedAt = DateTime.UtcNow;
    }

    public void Escalate(Guid escalatedBy, string? notes = null)
    {
        if (Status != DisputeStatus.Open)
            throw new InvalidOperationException(
                $"Cannot escalate a dispute in status {Status}; only Open disputes can be escalated");

        Status = DisputeStatus.UnderReview;
        AdminNotes = notes;
        UpdatedAt = DateTime.UtcNow;
    }

    /// <summary>
    /// Raises an in-review dispute to the senior tier (senior panel routing or SLA escalation).
    /// Rulings on an escalated dispute are final (Resolve/Dismiss land on Finalized).
    /// </summary>
    public void MarkEscalated(Guid escalatedBy, string? notes = null)
    {
        if (Status is not (DisputeStatus.Open or DisputeStatus.UnderReview))
            throw new InvalidOperationException(
                $"Cannot escalate a dispute in status {Status}; only Open or UnderReview disputes can be raised");

        Escalated = true;
        Status = DisputeStatus.Escalated;
        AdminNotes = notes;
        UpdatedAt = DateTime.UtcNow;
    }

    /// <summary>
    /// One-time party appeal after a ruling: reopens the case to the senior tier.
    /// Future rulings on an appealed dispute are final (Resolve/Dismiss land on Finalized).
    /// </summary>
    public void Appeal(Guid appealedBy, string? notes = null)
    {
        if (Status is not (DisputeStatus.Resolved or DisputeStatus.Dismissed))
            throw new InvalidOperationException(
                $"Cannot appeal a dispute in status {Status}; only Resolved or Dismissed disputes can be appealed");
        if (Appealed)
            throw new InvalidOperationException("This dispute has already been appealed");

        Appealed = true;
        Escalated = true;
        Status = DisputeStatus.Escalated;
        AdminNotes = notes;
        UpdatedAt = DateTime.UtcNow;
    }

    /// <summary>
    /// Assigns the admin responsible for the case (round-robin at open, self-assign later).
    /// </summary>
    public void AssignTo(Guid adminId)
    {
        AssignedAdminId = adminId;
        UpdatedAt = DateTime.UtcNow;
    }

    public void Resolve(Guid resolvedBy, string resolution, DisputeSeverity severity, FaultParty faultParty,
        string? notes = null, DisputeResolutionType? resolutionType = null,
        int? buyerBps = null, int? sellerBps = null, string? evidenceMerkleRoot = null)
    {
        if (Status is not (DisputeStatus.Open or DisputeStatus.UnderReview or DisputeStatus.Escalated))
            throw new InvalidOperationException(
                $"Cannot resolve a dispute in status {Status}");

        // ResolutionType is inferred only when basis points are provided (explicit split/full
        // rulings). A resolve with no split info keeps the outcome untyped — the escrow money
        // movement (release vs refund) is decided by the caller's full/split path.
        var type = resolutionType;
        if (type is null && (buyerBps.HasValue || sellerBps.HasValue))
        {
            type = buyerBps == 10000 || sellerBps == 0 ? DisputeResolutionType.BuyerFull
                : buyerBps == 0 || sellerBps == 10000 ? DisputeResolutionType.SellerFull
                : DisputeResolutionType.Split;
        }

        if (type == DisputeResolutionType.Split)
        {
            if (!buyerBps.HasValue || !sellerBps.HasValue || buyerBps + sellerBps != 10000)
                throw new InvalidOperationException("Split rulings require buyer + seller basis points to sum to 10000");
        }
        else if (type is not null)
        {
            buyerBps = type == DisputeResolutionType.BuyerFull ? 10000 : 0;
            sellerBps = type == DisputeResolutionType.SellerFull ? 10000 : 0;
        }

        // A ruling on an escalated dispute is final — the case cannot be reopened further.
        Status = Escalated ? DisputeStatus.Finalized : DisputeStatus.Resolved;
        ResolvedBy = resolvedBy;
        ResolvedAt = DateTime.UtcNow;
        if (Status == DisputeStatus.Resolved)
            AppealDeadline = DateTime.UtcNow.AddDays(AppealWindowDays);
        Resolution = resolution;
        Severity = severity;
        FaultParty = faultParty;
        ResolutionType = type;
        ResolutionBuyerBps = buyerBps;
        ResolutionSellerBps = sellerBps;
        EvidenceMerkleRoot = evidenceMerkleRoot;
        AdminNotes = notes;
        UpdatedAt = DateTime.UtcNow;
    }

    public void Dismiss(Guid dismissedBy, string reason, string? notes = null)
    {
        if (Status is not (DisputeStatus.Open or DisputeStatus.UnderReview or DisputeStatus.Escalated))
            throw new InvalidOperationException(
                $"Cannot dismiss a dispute in status {Status}");

        // A dismissal on an escalated dispute is final, mirroring Resolve above.
        Status = Escalated ? DisputeStatus.Finalized : DisputeStatus.Dismissed;
        ResolvedBy = dismissedBy;
        ResolvedAt = DateTime.UtcNow;
        if (Status == DisputeStatus.Dismissed)
            AppealDeadline = DateTime.UtcNow.AddDays(AppealWindowDays);
        Resolution = reason;
        AdminNotes = notes;
        UpdatedAt = DateTime.UtcNow;
    }

    /// <summary>
    /// Records the merkle root of all evidence + message hashes at ruling time so
    /// the parties can later prove what evidence existed when the ruling was made.
    /// </summary>
    public void AnchorEvidence(string merkleRoot)
    {
        EvidenceMerkleRoot = merkleRoot;
        UpdatedAt = DateTime.UtcNow;
    }

    /// <summary>
    /// Transition to Finalized after the appeal window expires without an appeal (spec §12).
    /// This is a terminal state — the dispute is now read-only and triggers bond settlement.
    /// </summary>
    public void Finalise(string reason)
    {
        if (Status is not (DisputeStatus.Resolved or DisputeStatus.Dismissed))
            throw new InvalidOperationException(
                $"Cannot finalise a dispute in status {Status}; only Resolved or Dismissed disputes can be finalised via appeal-window expiry");

        Status = DisputeStatus.Finalized;
        AdminNotes = reason;
        UpdatedAt = DateTime.UtcNow;
    }
}

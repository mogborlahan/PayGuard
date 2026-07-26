using PayGuard.Shared.Abstractions;
using PayGuard.Shared.Extensions;

namespace PayGuard.Admin.Domain;

/// <summary>
/// Represents a pending approval request in the maker-checker pattern (§9.2).
/// When an admin action (release, refund, cancel) exceeds the configured threshold,
/// a second, distinct admin must approve before the action takes effect.
/// Also used for Tier 2/3 configuration changes.
/// </summary>
public class ApprovalRequest : BaseEntity
{
    /// <summary>Type of action requiring approval.</summary>
    public ApprovalRequestType RequestType { get; private set; }

    /// <summary>The transaction ID this approval is for (nullable for config changes).</summary>
    public Guid? TransactionId { get; private set; }

    /// <summary>The amount being released/refunded (0 for config changes).</summary>
    public decimal Amount { get; private set; }

    /// <summary>The admin who initiated the request (maker).</summary>
    public Guid RequestedBy { get; private set; }

    /// <summary>Current status of this approval request.</summary>
    public ApprovalStatus Status { get; private set; }

    /// <summary>The admin who approved/rejected this request (checker). Must be different from RequestedBy.</summary>
    public Guid? ReviewedBy { get; private set; }

    /// <summary>When the request was approved/rejected.</summary>
    public DateTime? ReviewedAt { get; private set; }

    /// <summary>Reason for the request (provided by maker).</summary>
    public string? Reason { get; private set; }

    /// <summary>Rejection reason (provided by checker, required on reject).</summary>
    public string? RejectionReason { get; private set; }

    private ApprovalRequest()
    {
    }

    public ApprovalRequest(
        ApprovalRequestType requestType,
        Guid? transactionId,
        decimal amount,
        Guid requestedBy,
        string? reason = null)
    {
        RequestType = requestType;
        TransactionId = transactionId;
        Amount = amount;
        RequestedBy = requestedBy;
        Status = ApprovalStatus.Pending;
        Reason = reason;
    }

    /// <summary>
    /// Approves this request. The checker must be a different admin than the maker.
    /// </summary>
    public Result Approve(Guid checkerId)
    {
        if (checkerId == RequestedBy)
            return Result.Failure("A request cannot be approved by the same admin who created it.");

        if (Status != ApprovalStatus.Pending)
            return Result.Failure($"Cannot approve a request with status '{Status}'.");

        Status = ApprovalStatus.Approved;
        ReviewedBy = checkerId;
        ReviewedAt = DateTime.UtcNow;
        UpdatedAt = DateTime.UtcNow;
        return Result.Success();
    }

    /// <summary>
    /// Rejects this request.
    /// </summary>
    public Result Reject(Guid checkerId, string rejectionReason)
    {
        if (checkerId == RequestedBy)
            return Result.Failure("A request cannot be rejected by the same admin who created it.");

        if (Status != ApprovalStatus.Pending)
            return Result.Failure($"Cannot reject a request with status '{Status}'.");

        Status = ApprovalStatus.Rejected;
        ReviewedBy = checkerId;
        ReviewedAt = DateTime.UtcNow;
        RejectionReason = rejectionReason;
        UpdatedAt = DateTime.UtcNow;
        return Result.Success();
    }
}

/// <summary>
/// Types of actions that can require maker-checker approval.
/// </summary>
public enum ApprovalRequestType
{
    ReleaseFunds = 0,
    RefundTransaction = 1,
    CancelTransaction = 2,
    ConfigChangeTier2 = 3,
    ConfigChangeTier3 = 4,
    ResolveDisputeSeller = 5,
    ResolveDisputeBuyer = 6
}

/// <summary>
/// Status of an approval request.
/// </summary>
public enum ApprovalStatus
{
    Pending = 0,
    Approved = 1,
    Rejected = 2
}

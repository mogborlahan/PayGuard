using PayGuard.Shared.Abstractions;
using PayGuard.Shared.Enums;

namespace PayGuard.Escrow.Domain;

/// <summary>
/// Tracks the return of an item from buyer back to seller as part of dispute resolution.
/// Mirrors the delivery flow with key differences: mandatory photo always, deadline enforcement,
/// seller-side PIN confirmation, and cost responsibility tracking.
/// </summary>
public class ReturnRecord : BaseEntity
{
    /// <summary>The escrow transaction this return belongs to.</summary>
    public Guid TransactionId { get; private set; }

    /// <summary>The dispute that triggered this return.</summary>
    public Guid DisputeId { get; private set; }

    /// <summary>Current return status.</summary>
    public ReturnStatus Status { get; private set; }

    /// <summary>Which party was at fault (from resolution outcome).</summary>
    public FaultParty FaultParty { get; private set; }

    /// <summary>Who pays for return shipping (from resolution or default policy).</summary>
    public CostResponsibility CostResponsibility { get; private set; }

    /// <summary>Deadline by which the buyer must dispatch the return.</summary>
    public DateTime ReturnDeadline { get; private set; }

    /// <summary>Name of the rider or bus contact for the return leg.</summary>
    public string RiderOrBusName { get; private set; } = string.Empty;

    /// <summary>Phone number of the rider or bus contact for the return leg.</summary>
    public string RiderOrBusPhone { get; private set; } = string.Empty;

    /// <summary>Name of the pickup station (only for bus-park return).</summary>
    public string? PickupStationName { get; private set; }

    /// <summary>6-digit PIN for the seller to confirm receipt of returned item.</summary>
    public string ReturnPin { get; private set; } = string.Empty;

    /// <summary>URL of the handoff photo (mandatory for all return types).</summary>
    public string HandoffPhotoUrl { get; private set; } = string.Empty;

    /// <summary>When the handoff photo was taken.</summary>
    public DateTime HandoffPhotoTakenAt { get; private set; }

    /// <summary>When the buyer submitted dispatch of the return.</summary>
    public DateTime? DispatchedAt { get; private set; }

    /// <summary>When the seller confirmed receipt via return PIN.</summary>
    public DateTime? ConfirmedAt { get; private set; }

    /// <summary>Whether the dispute is re-opened because seller disputes item condition.</summary>
    public bool SellerDisputedCondition { get; private set; }

    private ReturnRecord() { }

    /// <summary>
    /// Whether the anti-phishing warning text was shown to the buyer before they submitted the
    /// return dispatch details.
    /// </summary>
    /// <remarks>
    /// The return leg carries the same audit requirement as the outbound leg
    /// ("Dispatch Architecture.txt" §5.4): the warning must be shown, and the fact that it was
    /// shown must be logged with a timestamp. Returns are the leg where a buyer is most likely
    /// to be contacted by a genuine-looking stranger, so the warning is if anything more
    /// important here. See <see cref="DeliveryRecord.WarningDisplayed"/> for why the flag is
    /// optional rather than enforced.
    /// </remarks>
    public bool WarningDisplayed { get; private set; }

    /// <summary>When the anti-phishing warning was displayed to the buyer.</summary>
    public DateTime? WarningDisplayedAt { get; private set; }

    public ReturnRecord(
        Guid transactionId,
        Guid disputeId,
        FaultParty faultParty,
        CostResponsibility costResponsibility,
        DateTime returnDeadline)
    {
        TransactionId = transactionId;
        DisputeId = disputeId;
        FaultParty = faultParty;
        CostResponsibility = costResponsibility;
        ReturnDeadline = returnDeadline;
        Status = ReturnStatus.ReturnRequired;
    }

    /// <summary>
    /// Buyer submits return dispatch details. Photo is mandatory for all return types.
    /// Moves status from ReturnRequired to ReturnDispatchSubmitted.
    /// </summary>
    public void SubmitReturnDispatch(
        string riderOrBusName,
        string riderOrBusPhone,
        string? pickupStationName,
        string returnPin,
        string handoffPhotoUrl,
        DateTime handoffPhotoTakenAt,
        bool warningDisplayed = false)
    {
        if (Status != ReturnStatus.ReturnRequired)
            throw new InvalidOperationException($"Cannot submit return dispatch: return is in {Status} status.");

        if (string.IsNullOrWhiteSpace(riderOrBusName))
            throw new ArgumentException("Rider/bus name is required.");
        if (string.IsNullOrWhiteSpace(riderOrBusPhone))
            throw new ArgumentException("Rider/bus phone is required.");
        if (string.IsNullOrWhiteSpace(handoffPhotoUrl))
            throw new ArgumentException("Handoff photo is mandatory for returns.");

        RiderOrBusName = riderOrBusName.Trim();
        RiderOrBusPhone = riderOrBusPhone.Trim();
        PickupStationName = pickupStationName?.Trim();
        ReturnPin = returnPin;
        HandoffPhotoUrl = handoffPhotoUrl;
        HandoffPhotoTakenAt = handoffPhotoTakenAt;
        WarningDisplayed = warningDisplayed;
        if (warningDisplayed)
            WarningDisplayedAt = DateTime.UtcNow;
        Status = ReturnStatus.ReturnDispatchSubmitted;
        DispatchedAt = DateTime.UtcNow;
        UpdatedAt = DateTime.UtcNow;
    }

    /// <summary>
    /// Seller confirms receipt of the returned item by entering the return PIN.
    /// Moves status from ReturnDispatchSubmitted to ReturnReceiptConfirmed.
    /// This is what finalizes the refund.
    /// </summary>
    public void ConfirmReturnReceipt(string enteredPin)
    {
        if (Status != ReturnStatus.ReturnDispatchSubmitted)
            throw new InvalidOperationException($"Cannot confirm return receipt: return is in {Status} status.");

        if (string.IsNullOrEmpty(ReturnPin) || ReturnPin != enteredPin)
            throw new InvalidOperationException("Invalid return PIN.");

        Status = ReturnStatus.ReturnReceiptConfirmed;
        ConfirmedAt = DateTime.UtcNow;
        UpdatedAt = DateTime.UtcNow;
    }

    /// <summary>
    /// Seller disputes the condition of the returned item.
    /// Re-opens into a secondary review (leveraging existing dispute sub-state machine).
    /// </summary>
    public void DisputeReturnCondition()
    {
        if (Status != ReturnStatus.ReturnDispatchSubmitted && Status != ReturnStatus.ReturnReceiptConfirmed)
            throw new InvalidOperationException($"Cannot dispute return condition: return is in {Status} status.");

        SellerDisputedCondition = true;
        UpdatedAt = DateTime.UtcNow;
    }

    /// <summary>
    /// Marks return as overdue (triggered by background job when return deadline passes
    /// and buyer hasn't submitted dispatch).
    /// </summary>
    public void MarkOverdue()
    {
        if (Status != ReturnStatus.ReturnRequired)
            throw new InvalidOperationException($"Cannot mark overdue: return is in {Status} status.");

        Status = ReturnStatus.ReturnOverdue;
        UpdatedAt = DateTime.UtcNow;
    }

    /// <summary>
    /// Escalates the overdue return for manual admin review.
    /// </summary>
    public void Escalate()
    {
        Status = ReturnStatus.ReturnEscalated;
        UpdatedAt = DateTime.UtcNow;
    }
}

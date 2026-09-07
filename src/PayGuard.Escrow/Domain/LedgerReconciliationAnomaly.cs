namespace PayGuard.Escrow.Domain;

/// <summary>
/// A reconciliation anomaly / operational flag (spec §3.1/§10). Written when the system
/// detects something the internal ledger disagrees with the payment provider about, or a
/// payment operation permanently failed and needs human review.
///
/// Rules (spec §15): amount mismatches are NEVER auto-corrected — they are flagged here and
/// left for a human to resolve. Rows are appended by background/reconciliation services and
/// only marked <see cref="Resolved"/> by an operator after investigation.
/// </summary>
public class LedgerReconciliationAnomaly
{
    /// <summary>Unique anomaly id.</summary>
    public Guid Id { get; private set; } = Guid.NewGuid();

    /// <summary>The escrow (transaction) the anomaly relates to, when applicable.</summary>
    public Guid? TransactionId { get; private set; }

    /// <summary>Dispute the anomaly relates to, when applicable.</summary>
    public Guid? DisputeId { get; private set; }

    /// <summary>Machine-readable category: AMOUNT_MISMATCH, UNKNOWN_PROVIDER_REF, DOUBLE_CAPTURE_ATTEMPT, PAYMENT_OP_PERMANENTLY_FAILED, ...</summary>
    public string AnomalyType { get; private set; }

    /// <summary>Free-form JSON details for investigation.</summary>
    public string Details { get; private set; }

    /// <summary>True once an operator has acknowledged/closed the anomaly.</summary>
    public bool Resolved { get; private set; }

    /// <summary>When the anomaly was detected.</summary>
    public DateTimeOffset DetectedAt { get; private set; } = DateTimeOffset.UtcNow;

    private LedgerReconciliationAnomaly()
    {
        AnomalyType = string.Empty;
        Details = string.Empty;
    }

    /// <summary>
    /// Creates a new open anomaly.
    /// </summary>
    public LedgerReconciliationAnomaly(
        string anomalyType,
        string details,
        Guid? transactionId = null,
        Guid? disputeId = null)
    {
        AnomalyType = string.IsNullOrWhiteSpace(anomalyType)
            ? throw new ArgumentException("Anomaly type is required", nameof(anomalyType))
            : anomalyType;
        Details = details;
        TransactionId = transactionId;
        DisputeId = disputeId;
        Resolved = false;
    }

    /// <summary>Marks the anomaly as resolved (operator action).</summary>
    public void MarkResolved()
    {
        Resolved = true;
    }
}

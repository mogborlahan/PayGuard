namespace PayGuard.Escrow.Domain;

/// <summary>
/// Represents a split payment instruction on an escrow transaction.
/// Enables multi-party release (royalty splits) where a single escrow
/// payout is distributed among multiple beneficiaries.
/// 
/// A transaction can have multiple SplitInstructions; the primary seller
/// receives whatever is left after all splits are paid. The sum of all
/// split percentages must not exceed 100%.
/// 
/// SplitInstructions are set by the seller or admin before release and
/// are immutable once the transaction is marked as PayoutInitiated.
/// </summary>
public class SplitInstruction
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid TransactionId { get; private set; }
    public Guid BeneficiaryId { get; private set; }
    public decimal Percentage { get; private set; }
    public decimal Amount { get; private set; }
    public string? Label { get; private set; }
    public string Status { get; private set; } = "Pending"; // Pending, Processed, Failed
    public DateTime CreatedAt { get; private set; } = DateTime.UtcNow;
    public DateTime? ProcessedAt { get; private set; }

    // Navigation
    public Transaction Transaction { get; private set; } = null!;

    private SplitInstruction() { }

    public SplitInstruction(
        Guid transactionId,
        Guid beneficiaryId,
        decimal percentage,
        string? label = null)
    {
        Id = Guid.NewGuid();
        TransactionId = transactionId;
        BeneficiaryId = beneficiaryId;
        Percentage = percentage;
        Label = label;
        Status = "Pending";
        CreatedAt = DateTime.UtcNow;
    }

    /// <summary>
    /// Calculates and sets the payout amount based on the total transaction amount.
    /// Called during release processing before initiating settlement.
    /// </summary>
    public void CalculateAmount(decimal totalTransactionAmount)
    {
        Amount = Math.Round(totalTransactionAmount * (Percentage / 100m), 2);
    }

    /// <summary>
    /// Marks this instruction as processed (settlement initiated).
    /// </summary>
    public void MarkProcessed()
    {
        Status = "Processed";
        ProcessedAt = DateTime.UtcNow;
    }

    /// <summary>
    /// Marks this instruction as failed (settlement failed).
    /// </summary>
    public void MarkFailed()
    {
        Status = "Failed";
    }
}

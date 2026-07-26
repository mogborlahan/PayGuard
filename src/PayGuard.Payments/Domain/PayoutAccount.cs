using PayGuard.Shared.Abstractions;

namespace PayGuard.Payments.Domain;

/// <summary>
/// Represents a verified payout bank account for a user.
/// Linked to a Paystack Transfer Recipient for direct bank transfers.
/// A user may have multiple payout accounts but only one active at a time.
/// Append-only: deactivated accounts are never deleted.
/// </summary>
public class PayoutAccount : BaseEntity
{
    public Guid UserId { get; private set; }
    public string BankName { get; private set; }
    public string BankCode { get; private set; }
    public string AccountNumber { get; private set; }
    public string AccountName { get; private set; }

    /// <summary>Paystack Transfer Recipient code (e.g., RCP_abc123). Null until verified with Paystack.</summary>
    public string? RecipientCode { get; private set; }

    /// <summary>Whether this is the user's currently active payout account.</summary>
    public bool IsActive { get; private set; }

    /// <summary>When this account was verified/activated.</summary>
    public DateTime? VerifiedAt { get; private set; }

    /// <summary>When this account was deactivated (if applicable).</summary>
    public DateTime? DeactivatedAt { get; private set; }

    private PayoutAccount()
    {
        BankName = string.Empty;
        BankCode = string.Empty;
        AccountNumber = string.Empty;
        AccountName = string.Empty;
    }

    public PayoutAccount(
        Guid userId,
        string bankName,
        string bankCode,
        string accountNumber,
        string accountName,
        string? recipientCode = null)
    {
        UserId = userId;
        BankName = bankName;
        BankCode = bankCode;
        AccountNumber = accountNumber;
        AccountName = accountName;
        RecipientCode = recipientCode;
        IsActive = recipientCode is not null;
        VerifiedAt = recipientCode is not null ? DateTime.UtcNow : null;
    }

    /// <summary>
    /// Sets the Paystack Recipient Code after successful creation via Paystack Transfer API.
    /// Activates the account.
    /// </summary>
    public void SetRecipientCode(string recipientCode)
    {
        RecipientCode = recipientCode;
        IsActive = true;
        VerifiedAt = DateTime.UtcNow;
        UpdatedAt = DateTime.UtcNow;
    }

    /// <summary>Deactivates this payout account (soft-delete for audit trail).</summary>
    public void Deactivate()
    {
        IsActive = false;
        DeactivatedAt = DateTime.UtcNow;
        UpdatedAt = DateTime.UtcNow;
    }
}

using PayGuard.Shared.Abstractions;

namespace PayGuard.Payments.Domain;

/// <summary>
/// Represents a Paystack dedicated virtual account assigned to a user for
/// receiving payments directly into their assigned bank account.
/// Users can fund escrow transactions by transferring money to this account.
/// </summary>
public class VirtualAccount : BaseEntity, IAggregateRoot
{
    /// <summary>The PayGuard user this virtual account belongs to.</summary>
    public Guid UserId { get; private set; }

    /// <summary>Paystack customer code (e.g., CUS_xxxxxxxxxxxx). Used to reference the customer in subsequent API calls.</summary>
    public string CustomerCode { get; private set; }

    /// <summary>The dedicated NUBAN account number assigned by Paystack (e.g., 9912345678).</summary>
    public string AccountNumber { get; private set; }

    /// <summary>The name on the account (typically the user's full name in upper case).</summary>
    public string AccountName { get; private set; }

    /// <summary>The bank name (e.g., Wema Bank, Titan Trust Bank).</summary>
    public string BankName { get; private set; }

    /// <summary>Bank slug for reference (e.g., wema-bank, titan-trust-bank).</summary>
    public string BankSlug { get; private set; }

    /// <summary>The Paystack dedicated_account ID for deactivation.</summary>
    public int PaystackDedicatedAccountId { get; private set; }

    /// <summary>Whether this virtual account is currently active and can receive payments.</summary>
    public bool IsActive { get; private set; }

    /// <summary>When the account was assigned.</summary>
    public DateTime AssignedAt { get; private set; }

    /// <summary>When the account was deactivated, if ever.</summary>
    public DateTime? DeactivatedAt { get; private set; }

    private VirtualAccount()
    {
        CustomerCode = string.Empty;
        AccountNumber = string.Empty;
        AccountName = string.Empty;
        BankName = string.Empty;
        BankSlug = string.Empty;
    }

    public VirtualAccount(
        Guid userId,
        string customerCode,
        string accountNumber,
        string accountName,
        string bankName,
        string bankSlug,
        int paystackDedicatedAccountId)
    {
        UserId = userId;
        CustomerCode = customerCode ?? throw new ArgumentNullException(nameof(customerCode));
        AccountNumber = accountNumber ?? throw new ArgumentNullException(nameof(accountNumber));
        AccountName = accountName ?? throw new ArgumentNullException(nameof(accountName));
        BankName = bankName ?? throw new ArgumentNullException(nameof(bankName));
        BankSlug = bankSlug ?? throw new ArgumentNullException(nameof(bankSlug));
        PaystackDedicatedAccountId = paystackDedicatedAccountId;
        IsActive = true;
        AssignedAt = DateTime.UtcNow;
    }

    /// <summary>
    /// Deactivates this virtual account. Call this when the user requests
    /// a new assignment or when an admin needs to reassign the account.
    /// </summary>
    public void Deactivate()
    {
        IsActive = false;
        DeactivatedAt = DateTime.UtcNow;
        UpdatedAt = DateTime.UtcNow;
    }
}

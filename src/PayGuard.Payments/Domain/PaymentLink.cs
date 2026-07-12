using System.Security.Cryptography;
using System.Text;
using PayGuard.Shared.Abstractions;

namespace PayGuard.Payments.Domain;

public class PaymentLink : BaseEntity
{
    public Guid SellerUserId { get; private set; }
    public string Description { get; private set; }
    public string DetailedDescription { get; private set; }
    public string Category { get; private set; }
    public int InspectionWindowHours { get; private set; }
    public int Quantity { get; private set; }
    public decimal UnitPrice { get; private set; }
    public decimal TotalPrice { get; private set; }
    public string Currency { get; private set; }
    public PaymentLinkStatus Status { get; private set; }
    public string Token { get; private set; }
    public int ViewCount { get; private set; }
    public DateTime ExpiresAt { get; private set; }
    public Guid? BuyerUserId { get; private set; }
    public Guid? TransactionId { get; private set; }
    public DateTime? PaidAt { get; private set; }

    private PaymentLink()
    {
        Description = string.Empty;
        DetailedDescription = string.Empty;
        Category = "Other";
        Currency = "NGN";
        Token = string.Empty;
    }

    public PaymentLink(
        Guid sellerUserId,
        string description,
        string detailedDescription,
        string category,
        int quantity,
        decimal unitPrice,
        string currency,
        DateTime expiresAt,
        int inspectionWindowHours = 48)
    {
        SellerUserId = sellerUserId;
        Description = description;
        DetailedDescription = detailedDescription;
        Category = ValidateCategory(category);
        Quantity = quantity;
        UnitPrice = unitPrice;
        InspectionWindowHours = Math.Clamp(inspectionWindowHours, 1, 720); // 1h – 30 days
        Currency = currency.ToUpperInvariant();
        var escrowAmount = unitPrice * quantity;
        TotalPrice = escrowAmount * 1.01m; // 1% buyer fee included
        Status = PaymentLinkStatus.Active;
        Token = GenerateToken();
        ViewCount = 0;
        ExpiresAt = expiresAt;
    }

    /// <summary>The actual escrow amount (excludes the 1% buyer fee).</summary>
    public decimal EscrowAmount => UnitPrice * Quantity;

    /// <summary>The 1% buyer fee added to the displayed total.</summary>
    public decimal BuyerFee => EscrowAmount * 0.01m;

    /// <summary>The seller's payout after 1% seller fee deduction at release.</summary>
    public decimal SellerPayout => EscrowAmount * 0.99m;

    /// <summary>The 1% seller fee deducted at release.</summary>
    public decimal SellerFee => EscrowAmount * 0.01m;

    /// <summary>Total platform revenue from this payment link (buyer fee + seller fee).</summary>
    public decimal TotalFee => BuyerFee + SellerFee;

    public void RecordView()
    {
        ViewCount++;
        UpdatedAt = DateTime.UtcNow;
    }

    public void MarkRedeemed(Guid buyerUserId, Guid transactionId)
    {
        BuyerUserId = buyerUserId;
        TransactionId = transactionId;
        Status = PaymentLinkStatus.Used;
        UpdatedAt = DateTime.UtcNow;
    }

    public void MarkPaid()
    {
        PaidAt = DateTime.UtcNow;
        UpdatedAt = DateTime.UtcNow;
    }

    public void Cancel()
    {
        Status = PaymentLinkStatus.Cancelled;
        UpdatedAt = DateTime.UtcNow;
    }

    public void MarkExpired()
    {
        Status = PaymentLinkStatus.Expired;
        UpdatedAt = DateTime.UtcNow;
    }

    public void ExtendExpiry(TimeSpan extension)
    {
        ExpiresAt = ExpiresAt.Add(extension);
        UpdatedAt = DateTime.UtcNow;
    }

    public bool IsExpired => DateTime.UtcNow > ExpiresAt && Status == PaymentLinkStatus.Active;

    public bool IsRedeemable => Status == PaymentLinkStatus.Active && !IsExpired;

    public bool ValidateToken(string token)
    {
        if (string.IsNullOrEmpty(token)) return false;
        return CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(Token),
            Encoding.UTF8.GetBytes(token));
    }

    private static string ValidateCategory(string category)
    {
        var validCategories = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Electronics", "Fashion", "Services", "Vehicles",
            "RealEstate", "Collectibles", "Art", "Food",
            "Health", "Sports", "Books", "Music", "Toys",
            "Home", "Office", "Other"
        };

        return validCategories.Contains(category) ? category : "Other";
    }

    /// <summary>Valid category options for the contract creator.</summary>
    public static readonly IReadOnlyList<string> ValidCategories =
    [
        "Electronics", "Fashion", "Services", "Vehicles",
        "RealEstate", "Collectibles", "Art", "Food",
        "Health", "Sports", "Books", "Music", "Toys",
        "Home", "Office", "Other"
    ];

    private static string GenerateToken()
    {
        var key = new byte[32];
        RandomNumberGenerator.Fill(key);
        return Convert.ToHexString(key).ToLowerInvariant();
    }
}

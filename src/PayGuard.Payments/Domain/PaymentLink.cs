using System.ComponentModel.DataAnnotations.Schema;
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

    // ── Delivery Fee (exempt from platform fee) ────────────────────
    /// <summary>
    /// Optional shipping/delivery fee charged to the buyer.
    /// This amount is NOT subject to the platform fee — the seller keeps 100%.
    /// </summary>
    public decimal DeliveryFee { get; private set; }

    // ── Fee rates (snapshotted at link creation from the config registry) ──
    /// <summary>
    /// Buyer platform fee in basis points (bps), snapshotted from the
    /// BUYER_FEE_BPS config registry key at link creation. Defaults to 100 (= 1%).
    /// The snapshot guarantees the fee quoted to the buyer at creation is the
    /// fee charged even if the registry rate changes later.
    /// </summary>
    public int BuyerFeeBps { get; private set; }

    /// <summary>
    /// Seller platform fee in basis points (bps), snapshotted from the
    /// SELLER_FEE_BPS config registry key at link creation. Defaults to 100 (= 1%).
    /// </summary>
    public int SellerFeeBps { get; private set; }

    // ── Buyer Lock (§2) ─────────────────────────────────────────────
    /// <summary>
    /// The buyer's internal account ID, locked at link creation time.
    /// Set when the seller creates the link with a resolved buyer public ID.
    /// </summary>
    public Guid? LockedBuyerId { get; private set; }

    /// <summary>Product image URLs (data URLs or hosted URLs).</summary>
    [NotMapped]
    public IReadOnlyList<string> ImageUrls { get; private set; } = [];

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
        int inspectionWindowHours = 48,
        IReadOnlyList<string>? imageUrls = null,
        Guid? lockedBuyerId = null,
        string? preGeneratedToken = null,
        decimal deliveryFee = 0,
        int buyerFeeBps = 100,
        int sellerFeeBps = 100)
    {
        SellerUserId = sellerUserId;
        Description = description;
        DetailedDescription = detailedDescription;
        Category = ValidateCategory(category);
        Quantity = quantity;
        UnitPrice = unitPrice;
        DeliveryFee = Math.Max(deliveryFee, 0);
        BuyerFeeBps = Math.Clamp(buyerFeeBps, 0, 10000); // 0% – 100%
        SellerFeeBps = Math.Clamp(sellerFeeBps, 0, 10000);
        InspectionWindowHours = Math.Clamp(inspectionWindowHours, 1, 720); // 1h – 30 days
        Currency = currency.ToUpperInvariant();
        var escrowAmount = unitPrice * quantity;
        TotalPrice = escrowAmount * (1m + BuyerFeeBps / 10000m) + DeliveryFee; // buyer fee + delivery fee (not charged fee)
        Status = PaymentLinkStatus.Active;
        // If a pre-generated HMAC token is provided (embedding buyer+seller IDs), use it;
        // otherwise fall back to a random token.
        Token = preGeneratedToken ?? GenerateToken();
        ViewCount = 0;
        ExpiresAt = expiresAt;
        ImageUrls = imageUrls?.ToList().AsReadOnly() ?? [];
        LockedBuyerId = lockedBuyerId; // Lock buyer at creation (§2.1 step 4)
    }

    /// <summary>The actual escrow amount (excludes the buyer fee).</summary>
    public decimal EscrowAmount => UnitPrice * Quantity;

    /// <summary>The buyer fee added to the displayed total, from the snapshotted rate.</summary>
    public decimal BuyerFee => EscrowAmount * (BuyerFeeBps / 10000m);

    /// <summary>The seller's payout after seller fee deduction at release, including full delivery fee.</summary>
    public decimal SellerPayout => (EscrowAmount * (1m - SellerFeeBps / 10000m)) + DeliveryFee;

    /// <summary>The seller fee deducted at release (only on escrow amount, not delivery fee), from the snapshotted rate.</summary>
    public decimal SellerFee => EscrowAmount * (SellerFeeBps / 10000m);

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

    /// <summary>
    /// Generates an HMAC-SHA256 token that cryptographically binds the buyer ID
    /// and seller ID to a signing key. This makes the token a verifiable
    /// "contract credential" — only the intended buyer can use it, and tampering
    /// with any embedded ID invalidates the signature.
    /// The token embeds both party IDs; access-time buyer matching is enforced
    /// via DB lookup of the locked buyer (see /pay/{token}).
    ///
    /// Uniqueness: a random nonce is folded into the signed payload so that
    /// every link gets a DISTINCT token even when the same seller creates
    /// multiple links for the same buyer (the Token column is a unique index;
    /// a deterministic HMAC over just (buyerId, sellerId) would collide on the
    /// second link and fail with a 500 duplicate-key error).
    /// </summary>
    public static string GenerateHmacToken(
        Guid buyerId, Guid sellerId, string signingKey, string? nonce = null)
    {
        nonce ??= Guid.NewGuid().ToString("N");
        var data = $"{buyerId:N}:{sellerId:N}:{nonce}";
        var keyBytes = Encoding.UTF8.GetBytes(signingKey);
        var dataBytes = Encoding.UTF8.GetBytes(data);
        var hash = HMACSHA256.HashData(keyBytes, dataBytes);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static string GenerateToken()
    {
        var key = new byte[32];
        RandomNumberGenerator.Fill(key);
        return Convert.ToHexString(key).ToLowerInvariant();
    }
}

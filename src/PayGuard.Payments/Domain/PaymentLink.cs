using System.ComponentModel.DataAnnotations.Schema;
using System.Security.Cryptography;
using System.Text;
using PayGuard.Shared.Abstractions;

namespace PayGuard.Payments.Domain;

/// <summary>
/// An escrow link ("payment link" for product continuity). Models the hardened
/// EscrowID_Hardening spec §5: each link is explicitly DIRECTED (identity-matched
/// intended buyer) or OPEN (atomic first-valid-claim), carries a hashed redemption
/// credential for constant-time lookup, and records the creator's authorization
/// version so credential rotation can invalidate outstanding stale links (§7, §30).
/// </summary>
public class PaymentLink : BaseEntity
{
    public Guid SellerUserId { get; private set; }

    /// <summary>The user who created the link — always the seller/escrow creator.</summary>
    public Guid CreatorUserId => SellerUserId;
    public string Description { get; private set; }
    public string DetailedDescription { get; private set; }
    public string Category { get; private set; }
    public int InspectionWindowHours { get; private set; }
    public int Quantity { get; private set; }
    public decimal UnitPrice { get; private set; }
    public decimal TotalPrice { get; private set; }
    public string Currency { get; private set; }
    public PaymentLinkStatus Status { get; private set; }
    /// <summary>
    /// The raw redemption credential. R-7 decision (roadmap §9 F-2): retaining the
    /// raw token in the DB is a DOCUMENTED §6.2 deviation — it is required to
    /// re-render the owner's share URL. It is never logged (§29) and redemption
    /// authenticates exclusively via <see cref="TokenHash"/>.
    /// </summary>
    public string Token { get; private set; }
    public int ViewCount { get; private set; }
    public DateTime ExpiresAt { get; private set; }

    /// <summary>The buyer who redeemed/claimed the link (directed: the intended buyer
    /// after redemption; open: the first valid claimant, set atomically).</summary>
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
    /// </summary>
    public int BuyerFeeBps { get; private set; }

    /// <summary>
    /// Seller platform fee in basis points (bps), snapshotted from the
    /// SELLER_FEE_BPS config registry key at link creation. Defaults to 100 (= 1%).
    /// </summary>
    public int SellerFeeBps { get; private set; }

    // ── Link type & binding (EscrowID_Hardening §5.2/§5.3) ─────────────
    /// <summary>
    /// Explicit link classification: DIRECTED (identity-match redemption against
    /// <see cref="LockedBuyerId"/>) or OPEN (atomic first-valid-claim). Never implicit.
    /// </summary>
    public EscrowLinkType LinkType { get; private set; }

    /// <summary>
    /// The intended buyer's internal account ID — REQUIRED and set at creation for
    /// DIRECTED links, and null for OPEN links until a claimant redeems them
    /// (equivalent to the spec's intendedBuyerId).
    /// </summary>
    public Guid? LockedBuyerId { get; private set; }

    /// <summary>
    /// SHA-256 (hex) of the redemption credential. Redemption resolves the link by
    /// hashing the presented token and querying this unique index — a constant-time
    /// lookup that never byte-compares raw secrets (spec §6.2).
    /// </summary>
    public string TokenHash { get; private set; }

    /// <summary>
    /// The creator's credentialVersion at creation time. Credential rotation
    /// invalidates outstanding links minted under older versions (spec §7.2, §23).
    /// </summary>
    public int AuthorizationVersion { get; private set; }

    // ── Reputation sponsorship (EscrowID_Hardening §17–§19, roadmap D-3/D-4) ──
    /// <summary>
    /// The trusted user whose reputation backs this link ("Reputation Sponsor").
    /// Null for unsupported links. Set at creation only. When the delegating
    /// sponsor revokes the delegation, outstanding (un-redeemed) links created
    /// under it are invalidated (roadmap D-4 disposition).
    /// </summary>
    public Guid? SponsorUserId { get; private set; }

    /// <summary>
    /// The delegation that authorized the link's creation (§18/§19). Immutable
    /// anchor for the authorization chain; the revocation cascade keys on it.
    /// </summary>
    public Guid? DelegationId { get; private set; }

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
        TokenHash = string.Empty;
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
        int sellerFeeBps = 100,
        EscrowLinkType linkType = EscrowLinkType.Directed,
        int authorizationVersion = 1,
        Guid? sponsorUserId = null,
        Guid? delegationId = null)
    {
        if (linkType == EscrowLinkType.Open && lockedBuyerId.HasValue)
            throw new ArgumentException("An OPEN escrow link cannot be created with a locked buyer", nameof(lockedBuyerId));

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
        LinkType = linkType;
        LockedBuyerId = linkType == EscrowLinkType.Directed ? lockedBuyerId : null;
        AuthorizationVersion = Math.Max(authorizationVersion, 1);

        // Reputation sponsorship (§17–§19, roadmap D-3/D-4): stamped once, at creation,
        // from the validated delegation. Creation-only — a later revocation never
        // mutates redeemed/paid links (§14 historical validity); it only invalidates
        // outstanding ACTIVE ones via the revocation cascade (D-4).
        SponsorUserId = sponsorUserId;
        DelegationId = delegationId;

        // The redemption credential is a CSPRNG value of >= 256 bits (spec §6.1) —
        // never derived from user IDs, escrow identities, or any predictable input.
        // A pre-generated token is honored for test/seed callers only.
        Token = preGeneratedToken ?? GenerateToken();
        TokenHash = ComputeTokenHash(Token);

        ViewCount = 0;
        ExpiresAt = expiresAt;
        ImageUrls = imageUrls?.ToList().AsReadOnly() ?? [];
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
        EnsureCanTransition(PaymentLinkStatus.Used);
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
        // Idempotent: re-cancel is a no-op, not an error.
        if (Status == PaymentLinkStatus.Cancelled)
            return;
        EnsureCanTransition(PaymentLinkStatus.Cancelled);
        Status = PaymentLinkStatus.Cancelled;
        UpdatedAt = DateTime.UtcNow;
    }

    /// <summary>
    /// Revokes an outstanding (Active) link because the creator rotated their
    /// authorization credentials (spec §30). Terminal states are untouched.
    /// </summary>
    public void Revoke()
    {
        if (Status != PaymentLinkStatus.Active)
            return;
        Status = PaymentLinkStatus.Revoked;
        UpdatedAt = DateTime.UtcNow;
    }

    public void MarkExpired()
    {
        EnsureCanTransition(PaymentLinkStatus.Expired);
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

    // ── State machine (EscrowID_Hardening spec §21) ─────────────────────

    /// <summary>
    /// Allowed link-status transitions (spec §21 — transitions MUST be validated).
    /// Redeemed (Used), Expired and Revoked links can never return to Active, so a
    /// spent credential can never be resurrected; Used links may only be cancelled
    /// (when their escrow transaction is cancelled — CancelLinkByTransactionAsync).
    /// Cancelling is idempotent and tolerated from Expired/Revoked (cleanup of dead
    /// links must not throw), but a PAID link can never be cancelled.
    /// </summary>
    private static readonly IReadOnlyDictionary<PaymentLinkStatus, PaymentLinkStatus[]> AllowedTransitions =
        new Dictionary<PaymentLinkStatus, PaymentLinkStatus[]>
        {
            [PaymentLinkStatus.Active] =
                [PaymentLinkStatus.Used, PaymentLinkStatus.Expired, PaymentLinkStatus.Cancelled, PaymentLinkStatus.Revoked],
            [PaymentLinkStatus.Used] = [PaymentLinkStatus.Cancelled],
            [PaymentLinkStatus.Expired] = [PaymentLinkStatus.Cancelled],
            [PaymentLinkStatus.Cancelled] = [],            [PaymentLinkStatus.Revoked] = [PaymentLinkStatus.Cancelled],
        };

    /// <summary>
    /// Throws unless the current status may legally transition to <paramref name="target"/>
    /// (spec §21 — illegal transitions are programming errors and are unrepresentable).
    /// </summary>
    private void EnsureCanTransition(PaymentLinkStatus target,
        [System.Runtime.CompilerServices.CallerMemberName] string operation = "")
    {
        if (!AllowedTransitions.TryGetValue(Status, out var allowed) || !allowed.Contains(target))
            throw new InvalidOperationException(
                $"Illegal payment-link state transition {Status} -> {target} via {operation} " +
                "(spec §21): spent/expired links cannot be resurrected and self-transitions are rejected.");
    }

    /// <summary>
    /// True when the link was minted under a credential/authorization version older
    /// than the creator's current version — such a link MUST not be redeemable for
    /// NEW operations (spec §7.2/§23). Already redeemed or paid links are historical
    /// records and remain valid (spec §7.4).
    /// </summary>
    public bool IsStaleForVersion(int creatorCurrentVersion) =>
        Status == PaymentLinkStatus.Active && TransactionId is null && PaidAt is null &&
        AuthorizationVersion < creatorCurrentVersion;

    /// <summary>
    /// True when the link is a DIRECTED link intended for the given authenticated user.
    /// OPEN links are never "intended" for a specific user — they are claimed.
    /// </summary>
    public bool IsIntendedFor(Guid userId) =>
        LinkType == EscrowLinkType.Directed && LockedBuyerId == userId;

    /// <summary>
    /// Constant-time comparison helper retained for defensive checks that receive a
    /// raw token (e.g., legacy call sites). The canonical redemption path never
    /// byte-compares secrets — it hashes the presented token and resolves the link by
    /// the unique TokenHash index (spec §6.2).
    /// </summary>
    public bool ValidateToken(string token)
    {
        if (string.IsNullOrEmpty(token)) return false;
        var presentedHash = ComputeTokenHash(token);
        return CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(TokenHash),
            Encoding.UTF8.GetBytes(presentedHash));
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
    /// SHA-256 hex digest of the redemption credential (spec §6.2). Lookups by
    /// TokenHash are constant-time by construction (hash-then-index), leaking no
    /// timing information proportional to partial secret matches.
    /// </summary>
    public static string ComputeTokenHash(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();

    private static string GenerateToken()
    {
        // 32 random bytes = 256 bits of entropy (spec §6.1: >= 128 bits required).
        var key = new byte[32];
        RandomNumberGenerator.Fill(key);
        return Convert.ToHexString(key).ToLowerInvariant();
    }
}

using PayGuard.Payments.Domain;

namespace PayGuard.Payments.Application;

public record CreatePaymentLinkCommand(
    Guid SellerUserId,
    string Description,
    string DetailedDescription,
    string Category,
    int Quantity,
    decimal UnitPrice,
    string Currency,
    DateTime? ExpiresAt,
    int InspectionWindowHours = 48,
    IReadOnlyList<string>? ImageUrls = null,
    decimal DeliveryFee = 0)
{
    /// <summary>
    /// The intended buyer's internal account ID for DIRECTED links, resolved from
    /// the seller-provided public Escrow ID. Required for Directed; must be null for
    /// Open links (spec §5.3).
    /// </summary>
    public Guid? LockedBuyerId { get; init; }

    /// <summary>
    /// Explicit link classification (spec §5.3): Directed (identity-matched
    /// redemption) or Open (first-valid-claim). Never implicit.
    /// </summary>
    public EscrowLinkType LinkType { get; init; } = EscrowLinkType.Directed;

    /// <summary>
    /// The creator's credentialVersion at creation (spec §7.2). Rotation invalidates
    /// outstanding links minted under older versions.
    /// </summary>
    public int AuthorizationVersion { get; init; } = 1;

    /// <summary>
    /// Reputation sponsorship (spec §17–§19, roadmap D-3/D-4): the trusted user whose
    /// reputation backs this link + the delegation that authorized its creation.
    /// Stamped from the validated §18 chain; null for unsupported links.
    /// </summary>
    public Guid? SponsorUserId { get; init; }

    /// <summary>See <see cref="SponsorUserId"/> — the authorization-chain anchor.</summary>
    public Guid? DelegationId { get; init; }
}

public record PaymentLinkResult(
    Guid Id,
    Guid SellerUserId,
    string Description,
    string DetailedDescription,
    string Category,
    int InspectionWindowHours,
    int Quantity,
    decimal UnitPrice,
    decimal EscrowAmount,
    decimal BuyerFee,
    decimal TotalPrice,
    decimal SellerFee,
    decimal SellerPayout,
    decimal TotalFee,
    string Currency,
    string Status,
    string ShareUrl,
    int ViewCount,
    DateTime CreatedAt,
    DateTime ExpiresAt,
    Guid? BuyerUserId,
    Guid? TransactionId,
    DateTime? PaidAt,
    // Seller info enriched by controller
    string? SellerName = null,
    string? SellerUsername = null,
    string? SellerPhone = null,
    decimal? SellerTrustScore = null,
    // Product images (data URLs or URLs)
    IReadOnlyList<string>? ImageUrls = null,
    // Delivery fee (exempt from 1% platform fee)
    decimal DeliveryFee = 0,
    // Seller platform fee in basis points (100 = 1%)
    int SellerFeeBps = 100,
    // Explicit link classification: "Directed" | "Open" (spec §5.3)
    string LinkType = "Directed",
    // Creator's credentialVersion at creation (spec §7.2)
    int AuthorizationVersion = 1,
    // Reputation sponsorship (spec §17, roadmap D-3)
    Guid? SponsorUserId = null,
    Guid? DelegationId = null,
    // §27.11/T-1: user-facing anti-phishing guidance returned on directed-link
    // creation ("send only to the intended buyer"). Null for open links.
    string? CreationNotice = null,
    // §27.11/T-1: wrong-recipient access attempts on this directed link (audited
    // LinkAccessAttempt rows). Seller-visible only — never surfaced to buyers.
    int MismatchAttemptCount = 0);

public record PaymentLinkAnalyticsResult(
    int TotalLinks,
    int ActiveLinks,
    int UsedLinks,
    int ExpiredLinks,
    int TotalViews,
    int TotalConversions,
    double ConversionRate,
    decimal TotalVolume,
    decimal TotalFees);

public record PaymentLinkListItemResult(
    Guid Id,
    string Description,
    string Category,
    decimal TotalPrice,
    decimal EscrowAmount,
    string Currency,
    string Status,
    int ViewCount,
    DateTime CreatedAt,
    DateTime ExpiresAt,
    Guid? TransactionId,
    DateTime? PaidAt,
    string ShareUrl,
    decimal DeliveryFee = 0,
    string LinkType = "Directed",
    int AuthorizationVersion = 1,
    // §27.11/T-1: wrong-recipient access attempts on this DIRECTED link, enriched
    // for the seller's list view (audited LinkAccessAttempt rows). Seller-only.
    int MismatchAttemptCount = 0);

/// <summary>
/// Fee preview — computed breakdown shown to the seller before generating a link.
/// </summary>
public record FeePreviewResult(
    decimal EscrowAmount,
    decimal BuyerFee,
    decimal TotalPrice,
    decimal SellerFee,
    decimal SellerPayout,
    decimal TotalFee,
    string Currency,
    decimal DeliveryFee = 0,
    decimal SellerPayoutAfterDelivery = 0);

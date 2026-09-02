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
    /// The buyer's internal account ID, locked at link creation time (§2).
    /// Resolved from the seller-provided public buyer ID.
    /// </summary>
    public Guid? LockedBuyerId { get; init; }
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
    int SellerFeeBps = 100);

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
    decimal DeliveryFee = 0);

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

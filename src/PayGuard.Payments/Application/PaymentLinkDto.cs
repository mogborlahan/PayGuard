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
    int InspectionWindowHours = 48);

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
    DateTime? PaidAt);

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
    string Currency,
    string Status,
    int ViewCount,
    DateTime CreatedAt,
    DateTime ExpiresAt,
    Guid? TransactionId,
    DateTime? PaidAt,
    string ShareUrl);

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
    string Currency);

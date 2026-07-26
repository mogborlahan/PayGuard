namespace PayGuard.Maui.Models;

// Escrow / Transaction DTOs
public record TransactionResult(
    Guid Id, string Reference, string Status, decimal Amount,
    string Currency, string Description, int? TimelineDays, DateTime CreatedAt,
    DateTime? FundedAt, DateTime? DeliveredAt, DateTime? ReleasedAt);

public record TransactionDetailResult(
    Guid Id, string Reference, string Status, decimal Amount,
    string Currency, string Description, int TimelineDays,
    Guid BuyerId, Guid SellerId, DateTime CreatedAt,
    DateTime? FundedAt, DateTime? DeliveredAt, DateTime? ReleasedAt,
    DateTime? CancelledAt, DateTime? RefundedAt, Guid? DisputeId,
    IReadOnlyList<EventResult> Events);

public record EventResult(
    Guid Id, string FromStatus, string ToStatus, Guid ActorId,
    string? Reason, DateTime CreatedAt, string? TriggeredBy);

// Wallet DTOs
public record WalletResult(
    Guid Id, decimal Balance, decimal? LockedBalance, decimal? PendingBalance,
    string Currency, string Status, DateTime CreatedAt);

public record WalletTransactionResult(
    Guid Id, string Type, decimal Amount, decimal BalanceBefore,
    decimal BalanceAfter, string Reference, string? Description, DateTime CreatedAt);

// KYC DTOs
public record KycDocumentResult(
    Guid Id, Guid UserId, string DocumentType, string FileUrl,
    string Status, DateTime UploadedAt, Guid? ReviewedBy,
    DateTime? ReviewedAt, string? RejectionReason, string? Notes,
    DateTime? ExpiresAt, DateTime? ExpiredAt, Guid? PreviousVersionId);

// Dispute DTOs
public record DisputeResult(
    Guid Id, Guid TransactionId, string Status, string Reason,
    Guid OpenedBy, DateTime CreatedAt, Guid? ResolvedBy,
    DateTime? ResolvedAt, string? Resolution, string? AdminNotes,
    IReadOnlyList<DisputeEvidenceResult> Evidence,
    IReadOnlyList<DisputeMessageResult> Messages);

public record DisputeEvidenceResult(
    Guid Id, Guid UploadedBy, string FileUrl,
    string? Description, DateTime UploadedAt);

public record DisputeMessageResult(
    Guid Id, Guid SenderId, string Message,
    bool IsAdminMessage, DateTime CreatedAt);

// Notification DTOs
public record NotificationResult(
    Guid Id, string Type, string Channel, string Recipient,
    string Subject, string Body, bool IsSent, DateTime? SentAt,
    bool IsRead, DateTime? ReadAt, DateTime CreatedAt);

// Payment Link DTOs
public record PaymentLinkResult(
    Guid Id, Guid SellerUserId, string Description,
    string DetailedDescription, string Category, int InspectionWindowHours,
    int Quantity, decimal UnitPrice, decimal EscrowAmount, decimal BuyerFee,
    decimal TotalPrice, decimal SellerFee, decimal SellerPayout,
    decimal TotalFee, string Currency, string Status, string ShareUrl,
    int ViewCount, DateTime CreatedAt, DateTime ExpiresAt,
    Guid? BuyerUserId, Guid? TransactionId, DateTime? PaidAt);

public record PaymentLinkAnalyticsResult(
    int TotalLinks, int ActiveLinks, int UsedLinks, int ExpiredLinks,
    int TotalViews, int TotalConversions, double ConversionRate,
    decimal TotalVolume, decimal TotalFees);

public record PaymentLinkListItemResult(
    Guid Id, string Description, string Category, decimal TotalPrice,
    string Currency, string Status, int ViewCount, DateTime CreatedAt,
    DateTime ExpiresAt, Guid? TransactionId, DateTime? PaidAt, string ShareUrl);

/// <summary>Fee preview — computed breakdown shown to the seller before generating a link.</summary>
public record FeePreviewResult(
    decimal EscrowAmount, decimal BuyerFee, decimal TotalPrice,
    decimal SellerFee, decimal SellerPayout, decimal TotalFee,
    string Currency);

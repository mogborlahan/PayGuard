using PayGuard.Shared.Enums;
using PayGuard.Shared.Extensions;

namespace PayGuard.Escrow.Application;

/// <summary>Command to create a new escrow transaction between a buyer and seller.</summary>
public record CreateTransactionCommand(
    Guid BuyerId,
    Guid SellerId,
    decimal Amount,
    string Currency,
    string Description,
    int TimelineDays);

/// <summary>Command to fund an escrow transaction (buyer marks payment complete).</summary>
public record FundTransactionCommand(Guid TransactionId, Guid BuyerId);
/// <summary>Command to mark a transaction as in-progress (seller starts delivery).</summary>
public record StartDeliveryCommand(Guid TransactionId, Guid SellerId);
/// <summary>Command to confirm delivery (buyer confirms receipt of goods/services).</summary>
public record ConfirmDeliveryCommand(Guid TransactionId, Guid BuyerId);
/// <summary>Command to release escrowed funds to the seller.</summary>
public record ReleaseFundsCommand(Guid TransactionId, Guid ActorId, string SettlementRef);
/// <summary>Command to cancel an escrow transaction before funds are released.</summary>
public record CancelTransactionCommand(Guid TransactionId, Guid ActorId, string Reason);
/// <summary>Command to refund a transaction (return funds to buyer).</summary>
public record RefundTransactionCommand(Guid TransactionId, Guid ActorId, string Reason);
/// <summary>Command to flag a transaction as disputed.</summary>
public record DisputeTransactionCommand(Guid TransactionId, Guid ActorId, Guid DisputeId);
/// <summary>Command to resolve a dispute in favor of the seller (release funds).</summary>
public record ResolveDisputeForSellerCommand(Guid TransactionId, Guid DisputeId, Guid ActorId, string SettlementRef);
/// <summary>Command to resolve a dispute in favor of the buyer (refund).</summary>
public record ResolveDisputeForBuyerCommand(Guid TransactionId, Guid DisputeId, Guid ActorId, string Reason);

/// <summary>Summary result for an escrow transaction (used in list views).</summary>
public record TransactionResult(
    Guid Id,
    string Reference,
    string Status,
    decimal Amount,
    string Currency,
    string Description,
    DateTime CreatedAt,
    DateTime? FundedAt,
    DateTime? DeliveredAt,
    DateTime? ReleasedAt);

/// <summary>Detailed result for an escrow transaction including full event history.</summary>
public record TransactionDetailResult(
    Guid Id,
    string Reference,
    string Status,
    decimal Amount,
    string Currency,
    string Description,
    int TimelineDays,
    Guid BuyerId,
    Guid SellerId,
    DateTime CreatedAt,
    DateTime? FundedAt,
    DateTime? DeliveredAt,
    DateTime? ReleasedAt,
    DateTime? CancelledAt,
    DateTime? RefundedAt,
    Guid? DisputeId,
    IReadOnlyList<EventResult> Events);

/// <summary>An event representing a state change in a transaction's lifecycle.</summary>
public record EventResult(
    Guid Id,
    string FromStatus,
    string ToStatus,
    Guid ActorId,
    string? Reason,
    DateTime CreatedAt);

/// <summary>Service for managing the full lifecycle of escrow transactions.</summary>
public interface IEscrowService
{
    Task<Result<TransactionResult>> CreateTransactionAsync(CreateTransactionCommand command);
    Task<Result<TransactionDetailResult>> GetTransactionAsync(Guid id);
    Task<Result<IReadOnlyList<TransactionResult>>> GetUserTransactionsAsync(Guid userId);
    Task<Result<IReadOnlyList<TransactionDetailResult>>> GetAllTransactionsAsync(
        int page = 1, int pageSize = 50, TransactionStatus? status = null, string? search = null);
    Task<Result<TransactionResult>> FundTransactionAsync(FundTransactionCommand command);
    Task<Result<TransactionResult>> StartDeliveryAsync(StartDeliveryCommand command);
    Task<Result<TransactionResult>> ConfirmDeliveryAsync(ConfirmDeliveryCommand command);
    Task<Result<TransactionResult>> ReleaseFundsAsync(ReleaseFundsCommand command);
    Task<Result<TransactionResult>> CancelTransactionAsync(CancelTransactionCommand command);
    Task<Result<TransactionResult>> RefundTransactionAsync(RefundTransactionCommand command);
    Task<Result<TransactionResult>> DisputeTransactionAsync(DisputeTransactionCommand command);
    Task<Result<TransactionResult>> ResolveDisputeForSellerAsync(ResolveDisputeForSellerCommand command);
    Task<Result<TransactionResult>> ResolveDisputeForBuyerAsync(ResolveDisputeForBuyerCommand command);

    /// <summary>Admin-only: releases funds without seller actor check. Controller must have [Authorize(Roles = "Admin")].</summary>
    Task<Result<TransactionResult>> AdminReleaseFundsAsync(Guid transactionId, string settlementRef);
    /// <summary>Admin-only: cancels transaction without buyer actor check. Controller must have [Authorize(Roles = "Admin")].</summary>
    Task<Result<TransactionResult>> AdminCancelTransactionAsync(Guid transactionId, string reason);
    /// <summary>Admin-only: refunds transaction without buyer actor check. Controller must have [Authorize(Roles = "Admin")].</summary>
    Task<Result<TransactionResult>> AdminRefundTransactionAsync(Guid transactionId, string reason);
}

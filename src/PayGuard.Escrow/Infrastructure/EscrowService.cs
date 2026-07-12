using Microsoft.Extensions.Logging;
using PayGuard.Escrow.Application;
using PayGuard.Escrow.Domain;
using PayGuard.EscrowEngine;
using PayGuard.Notifications.Application;
using PayGuard.Notifications.Infrastructure;
using PayGuard.Shared.Abstractions;
using PayGuard.Shared.Extensions;
using TransactionStatus = PayGuard.Shared.Enums.TransactionStatus;

namespace PayGuard.Escrow.Infrastructure;

public class EscrowService
{
    private readonly EscrowRepository _repository;
    private readonly IDistributedLockService _lockService;
    private readonly NotificationService _notificationService;
    private readonly IEventBus _eventBus;
    private readonly FraudDetectionService _fraudDetection;
    private readonly ILogger<EscrowService> _logger;

    public EscrowService(
        EscrowRepository repository,
        IDistributedLockService lockService,
        NotificationService notificationService,
        IEventBus eventBus,
        FraudDetectionService fraudDetection,
        ILogger<EscrowService> logger)
    {
        _repository = repository;
        _lockService = lockService;
        _notificationService = notificationService;
        _eventBus = eventBus;
        _fraudDetection = fraudDetection;
        _logger = logger;
    }

    private static string LockKey(Guid transactionId) => $"escrow:txn:{transactionId:N}";
    private static readonly TimeSpan LockTimeout = TimeSpan.FromSeconds(10);

    private async Task NotifyAsync(Guid userId, string eventType, string message)
    {
        try
        {
            await _notificationService.SendAsync(new SendNotificationCommand(
                userId, eventType, "in-app", userId.ToString(),
                $"Transaction Update: {eventType}", message));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to send notification for event {EventType} to user {UserId}", eventType, userId);
        }
    }

    private async Task<Result<T>> WithLock<T>(Guid transactionId, Func<Task<Result<T>>> action)
    {
        await using var handle = await _lockService.AcquireLockAsync(LockKey(transactionId), LockTimeout);
        if (handle is null)
            return Result.Failure<T>("Unable to process request right now due to high concurrency. Please try again.");

        return await action();
    }

    /// <summary>
    /// Runs the fraud detection engine against the given transaction and actor.
    /// Returns the fraud result. If blocking (Critical/Block or High/ManualReview),
    /// logs a warning so operators can review.
    /// </summary>
    private async Task<FraudCheckResult?> RunFraudCheckAsync(Guid actorId, decimal amount, string currency)
    {
        try
        {
            var since = DateTime.UtcNow.AddHours(-24);
            var txCount24h = await _repository.GetTransactionCountSinceAsync(actorId, since);
            var avgAmount = await _repository.GetAverageTransactionAmountAsync(actorId);

            var result = await _fraudDetection.AnalyzeTransactionAsync(
                amount, currency, txCount24h, avgAmount);

            // Auto-flagging: Score ≥ 50 (High/Critical) triggers admin alert
            if (result.Score >= 50)
            {
                _logger.LogWarning(
                    "FRAUD FLAGGED for user {UserId}: Score={Score}, Level={Level}, Action={Action}, Flags={Flags}",
                    actorId, result.Score, result.Level, result.RecommendedAction,
                    string.Join("; ", result.Flags));

                // Notify the user that their transaction has been flagged
                try
                {
                    var flagMsg = result.IsBlocking
                        ? $"Your transaction was blocked by fraud detection (Score: {result.Score}, Level: {result.Level}). Please contact support."
                        : $"Your transaction has been flagged for review (Score: {result.Score}, Level: {result.Level}). An admin will review shortly.";

                    await _notificationService.SendAsync(new SendNotificationCommand(
                        actorId, "fraud.flagged", "in-app", actorId.ToString(),
                        "Fraud Alert", flagMsg));
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Failed to send fraud flag notification to user {UserId}", actorId);
                }

                // Notify all admins about the flagged transaction
                try
                {
                    var adminMsg = $"Transaction flagged by fraud detection: User={actorId}, Score={result.Score}, Level={result.Level}, Action={result.RecommendedAction}";
                    await _notificationService.SendAsync(new SendNotificationCommand(
                        Guid.Empty, "fraud.admin.alert", "in-app", "admin-broadcast",
                        "Fraud Alert — Action Required", adminMsg));
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Failed to send admin fraud alert");
                }
            }

            return result;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Fraud detection check failed for user {UserId}", actorId);
            return null;
        }
    }

    public virtual async Task<Result<TransactionResult>> CreateTransactionAsync(CreateTransactionCommand command)
    {
        if (command.BuyerId == command.SellerId)
            return Result.Failure<TransactionResult>("Buyer and seller must be different");

        if (command.Amount <= 0)
            return Result.Failure<TransactionResult>("Amount must be greater than zero");

        var transaction = new Transaction(
            command.BuyerId,
            command.SellerId,
            command.Amount,
            command.Currency,
            command.Description,
            command.TimelineDays);

        await _repository.AddAsync(transaction);

        // Run fraud detection on the buyer for this new transaction
        var fraudResult = await RunFraudCheckAsync(command.BuyerId, command.Amount, command.Currency);

        if (fraudResult is not null)
            transaction.SetFraudOnLastEvent(fraudResult.Score, fraudResult.Level, fraudResult.RecommendedAction);

        await _eventBus.PublishAsync(MakeEvent(transaction, "created", command.BuyerId, fraudResult: fraudResult));

        return Result.Success(Map(transaction));
    }

    public virtual async Task<Result<TransactionDetailResult>> GetTransactionAsync(Guid id)
    {
        var transaction = await _repository.GetByIdAsync(id);
        if (transaction is null)
            return Result.Failure<TransactionDetailResult>("Transaction not found");

        return Result.Success(MapDetail(transaction));
    }

    public async Task<Result<IReadOnlyList<TransactionResult>>> GetUserTransactionsAsync(Guid userId)
    {
        var transactions = await _repository.GetByUserAsync(userId);
        return Result.Success<IReadOnlyList<TransactionResult>>(
            transactions.Select(Map).ToList());
    }

    public async Task<Result<IReadOnlyList<TransactionDetailResult>>> GetAllTransactionsAsync(
        int page = 1, int pageSize = 50, TransactionStatus? status = null, string? search = null)
    {
        var safePageSize = Math.Clamp(pageSize, 1, 200);
        var skip = (Math.Max(page, 1) - 1) * safePageSize;
        var transactions = await _repository.GetAllAsync(skip, safePageSize, status, search);

        return Result.Success<IReadOnlyList<TransactionDetailResult>>(
            transactions.Select(MapDetail).ToList());
    }

    /// <summary>
    /// Returns transactions that have been flagged by fraud detection (FraudScore >= 50 on any event).
    /// Used by admin to review potentially fraudulent activity.
    /// </summary>
    public async Task<Result<IReadOnlyList<TransactionDetailResult>>> GetFraudFlaggedTransactionsAsync(
        int page = 1, int pageSize = 50)
    {
        var safePageSize = Math.Clamp(pageSize, 1, 200);
        var skip = (Math.Max(page, 1) - 1) * safePageSize;
        var transactions = await _repository.GetFraudFlaggedAsync(skip, safePageSize);

        return Result.Success<IReadOnlyList<TransactionDetailResult>>(
            transactions.Select(MapDetail).ToList());
    }

    public async Task<Result<TransactionResult>> FundTransactionAsync(FundTransactionCommand command)
    {
        return await WithLock(command.TransactionId, async () =>
        {
            var transaction = await _repository.GetByIdAsync(command.TransactionId);
            if (transaction is null)
                return Result.Failure<TransactionResult>("Transaction not found");

            if (transaction.BuyerId != command.BuyerId)
                return Result.Failure<TransactionResult>("Only the buyer can fund this transaction");

            // Run fraud detection before allowing funding (money entering the system)
            var fraudResult = await RunFraudCheckAsync(command.BuyerId, transaction.Amount, transaction.Currency);
            if (fraudResult is not null && fraudResult.IsBlocking)
            {
                return Result.Failure<TransactionResult>(
                    $"Transaction flagged by fraud detection: {fraudResult.Level} risk. " +
                    $"Please contact support. (Score: {fraudResult.Score}, Action: {fraudResult.RecommendedAction})");
            }

            var fsharpResult = Workflows.applyTransitionByCode(
                (int)transaction.Status, "fund", transaction.Amount, Guid.Empty, "");

            if (fsharpResult.IsError)
                return Result.Failure<TransactionResult>(fsharpResult.ErrorValue);

            var prevStatus = transaction.Status.ToString();
            transaction.MarkFunded();

            if (fraudResult is not null)
                transaction.SetFraudOnLastEvent(fraudResult.Score, fraudResult.Level, fraudResult.RecommendedAction);

            await _repository.UpdateAsync(transaction);
            await NotifyAsync(transaction.BuyerId, "transaction.funded",
                $"Transaction {transaction.Reference} has been funded");
            await _eventBus.PublishAsync(MakeEvent(transaction, "funded", command.BuyerId, prevStatus, fraudResult));

            return Result.Success(Map(transaction));
        });
    }

    public async Task<Result<TransactionResult>> StartDeliveryAsync(StartDeliveryCommand command)
    {
        var transaction = await _repository.GetByIdAsync(command.TransactionId);
        if (transaction is null)
            return Result.Failure<TransactionResult>("Transaction not found");

        if (transaction.SellerId != command.SellerId)
            return Result.Failure<TransactionResult>("Only the seller can start delivery");

        var fsharpResult = Workflows.applyTransitionByCode(
            (int)transaction.Status, "start_delivery", 0, Guid.Empty, "");

        if (fsharpResult.IsError)
            return Result.Failure<TransactionResult>(fsharpResult.ErrorValue);

        var prevStatus = transaction.Status.ToString();
        transaction.MarkInProgress();
        await _repository.UpdateAsync(transaction);
        await NotifyAsync(transaction.BuyerId, "transaction.in_progress",
            $"Seller has started delivery for transaction {transaction.Reference}");
        await _eventBus.PublishAsync(MakeEvent(transaction, "in_progress", command.SellerId, prevStatus));

        return Result.Success(Map(transaction));
    }

    public async Task<Result<TransactionResult>> ConfirmDeliveryAsync(ConfirmDeliveryCommand command)
    {
        var transaction = await _repository.GetByIdAsync(command.TransactionId);
        if (transaction is null)
            return Result.Failure<TransactionResult>("Transaction not found");

        if (transaction.BuyerId != command.BuyerId)
            return Result.Failure<TransactionResult>("Only the buyer can confirm delivery");

        var fsharpResult = Workflows.applyTransitionByCode(
            (int)transaction.Status, "confirm_delivery", 0, Guid.Empty, "");

        if (fsharpResult.IsError)
            return Result.Failure<TransactionResult>(fsharpResult.ErrorValue);

        var prevStatus = transaction.Status.ToString();
        transaction.MarkDelivered();
        await _repository.UpdateAsync(transaction);
        await NotifyAsync(transaction.BuyerId, "transaction.delivered",
            $"Transaction {transaction.Reference} has been marked as delivered. Please confirm receipt.");
        await _eventBus.PublishAsync(MakeEvent(transaction, "delivered", command.BuyerId, prevStatus));

        return Result.Success(Map(transaction));
    }

    public async Task<Result<TransactionResult>> ReleaseFundsAsync(ReleaseFundsCommand command)
    {
        return await WithLock(command.TransactionId, async () =>
        {
            var transaction = await _repository.GetByIdAsync(command.TransactionId);
            if (transaction is null)
                return Result.Failure<TransactionResult>("Transaction not found");

            if (transaction.SellerId != command.ActorId)
                return Result.Failure<TransactionResult>("Only the seller can release funds for this transaction");

            // Run fraud detection before allowing funds to be released (money leaving the system)
            var fraudResult = await RunFraudCheckAsync(command.ActorId, transaction.Amount, transaction.Currency);
            if (fraudResult is not null && fraudResult.IsBlocking)
            {
                return Result.Failure<TransactionResult>(
                    $"Release blocked by fraud detection: {fraudResult.Level} risk. " +
                    $"Please contact support. (Score: {fraudResult.Score}, Action: {fraudResult.RecommendedAction})");
            }

            var fsharpResult = Workflows.applyTransitionByCode(
                (int)transaction.Status, "release", 0, Guid.Empty, command.SettlementRef);

            if (fsharpResult.IsError)
                return Result.Failure<TransactionResult>(fsharpResult.ErrorValue);

            var prevStatus = transaction.Status.ToString();
            transaction.MarkReleased(command.SettlementRef);

            if (fraudResult is not null)
                transaction.SetFraudOnLastEvent(fraudResult.Score, fraudResult.Level, fraudResult.RecommendedAction);

            await _repository.UpdateAsync(transaction);
            await NotifyAsync(transaction.SellerId, "transaction.released",
                $"Funds released for transaction {transaction.Reference}");
            await _eventBus.PublishAsync(MakeEvent(transaction, "released", command.ActorId, prevStatus, fraudResult));

            return Result.Success(Map(transaction));
        });
    }

    public async Task<Result<TransactionResult>> CancelTransactionAsync(CancelTransactionCommand command)
    {
        return await WithLock(command.TransactionId, async () =>
        {
            var transaction = await _repository.GetByIdAsync(command.TransactionId);
            if (transaction is null)
                return Result.Failure<TransactionResult>("Transaction not found");

            if (transaction.BuyerId != command.ActorId)
                return Result.Failure<TransactionResult>("Only the buyer can cancel this transaction");

            var fsharpResult = Workflows.applyTransitionByCode(
                (int)transaction.Status, "cancel", 0, Guid.Empty, command.Reason);

            if (fsharpResult.IsError)
                return Result.Failure<TransactionResult>(fsharpResult.ErrorValue);

            var prevStatus = transaction.Status.ToString();
            bool wasFunded = transaction.Status == TransactionStatus.Funded;
            if (wasFunded)
                transaction.MarkRefunded(command.Reason);
            else
                transaction.MarkCancelled(command.Reason);

            var eventType = wasFunded ? "refunded" : "cancelled";
            await _repository.UpdateAsync(transaction);
            await NotifyAsync(transaction.BuyerId, $"transaction.{eventType}",
                $"Transaction {transaction.Reference} has been {eventType}");
            await _eventBus.PublishAsync(MakeEvent(transaction, eventType, command.ActorId, prevStatus));
            return Result.Success(Map(transaction));
        });
    }

    public async Task<Result<TransactionResult>> RefundTransactionAsync(RefundTransactionCommand command)
    {
        return await WithLock(command.TransactionId, async () =>
        {
            var transaction = await _repository.GetByIdAsync(command.TransactionId);
            if (transaction is null)
                return Result.Failure<TransactionResult>("Transaction not found");

            if (transaction.BuyerId != command.ActorId)
                return Result.Failure<TransactionResult>("Only the buyer can request a refund for this transaction");

            var fsharpResult = Workflows.applyTransitionByCode(
                (int)transaction.Status, "refund", 0, Guid.Empty, command.Reason);

            if (fsharpResult.IsError)
                return Result.Failure<TransactionResult>(fsharpResult.ErrorValue);

            var prevStatus = transaction.Status.ToString();
            transaction.MarkRefunded(command.Reason);
            await _repository.UpdateAsync(transaction);
            await NotifyAsync(transaction.BuyerId, "transaction.refunded",
                $"Transaction {transaction.Reference} has been refunded");
            await _eventBus.PublishAsync(MakeEvent(transaction, "refunded", command.ActorId, prevStatus));
            return Result.Success(Map(transaction));
        });
    }

    public virtual async Task<Result<TransactionResult>> AdminReleaseFundsAsync(Guid transactionId, string settlementRef)
    {
        return await WithLock(transactionId, async () =>
        {
            var transaction = await _repository.GetByIdAsync(transactionId);
            if (transaction is null)
                return Result.Failure<TransactionResult>("Transaction not found");

            var fsharpResult = Workflows.applyTransitionByCode(
                (int)transaction.Status, "release", 0, Guid.Empty, settlementRef);

            if (fsharpResult.IsError)
                return Result.Failure<TransactionResult>(fsharpResult.ErrorValue);

            var prevStatus = transaction.Status.ToString();
            transaction.MarkReleased(settlementRef);
            await _repository.UpdateAsync(transaction);
            await NotifyAsync(transaction.SellerId, "transaction.released",
                $"Funds auto-released for transaction {transaction.Reference}");
            await _eventBus.PublishAsync(MakeEvent(transaction, "released", Guid.Empty, prevStatus));

            return Result.Success(Map(transaction));
        });
    }

    public async Task<Result<TransactionResult>> AdminCancelTransactionAsync(Guid transactionId, string reason)
    {
        return await WithLock(transactionId, async () =>
        {
            var transaction = await _repository.GetByIdAsync(transactionId);
            if (transaction is null)
                return Result.Failure<TransactionResult>("Transaction not found");

            var fsharpResult = Workflows.applyTransitionByCode(
                (int)transaction.Status, "cancel", 0, Guid.Empty, reason);

            if (fsharpResult.IsError)
                return Result.Failure<TransactionResult>(fsharpResult.ErrorValue);

            var prevStatus = transaction.Status.ToString();
            bool wasFunded = transaction.Status == TransactionStatus.Funded;
            if (wasFunded)
                transaction.MarkRefunded(reason);
            else
                transaction.MarkCancelled(reason);

            var eventType = wasFunded ? "refunded" : "cancelled";
            await _repository.UpdateAsync(transaction);
            await NotifyAsync(transaction.BuyerId, $"transaction.{eventType}",
                $"Transaction {transaction.Reference} has been {eventType} by admin");
            await _eventBus.PublishAsync(MakeEvent(transaction, eventType, Guid.Empty, prevStatus));
            return Result.Success(Map(transaction));
        });
    }

    public async Task<Result<TransactionResult>> AdminRefundTransactionAsync(Guid transactionId, string reason)
    {
        return await WithLock(transactionId, async () =>
        {
            var transaction = await _repository.GetByIdAsync(transactionId);
            if (transaction is null)
                return Result.Failure<TransactionResult>("Transaction not found");

            var fsharpResult = Workflows.applyTransitionByCode(
                (int)transaction.Status, "refund", 0, Guid.Empty, reason);

            if (fsharpResult.IsError)
                return Result.Failure<TransactionResult>(fsharpResult.ErrorValue);

            var prevStatus = transaction.Status.ToString();
            transaction.MarkRefunded(reason);
            await _repository.UpdateAsync(transaction);
            await NotifyAsync(transaction.BuyerId, "transaction.refunded",
                $"Transaction {transaction.Reference} has been refunded by admin");
            await _eventBus.PublishAsync(MakeEvent(transaction, "refunded", Guid.Empty, prevStatus));
            return Result.Success(Map(transaction));
        });
    }

    public async Task<Result<TransactionResult>> DisputeTransactionAsync(DisputeTransactionCommand command)
    {
        return await WithLock(command.TransactionId, async () =>
        {
            var transaction = await _repository.GetByIdAsync(command.TransactionId);
            if (transaction is null)
                return Result.Failure<TransactionResult>("Transaction not found");

            if (transaction.BuyerId != command.ActorId && transaction.SellerId != command.ActorId)
                return Result.Failure<TransactionResult>("Only the buyer or seller can dispute this transaction");

            var fsharpResult = Workflows.applyTransitionByCode(
                (int)transaction.Status, "dispute", 0, command.DisputeId, "");

            if (fsharpResult.IsError)
                return Result.Failure<TransactionResult>(fsharpResult.ErrorValue);

            var prevStatus = transaction.Status.ToString();
            transaction.OpenDispute(command.DisputeId);
            await _repository.UpdateAsync(transaction);
            await NotifyAsync(transaction.SellerId, "transaction.disputed",
                $"Transaction {transaction.Reference} has been disputed");
            await _eventBus.PublishAsync(MakeEvent(transaction, "disputed", command.ActorId, prevStatus));

            return Result.Success(Map(transaction));
        });
    }

    public async Task<Result<TransactionResult>> ResolveDisputeForSellerAsync(ResolveDisputeForSellerCommand command)
    {
        return await WithLock(command.TransactionId, async () =>
        {
            var transaction = await _repository.GetByIdAsync(command.TransactionId);
            if (transaction is null)
                return Result.Failure<TransactionResult>("Transaction not found");

            if (transaction.DisputeId != command.DisputeId)
                return Result.Failure<TransactionResult>("Dispute does not belong to this transaction");

            var fsharpResult = Workflows.applyTransitionByCode(
                (int)transaction.Status, "resolve_seller", 0, command.DisputeId, command.SettlementRef);

            if (fsharpResult.IsError)
                return Result.Failure<TransactionResult>(fsharpResult.ErrorValue);

            var prevStatus = transaction.Status.ToString();
            transaction.MarkReleased(command.SettlementRef);
            await _repository.UpdateAsync(transaction);
            await _eventBus.PublishAsync(MakeEvent(transaction, "released", command.ActorId, prevStatus));
            return Result.Success(Map(transaction));
        });
    }

    public async Task<Result<TransactionResult>> ResolveDisputeForBuyerAsync(ResolveDisputeForBuyerCommand command)
    {
        return await WithLock(command.TransactionId, async () =>
        {
            var transaction = await _repository.GetByIdAsync(command.TransactionId);
            if (transaction is null)
                return Result.Failure<TransactionResult>("Transaction not found");

            if (transaction.DisputeId != command.DisputeId)
                return Result.Failure<TransactionResult>("Dispute does not belong to this transaction");

            var fsharpResult = Workflows.applyTransitionByCode(
                (int)transaction.Status, "resolve_buyer", 0, command.DisputeId, command.Reason);

            if (fsharpResult.IsError)
                return Result.Failure<TransactionResult>(fsharpResult.ErrorValue);

            var prevStatus = transaction.Status.ToString();
            transaction.MarkRefunded(command.Reason);
            await _repository.UpdateAsync(transaction);
            await _eventBus.PublishAsync(MakeEvent(transaction, "refunded", command.ActorId, prevStatus));
            return Result.Success(Map(transaction));
        });
    }

    private static TransactionEventMessage MakeEvent(
        Transaction t, string eventType, Guid actorId,
        string? fromStatus = null, FraudCheckResult? fraudResult = null) =>
        new(
            t.Id,
            t.Reference,
            eventType,
            fromStatus ?? t.Status.ToString(),
            t.Status.ToString(),
            t.Amount,
            t.Currency,
            actorId,
            null,
            DateTime.UtcNow)
        {
            FraudScore = fraudResult?.Score,
            FraudLevel = fraudResult?.Level,
            FraudAction = fraudResult?.RecommendedAction
        };

    private static TransactionResult Map(Transaction t) => new(
        t.Id, t.Reference, t.Status.ToString(),
        t.Amount, t.Currency, t.Description,
        t.CreatedAt, t.FundedAt, t.DeliveredAt, t.ReleasedAt);

    private static TransactionDetailResult MapDetail(Transaction t) => new(
        t.Id, t.Reference, t.Status.ToString(),
        t.Amount, t.Currency, t.Description, t.TimelineDays,
        t.BuyerId, t.SellerId, t.CreatedAt,
        t.FundedAt, t.DeliveredAt, t.ReleasedAt,
        t.CancelledAt, t.RefundedAt, t.DisputeId,
        t.Events.Select(e => new EventResult(
            e.Id, e.FromStatus.ToString(), e.ToStatus.ToString(),
            e.ActorId, e.Reason, e.CreatedAt)).ToList());
}

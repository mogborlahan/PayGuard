using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;
using PayGuard.Escrow.Application;
using PayGuard.Escrow.Domain;
using PayGuard.EscrowEngine;
using PayGuard.Notifications.Application;
using PayGuard.Notifications.Infrastructure;
using PayGuard.Shared.Abstractions;
using PayGuard.Shared.Enums;
using PayGuard.Shared.Extensions;
using TransactionStatus = PayGuard.Shared.Enums.TransactionStatus;

namespace PayGuard.Escrow.Infrastructure;

public class EscrowService
{
    private readonly EscrowRepository _repository;
    private readonly EscrowDbContext _dbContext;
    private readonly IDistributedLockService _lockService;
    private readonly NotificationService _notificationService;
    private readonly IEventBus _eventBus;
    private readonly FraudDetectionService _fraudDetection;
    private readonly IKycStatusCheck _kycStatusCheck;
    private readonly IKillSwitchCheck _killSwitchCheck;
    private readonly ISettlementService _settlementService;
    private readonly EscrowRuleOverrideService _ruleOverrideService;
    private readonly IHoldCapablePaymentProviderAdapter? _holdProvider;
    /// <summary>
    /// Bond formula for dispute bonds (spec §5/§14). A field default keeps the public constructor
    /// signature stable for existing proxies/tests; the same formula is registered in DI for
    /// standalone consumers. Replaceable within the module for deterministic tests.
    /// </summary>
    private readonly IBondCalculator _bondCalculator = new BondCalculator();
    private readonly ILogger<EscrowService> _logger;

    /// <summary>
    /// Legacy constructor kept for test proxies that supply the original parameter list.
    /// Creates the service without a hold-capable provider adapter (no provider-side holds).
    /// </summary>
    public EscrowService(
        EscrowRepository repository,
        IDistributedLockService lockService,
        NotificationService notificationService,
        IEventBus eventBus,
        FraudDetectionService fraudDetection,
        IKycStatusCheck kycStatusCheck,
        IKillSwitchCheck killSwitchCheck,
        ISettlementService settlementService,
        EscrowRuleOverrideService ruleOverrideService,
        EscrowDbContext dbContext,
        ILogger<EscrowService> logger)
        : this(repository, lockService, notificationService, eventBus, fraudDetection,
            kycStatusCheck, killSwitchCheck, settlementService, ruleOverrideService,
            dbContext, logger, holdProvider: null)
    {
    }

    /// <summary>
    /// DI constructor. When a hold-capable provider adapter is registered the service places
    /// provider-side escrow holds at funding and for dispute bonds (spec §4.3/§5/§14).
    /// </summary>
    public EscrowService(
        EscrowRepository repository,
        IDistributedLockService lockService,
        NotificationService notificationService,
        IEventBus eventBus,
        FraudDetectionService fraudDetection,
        IKycStatusCheck kycStatusCheck,
        IKillSwitchCheck killSwitchCheck,
        ISettlementService settlementService,
        EscrowRuleOverrideService ruleOverrideService,
        EscrowDbContext dbContext,
        ILogger<EscrowService> logger,
        IHoldCapablePaymentProviderAdapter? holdProvider)
    {
        _repository = repository;
        _lockService = lockService;
        _notificationService = notificationService;
        _eventBus = eventBus;
        _fraudDetection = fraudDetection;
        _kycStatusCheck = kycStatusCheck;
        _killSwitchCheck = killSwitchCheck;
        _settlementService = settlementService;
        _ruleOverrideService = ruleOverrideService;
        _dbContext = dbContext;
        _holdProvider = holdProvider;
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

        // Kill switch check (§13.6): halt all new escrows
        if (await _killSwitchCheck.IsNewEscrowsHaltedAsync())
            return Result.Failure<TransactionResult>(
                "New escrow creation is temporarily disabled. Please try again later.");

        // KYC enforcement (§2, §7 non-negotiable): both buyer and seller must have verified identity
        var buyerVerified = await _kycStatusCheck.IsIdentityVerifiedAsync(command.BuyerId);
        var sellerVerified = await _kycStatusCheck.IsIdentityVerifiedAsync(command.SellerId);

        if (!buyerVerified)
            return Result.Failure<TransactionResult>(
                "Buyer identity verification is required before creating a transaction. Please complete KYC verification first.");

        if (!sellerVerified)
            return Result.Failure<TransactionResult>(
                "Seller identity verification is required before creating a transaction. Please ensure the seller has completed KYC verification.");

        // CBN Tier 3 volume limits enforcement (§2b):
        // Sellers without KYB (no CAC/TIN) are capped at:
        //   - Per-transaction: ₦2,000,000 max
        //   - Daily cumulative: ₦5,000,000 max
        //   - Monthly cumulative: ₦20,000,000 max
        var sellerKybVerified = await _kycStatusCheck.IsKybVerifiedAsync(command.SellerId);
        if (!sellerKybVerified)
        {
            // Per-transaction limit
            if (command.Amount > 2_000_000m)
                return Result.Failure<TransactionResult>(
                    "Per-transaction limit for unverified sellers is ₦2,000,000. " +
                    "Complete KYB (business verification) to increase your limit. " +
                    "Visit your dashboard and upload your business registration documents.");

            // Daily cumulative limit
            var dailySince = DateTime.UtcNow.Date;
            var dailyVolume = await _repository.GetSellerTransactionVolumeAsync(command.SellerId, dailySince);
            if (dailyVolume + command.Amount > 5_000_000m)
                return Result.Failure<TransactionResult>(
                    "Daily cumulative limit of ₦5,000,000 exceeded for unverified sellers. " +
                    "Complete KYB (business verification) to increase your limit.");

            // Monthly cumulative limit
            var monthlySince = new DateTime(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1, 0, 0, 0, DateTimeKind.Utc);
            var monthlyVolume = await _repository.GetSellerTransactionVolumeAsync(command.SellerId, monthlySince);
            if (monthlyVolume + command.Amount > 20_000_000m)
            {
                // Log admin alert when seller hits ₦20M Growth KYB threshold
                _logger.LogWarning(
                    "GROWTH KYB TRIGGERED for seller {SellerId}: monthly volume {MonthlyVolume:N0} + new tx {NewAmount:N0} exceeds ₦20M limit. " +
                    "Payouts paused until KYB is completed.",
                    command.SellerId, monthlyVolume, command.Amount);

                // Broadcast admin alert via notification service
                try
                {
                    await _notificationService.SendAsync(new SendNotificationCommand(
                        Guid.Empty, "growth.kyb.triggered", "in-app", "admin-broadcast",
                        "⛔ Growth KYB Threshold Triggered",
                        $"Seller {command.SellerId} hit the ₦20M monthly volume threshold (₦{monthlyVolume + command.Amount:N0}) without KYB. " +
                        $"New transaction of ₦{command.Amount:N0} blocked. Payouts paused until KYB is completed."));
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Failed to send Growth KYB admin notification");
                }

                return Result.Failure<TransactionResult>(
                    "Monthly cumulative limit of ₦20,000,000 exceeded for unverified sellers. " +
                    "You have reached the ₦20M milestone — please complete KYB (business verification) " +
                    "to continue transacting. Upload your CAC/TIN documents in your dashboard.");
            }
        }

        // EscrowID enforcement: both buyer and seller must have their EscrowID assigned
        var buyerHasEscrow = await _kycStatusCheck.HasEscrowIdAsync(command.BuyerId);
        if (!buyerHasEscrow)
            return Result.Failure<TransactionResult>(
                "Buyer account is not fully activated. The buyer must have an Escrow ID assigned.");

        var sellerHasEscrow = await _kycStatusCheck.HasEscrowIdAsync(command.SellerId);
        if (!sellerHasEscrow)
            return Result.Failure<TransactionResult>(
                "Seller account is not fully activated. The seller must have an Escrow ID assigned.");

        try
        {
            var transaction = new Transaction(
                command.BuyerId,
                command.SellerId,
                command.Amount,
                command.Currency,
                command.Description,
                command.TimelineDays,
                command.DeliveryFee,
                command.SellerFeeBps,
                command.EscrowAmount,
                command.SponsorUserId,
                command.DelegationId,
                command.CreatedByUserId);

            await _repository.AddAsync(transaction);

            // Run fraud detection on the buyer for this new transaction
            var fraudResult = await RunFraudCheckAsync(command.BuyerId, command.Amount, command.Currency);

            if (fraudResult is not null)
                transaction.SetFraudOnLastEvent(fraudResult.Score, fraudResult.Level, fraudResult.RecommendedAction);

            try
            {
                await _eventBus.PublishAsync(MakeEvent(transaction, "created", command.BuyerId, fraudResult: fraudResult));
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to publish transaction created event for {TxnId}", transaction.Id);
            }

            // ── Buyer notification on lock (§2.4) ─────────────────────
            // The referenced buyer gets notified the moment they're locked to a new transaction.
            try
            {
                await _notificationService.SendAsync(new SendNotificationCommand(
                    command.BuyerId, "transaction.locked", "in-app", command.BuyerId.ToString(),
                    "You've been added as a buyer",
                    $"You've been added as the buyer on a new escrow transaction ({transaction.Reference}). " +
                    $"Amount: {command.Currency} {command.Amount:N2}. Please check your dashboard for details."));
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to send buyer lock notification to {UserId}", command.BuyerId);
            }

            return Result.Success(Map(transaction));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to create transaction");
            var innerMsg = ex.InnerException?.Message;
            var fullMsg = innerMsg != null
                ? $"{ex.Message}: {innerMsg}"
                : ex.Message;
            return Result.Failure<TransactionResult>($"An error occurred while creating the transaction: {fullMsg}");
        }
    }

    public virtual async Task<Result<TransactionDetailResult>> GetTransactionAsync(Guid id)
    {
        var transaction = await _repository.GetByIdAsync(id);
        if (transaction is null)
            return Result.Failure<TransactionDetailResult>("Transaction not found");

        // Fetch delivery record to compute DisplayStatus
        DeliveryBrief? delivery = null;
        try
        {
            var record = await _dbContext.DeliveryRecords
                .Where(d => d.TransactionId == id && d.Status != DeliveryStatus.AwaitingDispatch)
                .Select(d => new { d.Status, d.RiderOrBusName, d.RiderOrBusPhone })
                .FirstOrDefaultAsync();
            if (record is not null)
                delivery = new DeliveryBrief(record.Status, record.RiderOrBusName, record.RiderOrBusPhone);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to fetch delivery record for transaction {TxnId}", id);
        }

        return Result.Success(MapDetail(transaction, delivery));
    }

    public async Task<Result<IReadOnlyList<TransactionResult>>> GetUserTransactionsAsync(Guid userId)
    {
        var transactions = await _repository.GetByUserAsync(userId);

        // Pre-fetch delivery records for all returned transactions to populate DisplayStatus
        var txnIds = transactions.Select(t => t.Id).ToList();
        var deliveryMap = await GetDeliveryStatusMapAsync(txnIds);

        return Result.Success<IReadOnlyList<TransactionResult>>(
            transactions.Select(t => Map(t, deliveryMap.GetValueOrDefault(t.Id))).ToList());
    }

    public async Task<Result<IReadOnlyList<TransactionResult>>> GetBuyerTransactionsAsync(Guid buyerId)
    {
        var transactions = await _repository.GetByBuyerAsync(buyerId);

        var txnIds = transactions.Select(t => t.Id).ToList();
        var deliveryMap = await GetDeliveryStatusMapAsync(txnIds);

        return Result.Success<IReadOnlyList<TransactionResult>>(
            transactions.Select(t => Map(t, deliveryMap.GetValueOrDefault(t.Id))).ToList());
    }

    public async Task<Result<IReadOnlyList<TransactionResult>>> GetSellerTransactionsAsync(Guid sellerId)
    {
        var transactions = await _repository.GetBySellerAsync(sellerId);

        var txnIds = transactions.Select(t => t.Id).ToList();
        var deliveryMap = await GetDeliveryStatusMapAsync(txnIds);

        return Result.Success<IReadOnlyList<TransactionResult>>(
            transactions.Select(t => Map(t, deliveryMap.GetValueOrDefault(t.Id))).ToList());
    }

    /// <summary>
    /// Brief delivery info used to populate TransactionResult rider fields.
    /// </summary>
    private sealed record DeliveryBrief(DeliveryStatus Status, string? RiderName, string? RiderPhone);

    /// <summary>
    /// Pre-fetches delivery statuses and rider info for a batch of transaction IDs.
    /// Used by list endpoints to populate DisplayStatus and RiderName/RiderPhone.
    /// </summary>
    private async Task<Dictionary<Guid, DeliveryBrief>> GetDeliveryStatusMapAsync(List<Guid> txnIds)
    {
        if (txnIds.Count == 0) return [];
        try
        {
            var records = await _dbContext.DeliveryRecords
                .Where(d => txnIds.Contains(d.TransactionId) && d.Status != DeliveryStatus.AwaitingDispatch)
                .Select(d => new { d.TransactionId, d.Status, d.RiderOrBusName, d.RiderOrBusPhone })
                .ToListAsync();
            return records.ToDictionary(d => d.TransactionId, d => new DeliveryBrief(d.Status, d.RiderOrBusName, d.RiderOrBusPhone));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to fetch delivery records for {Count} transactions", txnIds.Count);
            return [];
        }
    }

    public async Task<Result<IReadOnlyList<TransactionDetailResult>>> GetAllTransactionsAsync(
        int page = 1, int pageSize = 50, TransactionStatus? status = null, string? search = null)
    {
        var safePageSize = Math.Clamp(pageSize, 1, 200);
        var skip = (Math.Max(page, 1) - 1) * safePageSize;
        var transactions = await _repository.GetAllAsync(skip, safePageSize, status, search);

        // Pre-fetch delivery records for all returned transactions to populate DisplayStatus
        var txnIds = transactions.Select(t => t.Id).ToList();
        var deliveryMap = await GetDeliveryStatusMapAsync(txnIds);

        return Result.Success<IReadOnlyList<TransactionDetailResult>>(
            transactions.Select(t => MapDetail(t, deliveryMap.GetValueOrDefault(t.Id))).ToList());
    }

    /// <summary>
    /// Reassigns the locked buyer on a transaction — only allowed while AwaitingFunding (§2.3).
    /// Every reassignment is audited via a BuyerReassignment entry.
    /// Seller-facing: validates the actor is the transaction's seller.
    /// </summary>
    public async Task<Result<TransactionResult>> ReassignBuyerAsync(ReassignBuyerCommand command)
    {
        var transaction = await _repository.GetByIdAsync(command.TransactionId);
        if (transaction is null)
            return Result.Failure<TransactionResult>("Transaction not found");

        // Verify the actor is the seller
        if (transaction.SellerId != command.ActorId)
            return Result.Failure<TransactionResult>("Only the seller can reassign the buyer for this transaction");

        return await ExecuteReassignBuyerAsync(transaction, command.NewBuyerId, command.ActorId, command.Reason);
    }

    /// <summary>
    /// Admin reassignment — skips the seller-id check so admins can reassign
    /// buyers on any transaction. Follows the AdminXxxAsync pattern used by
    /// AdminCancelTransactionAsync, AdminReleaseFundsAsync, etc.
    /// </summary>
    public async Task<Result<TransactionResult>> AdminReassignBuyerAsync(Guid transactionId, Guid newBuyerId, Guid adminId, string reason)
    {
        var transaction = await _repository.GetByIdAsync(transactionId);
        if (transaction is null)
            return Result.Failure<TransactionResult>("Transaction not found");

        return await ExecuteReassignBuyerAsync(transaction, newBuyerId, adminId, reason);
    }

    /// <summary>
    /// Shared implementation for buyer reassignment, called by both
    /// ReassignBuyerAsync (seller-facing) and AdminReassignBuyerAsync (admin).
    /// </summary>
    private async Task<Result<TransactionResult>> ExecuteReassignBuyerAsync(
        Transaction transaction, Guid newBuyerId, Guid actorId, string reason)
    {
        try
        {
            var oldBuyerId = transaction.LockedBuyerAccountId;

            // Domain-level guard: throws if status > AwaitingFunding
            transaction.ReassignBuyer(newBuyerId);

            await _repository.UpdateAsync(transaction);

            // Record audit trail in buyer_reassignments table
            var reassignment = new BuyerReassignment(
                transaction.Id,
                oldBuyerId ?? Guid.Empty,
                newBuyerId,
                actorId,
                reason);

            await _repository.AddBuyerReassignmentAsync(reassignment);

            // Notify the new buyer that they've been locked to this transaction
            try
            {
                await _notificationService.SendAsync(new SendNotificationCommand(
                    newBuyerId, "transaction.locked", "in-app", newBuyerId.ToString(),
                    "Buyer updated on escrow",
                    $"You've been added as the buyer on escrow transaction {transaction.Reference}. " +
                    $"Please check your dashboard for details."));
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to send buyer lock notification to {UserId}", newBuyerId);
            }

            // Notify the old buyer if they were previously locked
            if (oldBuyerId.HasValue && oldBuyerId.Value != Guid.Empty)
            {
                try
                {
                    await _notificationService.SendAsync(new SendNotificationCommand(
                        oldBuyerId.Value, "transaction.buyer_removed", "in-app", oldBuyerId.Value.ToString(),
                        "Buyer removed from escrow",
                        $"You've been removed as the buyer on escrow transaction {transaction.Reference}."));
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Failed to send buyer removal notification to {UserId}", oldBuyerId.Value);
                }
            }

            await _eventBus.PublishAsync(MakeEvent(transaction, "buyer_reassigned", actorId));

            return Result.Success(Map(transaction));
        }
        catch (InvalidOperationException ex)
        {
            _logger.LogWarning(ex, "Buyer reassignment rejected for transaction {TxnId}", transaction.Id);
            return Result.Failure<TransactionResult>(ex.Message);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to reassign buyer for transaction {TxnId}", transaction.Id);
            return Result.Failure<TransactionResult>("An error occurred while reassigning the buyer");
        }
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
            transactions.Select(t => MapDetail(t)).ToList());
    }

    public async Task<Result<TransactionResult>> FundTransactionAsync(FundTransactionCommand command)
    {
        return await WithLock(command.TransactionId, async () =>
        {
            try
            {
                var transaction = await _repository.GetByIdAsync(command.TransactionId);
                if (transaction is null)
                    return Result.Failure<TransactionResult>("Transaction not found");

                if (transaction.BuyerId != command.BuyerId)
                    return Result.Failure<TransactionResult>("Only the buyer can fund this transaction");

                // Disbursements kill-switch check: halt incoming funds if payouts are frozen
                if (await _killSwitchCheck.IsDisbursementsHaltedAsync())
                    return Result.Failure<TransactionResult>(
                        "Funding is temporarily paused due to system maintenance. Please try again later.");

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
                {
                    var hasOverride = await _ruleOverrideService.HasEnabledOverrideAsync(
                        (int)transaction.Status, "fund");
                    if (!hasOverride)
                        return Result.Failure<TransactionResult>(fsharpResult.ErrorValue);
                }

                var prevStatus = transaction.Status.ToString();
                transaction.MarkFunded();

                if (fraudResult is not null)
                    transaction.SetFraudOnLastEvent(fraudResult.Score, fraudResult.Level, fraudResult.RecommendedAction);

                // The distributed lock (WithLock) serializes funding, so a concurrency
                // conflict here is unexpected. Defensive retry: re-fetch the latest state
                // and re-apply the mutation. Idempotent — if a concurrent writer already
                // funded it, we treat that as success instead of adding a duplicate event.
                try
                {
                    await _repository.UpdateAsync(transaction);
                }
                catch (DbUpdateConcurrencyException)
                {
                    _logger.LogWarning(
                        "FundTransactionAsync concurrency retry for {TransactionId}",
                        command.TransactionId);
                    transaction = await _repository.GetByIdAsync(command.TransactionId);
                    if (transaction is null)
                        return Result.Failure<TransactionResult>("Transaction not found");

                    if (transaction.Status != TransactionStatus.Funded)
                    {
                        transaction.MarkFunded();
                        await _repository.UpdateAsync(transaction);
                    }
                }

                // Record funding in append-only ledger (§3)
                var fundingKobo = ToKobo(transaction.Amount);
                await CreateLedgerEntryAsync(transaction, LedgerEntryType.Funding, fundingKobo,
                    command.BuyerId, reason: "Buyer funded escrow");

                // Non-custodial escrow hold (§1, §4.3): when a hold-capable provider is active the
                // funds are reserved in the provider's escrow (not the platform's account), so a
                // dispute resolution can release/refund/split them via the outbox. Without a
                // hold-capable provider we fall back to the legacy settlement flow (no hold).
                if (_holdProvider is not null && transaction.PaymentProviderHoldId is null)
                {
                    var holdIdem = $"fund-hold-{transaction.Id:N}";
                    // For the mock/trust-account phase the buyer's funding-source identifier is the
                    // buyer account id; the real bank adapter resolves the actual payment token here.
                    var hold = await _holdProvider.PlaceHoldAsync(
                        transaction.BuyerId.ToString(), fundingKobo, transaction.Currency, holdIdem);
                    if (hold.Success && !string.IsNullOrWhiteSpace(hold.HoldId))
                    {
                        transaction.AttachEscrowHold(
                            hold.HoldId, transaction.BuyerId.ToString(), transaction.SellerId.ToString());
                        await _repository.UpdateAsync(transaction);
                        await CreateLedgerEntryAsync(transaction, LedgerEntryType.Hold, fundingKobo,
                            command.BuyerId, hold.HoldId, "Funds held in processor/bank escrow");
                    }
                    else
                    {
                        _logger.LogWarning(
                            "Hold placement failed during funding for {TxnRef}: {Reason} — continuing without a hold",
                            transaction.Reference, hold.Success ? "hold returned no id" : hold.ErrorMessage);
                    }
                }
                await NotifyAsync(transaction.BuyerId, "transaction.funded",
                    $"Transaction {transaction.Reference} has been funded");
                await _eventBus.PublishAsync(MakeEvent(transaction, "funded", command.BuyerId, prevStatus, fraudResult));

                return Result.Success(Map(transaction));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "FundTransactionAsync failed for transaction {TransactionId}: {Message}\n{FullException}",
                    command.TransactionId, ex.Message, ex.ToString());
                if (ex.InnerException is not null)
                    _logger.LogError(ex.InnerException, "Inner exception: {Message}\n{FullException}",
                        ex.InnerException.Message, ex.InnerException.ToString());

                _logger.LogWarning(
                    "FundTransaction context: TxnId={TxnId}, BuyerId={BuyerId}",
                    command.TransactionId, command.BuyerId);

                return Result.Failure<TransactionResult>(
                    "A database error occurred while funding this transaction. Please try again. " +
                    "If this persists, contact support with this reference.");
            }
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
        {
            var hasOverride = await _ruleOverrideService.HasEnabledOverrideAsync(
                (int)transaction.Status, "start_delivery");
            if (!hasOverride)
                return Result.Failure<TransactionResult>(fsharpResult.ErrorValue);
        }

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
        {
            var hasOverride = await _ruleOverrideService.HasEnabledOverrideAsync(
                (int)transaction.Status, "confirm_delivery");
            if (!hasOverride)
                return Result.Failure<TransactionResult>(fsharpResult.ErrorValue);
        }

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

            if (transaction.SellerId != command.ActorId && transaction.BuyerId != command.ActorId)
                return Result.Failure<TransactionResult>("Only the seller or buyer can release funds for this transaction");

            // Disbursements kill-switch check: halt all payouts
            if (await _killSwitchCheck.IsDisbursementsHaltedAsync())
                return Result.Failure<TransactionResult>(
                    "Fund release is temporarily paused due to system maintenance. Please try again later.");

            // Growth KYB check (§2b): If seller has hit ₦20M monthly volume without KYB,
            // pause payouts and prompt them to complete business verification.
            if (!await _kycStatusCheck.IsKybVerifiedAsync(transaction.SellerId))
            {
                var monthlySince = new DateTime(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1, 0, 0, 0, DateTimeKind.Utc);
                var monthlyVolume = await _repository.GetSellerTransactionVolumeAsync(transaction.SellerId, monthlySince);
                // Check if this release would push them over the threshold
                if (monthlyVolume + transaction.Amount > 20_000_000m)
                {
                    // Log admin alert when seller hits ₦20M Growth KYB threshold at payout time
                    _logger.LogWarning(
                        "GROWTH KYB PAYOUT BLOCKED for seller {SellerId}: monthly volume {MonthlyVolume:N0} + release {ReleaseAmount:N0} exceeds ₦20M limit. " +
                        "Transaction {TxnRef} payout blocked until KYB is completed.",
                        transaction.SellerId, monthlyVolume, transaction.Amount, transaction.Reference);

                    // Broadcast admin alert via notification service
                    try
                    {
                        await _notificationService.SendAsync(new SendNotificationCommand(
                            Guid.Empty, "growth.kyb.payout_blocked", "in-app", "admin-broadcast",
                            "⛔ Growth KYB Payout Blocked",
                            $"Seller {transaction.SellerId} payout blocked on transaction {transaction.Reference}. " +
                            $"Monthly volume ₦{monthlyVolume + transaction.Amount:N0} exceeds ₦20M limit without KYB."));
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Failed to send Growth KYB payout-blocked admin notification");
                    }

                    return Result.Failure<TransactionResult>(
                        "You have reached the ₦20,000,000 monthly transaction milestone. " +
                        "To continue receiving payouts, please complete KYB (Know Your Business) verification. " +
                        "Upload your business registration (CAC) or TIN documents in your seller dashboard. " +
                        "Payouts are temporarily paused until KYB is completed.");
                }
            }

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
            {
                var hasOverride = await _ruleOverrideService.HasEnabledOverrideAsync(
                    (int)transaction.Status, "release");
                if (!hasOverride)
                    return Result.Failure<TransactionResult>(fsharpResult.ErrorValue);
            }

            var prevStatus = transaction.Status.ToString();
            transaction.MarkReleased(command.SettlementRef);

            if (fraudResult is not null)
                transaction.SetFraudOnLastEvent(fraudResult.Score, fraudResult.Level, fraudResult.RecommendedAction);

            await _repository.UpdateAsync(transaction);

            // Check for split instructions — process multi-party release
            var splits = await _dbContext.SplitInstructions
                .Where(s => s.TransactionId == transaction.Id && s.Status == "Pending")
                .ToListAsync();

            if (splits.Count > 0)
            {
                // Calculate amounts for each split and process payouts
                foreach (var split in splits)
                {
                    split.CalculateAmount(transaction.Amount);
                    var splitKobo = (long)(split.Amount * 100);
                    var splitResult = await _settlementService.InitiatePayoutAsync(
                        split.BeneficiaryId, splitKobo, transaction.Currency,
                        $"{transaction.Reference}-SPLIT-{split.Id:N}");

                    if (splitResult.IsSuccess)
                    {
                        split.MarkProcessed();
                        await CreateLedgerEntryAsync(transaction, LedgerEntryType.Release,
                            -splitKobo, split.BeneficiaryId,
                            splitResult.Value!.TransferReference,
                            $"Split payout to beneficiary {split.BeneficiaryId:N}: {split.Label ?? split.Percentage + "%"}");
                    }
                    else
                    {
                        split.MarkFailed();
                        _logger.LogWarning(
                            "Split payout failed for {TxnRef} beneficiary {BenId}: {Reason}",
                            transaction.Reference, split.BeneficiaryId, splitResult.Error);
                    }
                }
                await _dbContext.SaveChangesAsync();
            }

            // Calculate remaining amount for the primary seller (after splits)
            var remainingAmount = transaction.Amount - splits.Sum(s => s.Amount);
            var primaryKobo = (long)(remainingAmount * 100);

            if (primaryKobo > 0)
            {
                // Seller payout applies the config-driven seller fee (snapshotted on the
                // linked payment link, SELLER_FEE_BPS registry fallback) so the actual
                // payout matches the SellerPayout quoted at link creation.
                var settlementResult = await _settlementService.InitiateSellerPayoutAsync(
                    transaction.SellerId, transaction.Id, primaryKobo, transaction.Currency, transaction.Reference);

                if (settlementResult.IsSuccess)
                {
                    transaction.MarkPayoutInitiated(settlementResult.Value!.TransferReference);
                    await _repository.UpdateAsync(transaction);

                    var feeKobo = settlementResult.Value!.FeeKobo ?? 0;
                    var netKobo = ToKobo(remainingAmount) - feeKobo;
                    await CreateLedgerEntryAsync(transaction, LedgerEntryType.Release,
                        -netKobo, transaction.SellerId,
                        settlementResult.Value!.TransferReference,
                        splits.Count > 0 ? "Funds released to seller (after splits)" : "Funds released to seller");

                    if (feeKobo > 0)
                    {
                        await CreateLedgerEntryAsync(transaction, LedgerEntryType.Fee,
                            -feeKobo, transaction.SellerId,
                            settlementResult.Value!.TransferReference,
                            PlatformFeeReasonFormatter.Format(settlementResult.Value));
                    }
                }
                else
                {
                    _logger.LogWarning(
                        "Settlement initiation failed for released transaction {TxnRef}: {Reason}",
                        transaction.Reference, settlementResult.Error);
                }
            }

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
            {
                var hasOverride = await _ruleOverrideService.HasEnabledOverrideAsync(
                    (int)transaction.Status, "cancel");
                if (!hasOverride)
                    return Result.Failure<TransactionResult>(fsharpResult.ErrorValue);
            }

            var prevStatus = transaction.Status.ToString();
            bool wasFunded = transaction.Status == TransactionStatus.Funded;
            if (wasFunded)
                transaction.MarkRefunded(command.Reason);
            else
                transaction.MarkCancelled(command.Reason);

            await _repository.UpdateAsync(transaction);

            // If funded, initiate refund settlement (§4)
            if (wasFunded)
            {
                var amountKobo = (long)(transaction.Amount * 100);
                var settlementResult = await _settlementService.InitiatePayoutAsync(
                    transaction.BuyerId, amountKobo, transaction.Currency, transaction.Reference);

                if (settlementResult.IsSuccess)
                {
                    transaction.MarkPayoutInitiated(settlementResult.Value!.TransferReference);
                    await _repository.UpdateAsync(transaction);

                    var refundKobo = ToKobo(transaction.Amount);
                    await CreateLedgerEntryAsync(transaction, LedgerEntryType.Refund,
                        -refundKobo, transaction.BuyerId,
                        settlementResult.Value!.TransferReference, "Funds refunded to buyer on cancel");
                }
                else
                {
                    _logger.LogWarning(
                        "Settlement initiation failed for cancelled transaction {TxnRef}: {Reason}",
                        transaction.Reference, settlementResult.Error);
                }
            }

            var eventType = wasFunded ? "refunded" : "cancelled";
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
            {
                var hasOverride = await _ruleOverrideService.HasEnabledOverrideAsync(
                    (int)transaction.Status, "refund");
                if (!hasOverride)
                    return Result.Failure<TransactionResult>(fsharpResult.ErrorValue);
            }

            var prevStatus = transaction.Status.ToString();
            transaction.MarkRefunded(command.Reason);
            await _repository.UpdateAsync(transaction);

            // Initiate refund settlement via Paystack Transfer (§4)
            var amountKobo = (long)(transaction.Amount * 100);
            var settlementResult = await _settlementService.InitiatePayoutAsync(
                transaction.BuyerId, amountKobo, transaction.Currency, transaction.Reference);

            if (settlementResult.IsSuccess)
            {
                transaction.MarkPayoutInitiated(settlementResult.Value!.TransferReference);
                await _repository.UpdateAsync(transaction);

                var refundKobo = ToKobo(transaction.Amount);
                await CreateLedgerEntryAsync(transaction, LedgerEntryType.Refund,
                    -refundKobo, transaction.BuyerId,
                    settlementResult.Value!.TransferReference, "Funds refunded to buyer");
            }
            else
            {
                _logger.LogWarning(
                    "Settlement initiation failed for refunded transaction {TxnRef}: {Reason}",
                    transaction.Reference, settlementResult.Error);
            }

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
            {
                var hasOverride = await _ruleOverrideService.HasEnabledOverrideAsync(
                    (int)transaction.Status, "release");
                if (!hasOverride)
                    return Result.Failure<TransactionResult>(fsharpResult.ErrorValue);
            }

            var prevStatus = transaction.Status.ToString();
            transaction.MarkReleased(settlementRef);
            await _repository.UpdateAsync(transaction);

            // Check for split instructions — process multi-party release
            var splits = await _dbContext.SplitInstructions
                .Where(s => s.TransactionId == transaction.Id && s.Status == "Pending")
                .ToListAsync();

            if (splits.Count > 0)
            {
                foreach (var split in splits)
                {
                    split.CalculateAmount(transaction.Amount);
                    var splitKobo = (long)(split.Amount * 100);
                    var splitResult = await _settlementService.InitiatePayoutAsync(
                        split.BeneficiaryId, splitKobo, transaction.Currency,
                        $"{transaction.Reference}-SPLIT-{split.Id:N}");

                    if (splitResult.IsSuccess)
                    {
                        split.MarkProcessed();
                        await CreateLedgerEntryAsync(transaction, LedgerEntryType.Release,
                            -splitKobo, split.BeneficiaryId,
                            splitResult.Value!.TransferReference,
                            $"Split payout to beneficiary {split.BeneficiaryId:N}: {split.Label ?? split.Percentage + "%"}");
                    }
                    else
                    {
                        split.MarkFailed();
                        _logger.LogWarning(
                            "Admin split payout failed for {TxnRef} beneficiary {BenId}: {Reason}",
                            transaction.Reference, split.BeneficiaryId, splitResult.Error);
                    }
                }
                await _dbContext.SaveChangesAsync();
            }

            var remainingAmount = transaction.Amount - splits.Sum(s => s.Amount);
            var primaryKobo = (long)(remainingAmount * 100);

            if (primaryKobo > 0)
            {
                // Admin release also applies the config-driven seller fee so the actual
                // payout matches the SellerPayout quoted at link creation.
                var settlementResult = await _settlementService.InitiateSellerPayoutAsync(
                    transaction.SellerId, transaction.Id, primaryKobo, transaction.Currency, transaction.Reference);

                if (settlementResult.IsSuccess)
                {
                    transaction.MarkPayoutInitiated(settlementResult.Value!.TransferReference);
                    await _repository.UpdateAsync(transaction);

                    var feeKobo = settlementResult.Value!.FeeKobo ?? 0;
                    var netKobo = ToKobo(remainingAmount) - feeKobo;
                    await CreateLedgerEntryAsync(transaction, LedgerEntryType.Release,
                        -netKobo, Guid.Empty,
                        settlementResult.Value!.TransferReference,
                        splits.Count > 0 ? "Admin funds released to seller (after splits)" : "Funds released by admin");

                    if (feeKobo > 0)
                    {
                        await CreateLedgerEntryAsync(transaction, LedgerEntryType.Fee,
                            -feeKobo, Guid.Empty,
                            settlementResult.Value!.TransferReference,
                            PlatformFeeReasonFormatter.Format(settlementResult.Value));
                    }
                }
                else
                {
                    _logger.LogWarning(
                        "Settlement initiation failed for admin-released transaction {TxnRef}: {Reason}",
                        transaction.Reference, settlementResult.Error);
                }
            }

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
            {
                var hasOverride = await _ruleOverrideService.HasEnabledOverrideAsync(
                    (int)transaction.Status, "cancel");
                if (!hasOverride)
                    return Result.Failure<TransactionResult>(fsharpResult.ErrorValue);
            }

            var prevStatus = transaction.Status.ToString();
            bool wasFunded = transaction.Status == TransactionStatus.Funded;
            if (wasFunded)
            {
                transaction.MarkRefunded(reason);

                var refundKobo = ToKobo(transaction.Amount);
                await CreateLedgerEntryAsync(transaction, LedgerEntryType.Refund,
                    -refundKobo, Guid.Empty, reason, "Funds refunded by admin");
            }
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
            {
                var hasOverride = await _ruleOverrideService.HasEnabledOverrideAsync(
                    (int)transaction.Status, "refund");
                if (!hasOverride)
                    return Result.Failure<TransactionResult>(fsharpResult.ErrorValue);
            }

            var prevStatus = transaction.Status.ToString();
            transaction.MarkRefunded(reason);
            await _repository.UpdateAsync(transaction);

            var refundKobo = ToKobo(transaction.Amount);
            await CreateLedgerEntryAsync(transaction, LedgerEntryType.Refund,
                -refundKobo, Guid.Empty, reason, "Funds refunded by admin");

            await NotifyAsync(transaction.BuyerId, "transaction.refunded",
                $"Transaction {transaction.Reference} has been refunded by admin");
            await _eventBus.PublishAsync(MakeEvent(transaction, "refunded", Guid.Empty, prevStatus));
            return Result.Success(Map(transaction));
        });
    }

    /// <summary>
    /// Updates a transaction to PayoutInitiated status after a successful Paystack transfer initiation.
    /// Called by AdminController after TransferService.InitiatePayoutAsync succeeds.
    /// </summary>
    public async Task<Result> MarkTransactionPayoutInitiated(Guid transactionId, string transferRef)
    {
        var transaction = await _repository.GetByIdAsync(transactionId);
        if (transaction is null)
            return Result.Failure("Transaction not found");            transaction.MarkPayoutInitiated(transferRef);
        await _repository.UpdateAsync(transaction);

        _logger.LogInformation(
            "Transaction {TxnId} ({Ref}) marked as PayoutInitiated with transfer ref {TransferRef}",
            transactionId, transaction.Reference, transferRef);
        return Result.Success();
    }

    /// <summary>
    /// Updates a transaction to PayoutSettled status after a Paystack webhook confirms the transfer succeeded.
    /// Records an append-only ledger entry for the settlement.
    /// </summary>
    public async Task<Result> MarkTransactionPayoutSettled(Guid transactionId)
    {
        var transaction = await _repository.GetByIdAsync(transactionId);
        if (transaction is null)
            return Result.Failure("Transaction not found");

        transaction.MarkPayoutSettled();
        await _repository.UpdateAsync(transaction);

        await CreateLedgerEntryAsync(transaction, LedgerEntryType.PayoutSettled, 0,
            Guid.Empty, transaction.PayoutTransferRef, "Payout confirmed by payment provider");

        _logger.LogInformation(
            "Transaction {TxnId} ({Ref}) marked as PayoutSettled",
            transactionId, transaction.Reference);
        return Result.Success();
    }

    /// <summary>
    /// Updates a transaction to PayoutFailed status after a Paystack webhook reports a transfer failure.
    /// Records an append-only ledger entry for the failure.
    /// </summary>
    public async Task<Result> MarkTransactionPayoutFailed(Guid transactionId, string reason)
    {
        var transaction = await _repository.GetByIdAsync(transactionId);
        if (transaction is null)
            return Result.Failure("Transaction not found");

        transaction.MarkPayoutFailed(reason);
        await _repository.UpdateAsync(transaction);

        await CreateLedgerEntryAsync(transaction, LedgerEntryType.PayoutFailed, 0,
            Guid.Empty, transaction.PayoutTransferRef, reason);

        _logger.LogWarning(
            "Transaction {TxnId} ({Ref}) marked as PayoutFailed: {Reason}",
            transactionId, transaction.Reference, reason);
        return Result.Success();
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
            {
                var hasOverride = await _ruleOverrideService.HasEnabledOverrideAsync(
                    (int)transaction.Status, "dispute");
                if (!hasOverride)
                    return Result.Failure<TransactionResult>(fsharpResult.ErrorValue);
            }

            var prevStatus = transaction.Status.ToString();
            transaction.OpenDispute(command.DisputeId);
            await _repository.UpdateAsync(transaction);
            await NotifyAsync(transaction.SellerId, "transaction.disputed",
                $"Transaction {transaction.Reference} has been disputed");
            await _eventBus.PublishAsync(MakeEvent(transaction, "disputed", command.ActorId, prevStatus));

            return Result.Success(Map(transaction));
        });
    }

    /// <summary>
    /// Computes the dispute bond via <see cref="IBondCalculator"/> (spec §5/§14) and enqueues a
    /// <see cref="PaymentOpType.BondHold"/> outbox operation (spec §9). The actual hold is placed
    /// asynchronously by the outbox executor against the hold-capable provider; the bond settlement
    /// path later reads the confirmed BondHold op to capture (frivolous) or release it.
    /// </summary>
    /// <returns>The computed bond amount in minor units, or 0 when no hold-capable escrow exists
    /// or the bond computes to zero (nothing was enqueued).</returns>
    public virtual async Task<Result<long>> PlaceDisputeBondAsync(
        Guid transactionId,
        Guid disputeId,
        Guid disputantId,
        int reputationScore,
        int completedDeals,
        int disputesRaisedLast30Days)
    {
        return await WithLock(transactionId, async () =>
        {
            var transaction = await _repository.GetByIdAsync(transactionId);
            if (transaction is null)
                return Result.Failure<long>("Transaction not found");

            // Without a hold-capable escrow there is nothing to place a bond against —
            // the legacy settlement flow simply has no bond leg (spec §4.3 fallback).
            if (transaction.PaymentProviderHoldId is null)
            {
                _logger.LogInformation(
                    "Bond hold for dispute {DisputeId} skipped — transaction {TxnId} has no escrow hold (provider not hold-capable at funding).",
                    disputeId, transactionId);
                return Result.Success(0L);
            }

            var bondAmount = _bondCalculator.CalculateBondAmount(
                ToKobo(transaction.Amount), reputationScore, completedDeals, disputesRaisedLast30Days);

            if (bondAmount <= 0)
            {
                _logger.LogInformation(
                    "Bond for dispute {DisputeId} computed to zero — skipping.", disputeId);
                return Result.Success(0L);
            }

            // Idempotency: at most one bond-hold op per dispute (a re-open/retry is a no-op).
            var idempotencyKey = $"bond-hold-{disputeId:N}";
            var existing = await _dbContext.PendingPaymentOperations
                .AnyAsync(o => o.DisputeId == disputeId && o.IdempotencyKey == idempotencyKey);
            if (existing)
            {
                _logger.LogInformation(
                    "Bond hold for dispute {DisputeId} already enqueued — skipping.", disputeId);
                return Result.Success(bondAmount);
            }

            var sourceToken = disputantId == transaction.BuyerId
                ? transaction.BuyerAccountToken
                : transaction.SellerAccountToken;
            if (string.IsNullOrWhiteSpace(sourceToken))
                sourceToken = disputantId.ToString();

            _dbContext.PendingPaymentOperations.Add(new PendingPaymentOperation(
                transactionId, PaymentOpType.BondHold,
                JsonSerializer.Serialize(new
                {
                    sourceAccountToken = sourceToken,
                    amountMinor = bondAmount,
                    currency = transaction.Currency
                }),
                idempotencyKey, disputeId));

            await _dbContext.SaveChangesAsync();

            _logger.LogInformation(
                "Enqueued bond hold of {Amount} {Currency} for dispute {DisputeId} on txn {TxnId} (disputant {DisputantId}).",
                bondAmount, transaction.Currency, disputeId, transactionId, disputantId);

            return Result.Success(bondAmount);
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
            {
                var hasOverride = await _ruleOverrideService.HasEnabledOverrideAsync(
                    (int)transaction.Status, "resolve_seller");
                if (!hasOverride)
                    return Result.Failure<TransactionResult>(fsharpResult.ErrorValue);
            }

            var prevStatus = transaction.Status.ToString();
            transaction.MarkReleased(command.SettlementRef);
            await _repository.UpdateAsync(transaction);

            // Route the actual money movement through the outbox (spec §9): release the full
            // held escrow to the seller as a CaptureSplit (buyer 0% / seller 100%). The background
            // executor runs it against the hold-capable provider and writes the capture ledger entry.
            EnqueueCaptureSplit(transaction, command.DisputeId, 0, ToKobo(transaction.Amount));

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
            {
                var hasOverride = await _ruleOverrideService.HasEnabledOverrideAsync(
                    (int)transaction.Status, "resolve_buyer");
                if (!hasOverride)
                    return Result.Failure<TransactionResult>(fsharpResult.ErrorValue);
            }

            var prevStatus = transaction.Status.ToString();
            transaction.MarkRefunded(command.Reason);
            await _repository.UpdateAsync(transaction);

            // Route the refund through the outbox (spec §9): return the full held escrow to the buyer.
            if (transaction.PaymentProviderHoldId is null)
            {
                _logger.LogWarning(
                    "Dispute refund for {TxnRef} skipped — no escrow hold exists (provider not hold-capable at funding)",
                    transaction.Reference);
            }
            else
            {
                var op = new PendingPaymentOperation(
                    transaction.Id, PaymentOpType.Refund,
                    JsonSerializer.Serialize(new
                    {
                        holdId = transaction.PaymentProviderHoldId,
                        amountMinor = ToKobo(transaction.Amount)
                    }),
                    $"resolve-buyer-{command.DisputeId:N}", command.DisputeId);
                _dbContext.PendingPaymentOperations.Add(op);
            }

            await _eventBus.PublishAsync(MakeEvent(transaction, "refunded", command.ActorId, prevStatus));
            return Result.Success(Map(transaction));
        });
    }

    /// <summary>
    /// Enqueues the outbox operation for a variable-percentage split ruling (spec §9 finalization).
    /// The executor captures the held escrow into two legs: buyer refund + seller payout. This is
    /// the single code path shared by full-seller, full-buyer splits and arbitrary bps splits.
    /// </summary>
    public async Task<Result<TransactionResult>> ResolveDisputeSplitAsync(
        Guid transactionId, Guid disputeId, Guid actorId, int buyerBps, int sellerBps)
    {
        return await WithLock(transactionId, async () =>
        {
            var transaction = await _repository.GetByIdAsync(transactionId);
            if (transaction is null)
                return Result.Failure<TransactionResult>("Transaction not found");

            if (transaction.DisputeId != disputeId)
                return Result.Failure<TransactionResult>("Dispute does not belong to this transaction");

            if (buyerBps + sellerBps != 10000)
                return Result.Failure<TransactionResult>("Split rulings require buyer + seller basis points to sum to 10000");

            var prevStatus = transaction.Status.ToString();
            transaction.MarkReleased($"SPLIT-{disputeId:N}"[..12].ToUpperInvariant());
            await _repository.UpdateAsync(transaction);

            var buyerRefund = ToKobo(transaction.Amount * buyerBps / 10000m);
            var sellerPayout = ToKobo(transaction.Amount) - buyerRefund;
            EnqueueCaptureSplit(transaction, disputeId, buyerRefund, sellerPayout);

            await _eventBus.PublishAsync(MakeEvent(transaction, "released", actorId, prevStatus));
            return Result.Success(Map(transaction));
        });
    }

    /// <summary>
    /// Builds and queues a CaptureSplit outbox row for the transaction's held escrow. No-ops with a
    /// warning when the transaction has no hold (provider was not hold-capable at funding). Ledger
    /// entries are written by the outbox executor, not here — decisions are never money movements.
    /// </summary>
    private void EnqueueCaptureSplit(Transaction transaction, Guid disputeId, long buyerRefundMinor, long sellerPayoutMinor)
    {
        if (transaction.PaymentProviderHoldId is null)
        {
            _logger.LogWarning(
                "Split/release for {TxnRef} skipped — no escrow hold exists (provider not hold-capable at funding)",
                transaction.Reference);
            return;
        }

        var op = new PendingPaymentOperation(
            transaction.Id, PaymentOpType.CaptureSplit,
            JsonSerializer.Serialize(new
            {
                holdId = transaction.PaymentProviderHoldId,
                sellerAccountToken = transaction.SellerAccountToken ?? string.Empty,
                buyerRefundMinor,
                sellerPayoutMinor
            }),
            $"resolve-{disputeId:N}", disputeId);

        _dbContext.PendingPaymentOperations.Add(op);
        _logger.LogInformation(
            "Enqueued CaptureSplit for {TxnRef}: buyer {Buyer}k / seller {Seller}k on hold {Hold}",
            transaction.Reference, buyerRefundMinor, sellerPayoutMinor, transaction.PaymentProviderHoldId);
    }

    // ── Ledger Entry Creation (§3, §17.2) ──────────────────────────

    /// <summary>
    /// Creates and persists an append-only ledger entry for a money movement.
    /// The balance is computed as the running balance for this transaction.
    /// 
    /// If the ledger_entries table doesn't exist (42P01), the entry is skipped
    /// with a critical log warning — the primary transaction operation still succeeds.
    /// This is a defense-in-depth measure: the table is bootstrapped at startup via
    /// Program.cs, but if bootstrapping ever fails, we degrade gracefully rather than
    /// blocking all money-movement operations.
    /// </summary>
    private async Task CreateLedgerEntryAsync(
        Transaction transaction,
        LedgerEntryType entryType,
        long amountKobo,
        Guid actorId,
        string? externalReference = null,
        string? reason = null)
    {
        try
        {
            // Compute running balance: sum all existing entries + this amount
            var existingEntries = await _repository.GetLedgerEntriesAsync(transaction.Id);
            var balanceKobo = existingEntries.Sum(e => e.AmountKobo) + amountKobo;

            var entry = new LedgerEntry(
                transaction.Id,
                entryType,
                amountKobo,
                balanceKobo,
                actorId,
                externalReference,
                reason);

            await _repository.AddLedgerEntryAsync(entry);

            _logger.LogDebug(
                "Ledger entry created: Txn={TxnRef}, Type={EntryType}, Amount={AmountKobo}k, Balance={BalanceKobo}k",
                transaction.Reference, entryType, amountKobo, balanceKobo);
        }
        catch (PostgresException ex) when (ex.SqlState == "42P01")
        {
            _logger.LogCritical(ex,
                "LEDGER TABLE MISSING: escrow.ledger_entries does not exist. " +
                "The transaction {TxnRef} ({TxnId}) operation succeeded but the ledger entry was NOT recorded. " +
                "Run EF migrations or restart the application to bootstrap the table. " +
                "EntryType={EntryType}, Amount={AmountKobo}k, Actor={ActorId}",
                transaction.Reference, transaction.Id, entryType, amountKobo, actorId);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException pgex && pgex.SqlState == "42P01")
        {
            _logger.LogCritical(ex,
                "LEDGER TABLE MISSING: escrow.ledger_entries does not exist (via DbUpdateException). " +
                "The transaction {TxnRef} ({TxnId}) operation succeeded but the ledger entry was NOT recorded. " +
                "Run EF migrations or restart the application to bootstrap the table. " +
                "EntryType={EntryType}, Amount={AmountKobo}k, Actor={ActorId}",
                transaction.Reference, transaction.Id, entryType, amountKobo, actorId);
        }
    }

    /// <summary>
    /// Shortcut to convert decimal amount to kobo (long) for ledger entries.
    /// Existing decimal fields are kept per the spec's open question about
    /// migrating to integer kobo — this helper ensures new ledger code uses
    /// bigint kobo regardless of the eventual migration decision.
    /// </summary>
    private static long ToKobo(decimal amount)
    {
        try { return (long)(amount * 100); }
        catch (OverflowException) { return long.MaxValue; }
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

    /// <summary>
    /// Computes the user-facing status string.
    /// Refunded/released transactions NEVER surface the internal payout states
    /// (PayoutInitiated/PayoutSettled/PayoutFailed) — a funded transaction that was
    /// cancelled and refunded must read "Refunded" even while the refund payout is
    /// settling in the background, and a released one must read "Released". The raw
    /// Status is kept in the DB for internal payout processing (webhooks, retries,
    /// admin payout dashboards).
    /// The state -> headline mapping lives in the F# state machine
    /// (Workflows.displayStatusByCode) as the source of truth for the mapping, so
    /// webhook-driven payout transitions can never regress the headline. Refund lineage
    /// resolves first because refund payouts are initiated directly (the F# machine has
    /// no InitiatePayout from Refunded); ReleasedAt/RefundedAt are the authoritative
    /// markers for which money-state a raw payout status belongs to.
    /// </summary>
    private static string ComputeDisplayStatus(Transaction t, DeliveryBrief? delivery = null)
    {
        if (t.RefundedAt is not null)
            return Workflows.displayStatusByCode((int)TransactionStatus.Refunded);

        if (t.ReleasedAt is not null)
            return Workflows.displayStatusByCode((int)TransactionStatus.Released);

        // Base resolution via the F# machine — includes the payout-lineage invariant
        // (PayoutInitiated/PayoutSettled/PayoutFailed surface as "Released").
        var baseStatus = Workflows.displayStatusByCode((int)t.Status);

        if (delivery is not null
            && delivery.Status is DeliveryStatus.DispatchConfirmed
                or DeliveryStatus.InTransit
                or DeliveryStatus.DeliveryCallInProgress
                or DeliveryStatus.RiderArrived
                or DeliveryStatus.DeliveryConfirmed
                or DeliveryStatus.DeliveryOverdue
            && (t.Status == TransactionStatus.Funded || t.Status == TransactionStatus.InProgress))
        {
            return "Dispatched";
        }

        return baseStatus;
    }

    /// <summary>
    /// True when the money-state is final and no further user action is possible.
    /// Payout states are terminal — they follow a release/refund and are only moved
    /// by webhooks, never by users.
    /// </summary>
    private static bool IsTerminal(TransactionStatus s) => s is
        TransactionStatus.Released or TransactionStatus.Refunded or
        TransactionStatus.Cancelled or TransactionStatus.PayoutInitiated or
        TransactionStatus.PayoutSettled or TransactionStatus.PayoutFailed;

    /// <summary>
    /// Status-level action capabilities (role-agnostic; the F# state machine is the
    /// source of truth for which transitions a status allows). Clients combine these
    /// with their own buyer/seller role checks — they never hardcode status lists.
    /// </summary>
    /// <summary>
    /// True when the buyer can confirm delivery right now — the delivery must be at RiderArrived
    /// (the rider-arrival call has announced the buyer's 6-digit code). Matches
    /// DeliveryRecord.CanConfirmDeliveryNow so list/detail DTOs can expose a Confirm quick action
    /// without the client fetching the delivery record.
    /// </summary>
    private static bool CanConfirmDelivery(DeliveryBrief? delivery) => delivery is not null &&
        delivery.Status is DeliveryStatus.RiderArrived;

    private static (bool CanCancel, bool CanDispute, bool CanFund, bool CanRelease, bool CanDispatch)
        Capabilities(TransactionStatus s) => (
            CanCancel: s is TransactionStatus.Created or TransactionStatus.AwaitingFunding or TransactionStatus.Funded,
            // Dispute is ONLY available after a successful delivery (Delivered). It must never
            // show before the item was shipped (Funded) or while it is in transit (InProgress).
            CanDispute: s == TransactionStatus.Delivered,
            CanFund: s == TransactionStatus.AwaitingFunding,
            CanRelease: s == TransactionStatus.Delivered,
            CanDispatch: s == TransactionStatus.Funded);

    private static TransactionResult Map(Transaction t, DeliveryBrief? delivery = null)
    {
        var displayStatus = ComputeDisplayStatus(t, delivery);
        var caps = Capabilities(t.Status);

        return new TransactionResult(
            t.Id, t.Reference, t.Status.ToString(),
            t.Amount, t.Currency, t.Description,
            t.CreatedAt, t.FundedAt, t.DeliveredAt, t.ReleasedAt)
        {
            BuyerId = t.BuyerId,
            SellerId = t.SellerId,
            DeliveryFee = t.DeliveryFee,
            SellerFeeBps = t.SellerFeeBps,
            EscrowAmount = t.EscrowAmount,
            DisplayStatus = displayStatus,
            IsTerminal = IsTerminal(t.Status),
            CanCancel = caps.CanCancel,
            CanDispute = caps.CanDispute,
            CanFund = caps.CanFund,
            CanRelease = caps.CanRelease,
            CanDispatch = caps.CanDispatch,
            CanConfirmDelivery = CanConfirmDelivery(delivery),
            DeliveryStatus = delivery?.Status.ToString(),
            RiderName = delivery?.RiderName,
            RiderPhone = delivery?.RiderPhone,
            SponsorUserId = t.SponsorUserId,
            DelegationId = t.DelegationId,
            CreatedByUserId = t.CreatedByUserId,
        };
    }

    private static TransactionDetailResult MapDetail(Transaction t, DeliveryBrief? delivery = null)
    {
        // Compute display status: refunded/released transactions always read as
        // "Refunded"/"Released" (never the internal payout states); otherwise, if a
        // delivery record exists and has progressed beyond AwaitingDispatch, show
        // "Dispatched" for transactions still in Funded or InProgress state.
        // IMPORTANT: delivery.Status == AwaitingDispatch means either no delivery record exists
        // or delivery hasn't been submitted yet — never show "Dispatched" in that case.
        var displayStatus = ComputeDisplayStatus(t, delivery);

        var eventResults = new List<EventResult>(t.Events.Count);
        foreach (var ev in t.Events)
        {
            eventResults.Add(new EventResult(
                ev.Id, ev.FromStatus.ToString(), ev.ToStatus.ToString(),
                ev.ActorId, ev.Reason, ev.CreatedAt));
        }

        var caps = Capabilities(t.Status);

        return new TransactionDetailResult(
            t.Id, t.Reference, t.Status.ToString(),
            t.Amount, t.Currency, t.Description, t.TimelineDays,
            t.BuyerId, t.SellerId, t.CreatedAt,
            t.FundedAt, t.DeliveredAt, t.ReleasedAt,
            t.CancelledAt, t.RefundedAt, t.DisputeId,
            eventResults,
            t.DeliveryFee, t.SellerFeeBps, t.EscrowAmount)
        {
            DisplayStatus = displayStatus,
            PayoutTransferRef = t.PayoutTransferRef,
            PayoutSettledAt = t.PayoutSettledAt,
            PayoutFailedReason = t.PayoutFailedReason,
            IsTerminal = IsTerminal(t.Status),
            CanCancel = caps.CanCancel,
            CanDispute = caps.CanDispute,
            CanFund = caps.CanFund,
            CanRelease = caps.CanRelease,
            CanDispatch = caps.CanDispatch,
            CanConfirmDelivery = CanConfirmDelivery(delivery),
            // Delivery info for admin ops / cross-surface display
            DeliveryStatus = delivery?.Status.ToString(),
            RiderName = delivery?.RiderName,
            RiderPhone = delivery?.RiderPhone,
            SponsorUserId = t.SponsorUserId,
            DelegationId = t.DelegationId,
            CreatedByUserId = t.CreatedByUserId,
        };
    }
}

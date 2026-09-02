using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PayGuard.Payments.Application;
using PayGuard.Payments.Domain;
using PayGuard.Shared.Abstractions;
using PayGuard.Shared.DTOs;
using PayGuard.Shared.Events;
using PayGuard.Shared.Extensions;

namespace PayGuard.Payments.Infrastructure;

public class PaymentLinkService
{
    private readonly IPaymentLinkRepository _repository;
    private readonly IEventBus _eventBus;
    private readonly string _signingKey;
    private readonly ILogger<PaymentLinkService> _logger;
    private readonly AdapterConfigurationProvider _configProvider;

    private static readonly TimeSpan DefaultExpiry = TimeSpan.FromDays(7);

    // Config registry keys for platform fees (basis points). 100 bps = 1%.
    private const string BuyerFeeBpsKey = "BUYER_FEE_BPS";
    private const string SellerFeeBpsKey = "SELLER_FEE_BPS";
    private const int DefaultFeeBps = 100; // 1% fallback

    // Token collisions are astronomically unlikely (random 128-bit nonce), but
    // a duplicate-key error on the unique Token index must not surface as a 500.
    private const int MaxTokenCollisionRetries = 3;

    public PaymentLinkService(
        IPaymentLinkRepository repository,
        IEventBus eventBus,
        Microsoft.Extensions.Configuration.IConfiguration configuration,
        AdapterConfigurationProvider configProvider,
        ILogger<PaymentLinkService> logger)
    {
        _repository = repository;
        _eventBus = eventBus;
        _signingKey = configuration["PaymentLink:SigningKey"]
            ?? configuration["Jwt:Secret"]
            ?? "payguard-link-default-dev-key-change-in-production";
        _configProvider = configProvider;
        _logger = logger;
    }

    /// <summary>
    /// Reads the current platform fee rates (bps) from the config registry,
    /// falling back to 100 bps (1%) when unset or invalid.
    /// </summary>
    private async Task<(int buyerBps, int sellerBps)> GetFeeRatesAsync()
    {
        var buyerBps = await _configProvider.GetIntAsync(BuyerFeeBpsKey, DefaultFeeBps);
        var sellerBps = await _configProvider.GetIntAsync(SellerFeeBpsKey, DefaultFeeBps);
        return (Math.Clamp(buyerBps, 0, 10000), Math.Clamp(sellerBps, 0, 10000));
    }

    public virtual async Task<Result<PaymentLinkResult>> CreateLinkAsync(CreatePaymentLinkCommand command)
    {
        if (command.Quantity <= 0)
            return Result.Failure<PaymentLinkResult>("Quantity must be greater than zero");

        if (command.UnitPrice <= 0)
            return Result.Failure<PaymentLinkResult>("Unit price must be greater than zero");

        if (string.IsNullOrWhiteSpace(command.DetailedDescription) || command.DetailedDescription.Length < 10)
            return Result.Failure<PaymentLinkResult>("Detailed description must be at least 10 characters describing the item");

        // Buyer lock is required — every link must be tied to a specific buyer
        if (!command.LockedBuyerId.HasValue)
            return Result.Failure<PaymentLinkResult>("A buyer must be locked to this payment link");

        var expiry = command.ExpiresAt ?? DateTime.UtcNow.Add(DefaultExpiry);
        if (expiry <= DateTime.UtcNow)
            return Result.Failure<PaymentLinkResult>("Expiry must be in the future");

        // Snapshot the current fee rates from the config registry at link
        // creation so the fee quoted to the buyer is the fee actually charged,
        // even if the registry rate changes later.
        var (buyerBps, sellerBps) = await GetFeeRatesAsync();

        // Generate an HMAC token that cryptographically embeds buyer+seller IDs
        // plus a random nonce (unique per link). The Token column is a unique
        // index; on the astronomically-unlikely event of a nonce collision the
        // insert throws a duplicate-key DbUpdateException, so we regenerate the
        // token (fresh nonce) and retry instead of surfacing a 500.
        PaymentLink? link = null;
        for (var attempt = 1; attempt <= MaxTokenCollisionRetries; attempt++)
        {
            var hmacToken = PaymentLink.GenerateHmacToken(
                command.LockedBuyerId.Value,
                command.SellerUserId,
                _signingKey);

            link = new PaymentLink(
                command.SellerUserId,
                command.Description,
                command.DetailedDescription,
                command.Category,
                command.Quantity,
                command.UnitPrice,
                command.Currency,
                expiry,
                command.InspectionWindowHours,
                command.ImageUrls,
                lockedBuyerId: command.LockedBuyerId,
                preGeneratedToken: hmacToken,
                deliveryFee: command.DeliveryFee,
                buyerFeeBps: buyerBps,
                sellerFeeBps: sellerBps);

            try
            {
                await _repository.AddAsync(link);
                break;
            }
            catch (DbUpdateException ex) when (IsTokenUniqueViolation(ex) && attempt < MaxTokenCollisionRetries)
            {
                _logger.LogWarning(ex,
                    "Payment link token collision on attempt {Attempt}/{Max}; retrying with a fresh nonce",
                    attempt, MaxTokenCollisionRetries);
            }
        }

        // Publish payment-link.created event. `link!` is safe: the loop only
        // exits after a successful AddAsync (final-failure rethrows instead).
        await PublishEventAsync("payment-link.created", link!);

        _logger.LogInformation(
            "Payment link created: {LinkId}, Seller={SellerId}, Buyer={BuyerId}, Amount={Amount}, Fee={Fee}",
            link!.Id, link.SellerUserId, link.LockedBuyerId, link.EscrowAmount, link.TotalFee);

        return Result.Success(Map(link));
    }

    public virtual async Task<Result<PaymentLinkResult>> GetLinkAsync(string token)
    {
        var link = await _repository.GetByTokenAsync(token);
        if (link is null)
            return Result.Failure<PaymentLinkResult>("Payment link not found");

        // Record view
        link.RecordView();
        await _repository.UpdateAsync(link);

        // Publish payment-link.viewed event
        await PublishEventAsync("payment-link.viewed", link);

        return Result.Success(Map(link));
    }

    public async Task<Result<PaymentLinkResult>> GetLinkByIdAsync(Guid id)
    {
        var link = await _repository.GetByIdAsync(id);
        if (link is null)
            return Result.Failure<PaymentLinkResult>("Payment link not found");

        return Result.Success(Map(link));
    }

    public virtual async Task<Result<PaymentLinkResult>> RedeemLinkAsync(string token, Guid buyerUserId, Guid transactionId)
    {
        var link = await _repository.GetByTokenAsync(token);
        if (link is null)
            return Result.Failure<PaymentLinkResult>("Payment link not found");

        if (!link.ValidateToken(token))
            return Result.Failure<PaymentLinkResult>("Invalid payment link token");

        if (!link.IsRedeemable)
            return Result.Failure<PaymentLinkResult>(
                link.IsExpired ? "This payment link has expired" : "This payment link has already been used");

        link.MarkRedeemed(buyerUserId, transactionId);
        await _repository.UpdateAsync(link);

        _logger.LogInformation(
            "Payment link redeemed: {LinkId}, Buyer={BuyerId}, Transaction={TransactionId}",
            link.Id, buyerUserId, transactionId);

        return Result.Success(Map(link));
    }

    public virtual async Task<Result> CancelLinkAsync(Guid id, Guid userId)
    {
        var link = await _repository.GetByIdAsync(id);
        if (link is null)
            return Result.Failure("Payment link not found");

        if (link.SellerUserId != userId)
            return Result.Failure("Only the seller who created this link can cancel it");

        link.Cancel();
        await _repository.UpdateAsync(link);

        _logger.LogInformation("Payment link cancelled: {LinkId}", link.Id);

        return Result.Success();
    }

    /// <summary>
    /// Buyer declines an active payment link, marking it Cancelled so the seller
    /// sees the declined status on their payment-links screen.
    /// Only the locked buyer may decline; the seller cannot decline their own link.
    /// </summary>
    public virtual async Task<Result> DeclineLinkAsync(string token, Guid buyerUserId)
    {
        var link = await _repository.GetByTokenAsync(token);
        if (link is null)
            return Result.Failure("Payment link not found");

        if (link.SellerUserId == buyerUserId)
            return Result.Failure("You cannot decline your own payment link");

        // Only the locked buyer may decline (§4 buyer lock)
        var lockedBuyerId = link.LockedBuyerId;
        if (lockedBuyerId.HasValue && lockedBuyerId.Value != buyerUserId)
            return Result.Failure("This payment link is not provisioned for you");

        if (!link.IsRedeemable)
            return Result.Failure(
                link.IsExpired ? "This payment link has expired" : "This payment link has already been used");

        link.Cancel();
        await _repository.UpdateAsync(link);

        _logger.LogInformation(
            "Payment link declined by buyer: {LinkId}, Buyer={BuyerId}, Seller={SellerId}",
            link.Id, buyerUserId, link.SellerUserId);

        return Result.Success();
    }

    public virtual async Task<Result> ExtendLinkExpiryAsync(Guid id, Guid userId, TimeSpan extension)
    {
        var link = await _repository.GetByIdAsync(id);
        if (link is null)
            return Result.Failure("Payment link not found");

        if (link.SellerUserId != userId)
            return Result.Failure("Only the seller who created this link can extend it");

        if (link.Status != PaymentLinkStatus.Active)
            return Result.Failure("Only active payment links can have their expiry extended");

        link.ExtendExpiry(extension);
        await _repository.UpdateAsync(link);

        _logger.LogInformation(
            "Payment link expiry extended: {LinkId}, NewExpiry={Expiry}", link.Id, link.ExpiresAt);

        return Result.Success();
    }

    public virtual async Task<Result<IReadOnlyList<PaymentLinkListItemResult>>> GetSellerLinksAsync(
        Guid sellerUserId, PaymentLinkStatus? status = null)
    {
        var links = await _repository.GetBySellerAsync(sellerUserId, status);
        return Result.Success<IReadOnlyList<PaymentLinkListItemResult>>(
            links.Select(MapListItem).ToList());
    }

    public virtual async Task<Result<PaymentLinkAnalyticsResult>> GetAnalyticsAsync(Guid sellerUserId)
    {
        var links = await _repository.GetBySellerAsync(sellerUserId);
        var activeLinks = links.Count(l => l.Status == PaymentLinkStatus.Active && !l.IsExpired);
        var usedLinks = links.Count(l => l.Status == PaymentLinkStatus.Used);
        var expiredLinks = links.Count(l => l.Status == PaymentLinkStatus.Expired || l.IsExpired);
        var totalViews = links.Sum(l => l.ViewCount);
        var totalConversions = usedLinks;
        var conversionRate = totalViews > 0 ? (double)totalConversions / totalViews * 100 : 0;
        var totalVolume = links.Where(l => l.Status == PaymentLinkStatus.Used).Sum(l => l.EscrowAmount);
        var totalFees = links.Where(l => l.Status == PaymentLinkStatus.Used).Sum(l => l.TotalFee);

        return Result.Success(new PaymentLinkAnalyticsResult(
            links.Count, activeLinks, usedLinks, expiredLinks,
            totalViews, totalConversions, conversionRate, totalVolume, totalFees));
    }

    /// <summary>
    /// Returns the locked buyer ID for a payment link token (§4 access check).
    /// Uses a dedicated query that does NOT record a view or publish events.
    /// </summary>
    public virtual async Task<Guid?> GetLockedBuyerIdAsync(string token)
    {
        return await _repository.GetLockedBuyerByTokenAsync(token);
    }

    /// <summary>
    /// Returns a fee preview — seller's payout calculation without creating a link.
    /// Delivery fee (if provided) is exempt from the platform charge.
    /// Uses the supplied bps rates (default 100 bps = 1%); callers wanting the
    /// live registry rates should use <see cref="GetFeePreviewAsync"/>.
    /// </summary>
    public static FeePreviewResult GetFeePreview(
        decimal unitPrice, int quantity, string currency, decimal deliveryFee = 0,
        int buyerFeeBps = DefaultFeeBps, int sellerFeeBps = DefaultFeeBps)
    {
        deliveryFee = Math.Max(deliveryFee, 0);
        buyerFeeBps = Math.Clamp(buyerFeeBps, 0, 10000);
        sellerFeeBps = Math.Clamp(sellerFeeBps, 0, 10000);
        var escrowAmount = unitPrice * quantity;
        var buyerFee = escrowAmount * (buyerFeeBps / 10000m);
        var totalPrice = escrowAmount + buyerFee + deliveryFee; // delivery fee not charged platform fee
        var sellerFee = escrowAmount * (sellerFeeBps / 10000m);
        var sellerPayout = (escrowAmount - sellerFee) + deliveryFee; // seller keeps all delivery fee
        var totalFee = buyerFee + sellerFee;

        return new FeePreviewResult(escrowAmount, buyerFee, totalPrice, sellerFee, sellerPayout, totalFee, currency,
            DeliveryFee: deliveryFee,
            SellerPayoutAfterDelivery: sellerPayout);
    }

    /// <summary>
    /// Fee preview using the live BUYER_FEE_BPS / SELLER_FEE_BPS rates from the
    /// config registry (1% fallback).
    /// </summary>
    public async Task<FeePreviewResult> GetFeePreviewAsync(
        decimal unitPrice, int quantity, string currency, decimal deliveryFee = 0)
    {
        var (buyerBps, sellerBps) = await GetFeeRatesAsync();
        return GetFeePreview(unitPrice, quantity, currency, deliveryFee, buyerBps, sellerBps);
    }

    /// <summary>
    /// Marks a payment link as paid after its associated escrow transaction is funded via webhook.
    /// Looks up the link by the escrow transaction ID.
    /// </summary>
    public async Task<Result> MarkLinkAsPaidByTransactionAsync(Guid transactionId)
    {
        var link = await _repository.GetByTransactionIdAsync(transactionId);
        if (link is null)
            return Result.Success(); // Not a payment link transaction — nothing to do

        if (link.Status != PaymentLinkStatus.Used)
        {
            _logger.LogDebug(
                "Payment link {LinkId} for transaction {TxnId} has status {Status}, not marking as paid",
                link.Id, transactionId, link.Status);
            return Result.Success();
        }

        link.MarkPaid();
        await _repository.UpdateAsync(link);

        // Publish payment-link.paid event
        await PublishEventAsync("payment-link.paid", link);

        _logger.LogInformation(
            "Payment link marked as paid: {LinkId}, Transaction={TxnId}",
            link.Id, transactionId);

        return Result.Success();
    }

    /// <summary>
    /// Cancels a payment link whose linked escrow transaction was cancelled, so a
    /// cancelled transaction can never leave a live (redeemable/payable) link behind.
    /// Only a redeemed-but-unpaid link is cancelled — a paid link's transaction can
    /// never be cancelled (funded escrows go through refund/dispute instead), and an
    /// Active link has no transaction yet. No-op (success) when there is no matching
    /// link or it is already in a terminal state.
    /// </summary>
    public virtual async Task<Result> CancelLinkByTransactionAsync(Guid transactionId, string? reason = null)
    {
        var link = await _repository.GetByTransactionIdAsync(transactionId);
        if (link is null)
            return Result.Success(); // Not a payment-link transaction — nothing to do

        if (link.Status != PaymentLinkStatus.Used || link.PaidAt.HasValue)
        {
            _logger.LogDebug(
                "Payment link {LinkId} for transaction {TxnId} has status {Status}, not cancelling",
                link.Id, transactionId, link.Status);
            return Result.Success();
        }

        link.Cancel();
        await _repository.UpdateAsync(link);

        _logger.LogInformation(
            "Payment link {LinkId} cancelled because its transaction {TxnId} was cancelled ({Reason})",
            link.Id, transactionId, string.IsNullOrWhiteSpace(reason) ? "no reason" : reason);

        return Result.Success();
    }

    /// <summary>
    /// Returns ALL payment links across all sellers with pagination (admin use only).
    /// </summary>
    public virtual async Task<Result<AdminPagedResponse<PaymentLinkListItemResult>>> GetAllLinksAsync(int page, int pageSize)
    {
        var (items, total) = await _repository.GetAllAsync(page, pageSize);
        return Result.Success(new AdminPagedResponse<PaymentLinkListItemResult>(
            page, pageSize, total, items.Select(MapListItem).ToList()));
    }

    /// <summary>
    /// Returns global analytics across ALL payment links (admin use only).
    /// </summary>
    public virtual async Task<Result<PaymentLinkAnalyticsResult>> GetGlobalAnalyticsAsync()
    {
        var (all, _) = await _repository.GetAllAsync(1, int.MaxValue);
        var list = all.ToList();
        var active = list.Count(l => l.Status == PaymentLinkStatus.Active && !l.IsExpired);
        var used = list.Count(l => l.Status == PaymentLinkStatus.Used);
        var expired = list.Count(l => l.Status == PaymentLinkStatus.Expired || l.IsExpired);
        var totalViews = list.Sum(l => l.ViewCount);
        var conversionRate = totalViews > 0 ? (double)used / totalViews * 100 : 0;
        var totalVolume = list.Where(l => l.Status == PaymentLinkStatus.Used).Sum(l => l.EscrowAmount);
        var totalFees = list.Where(l => l.Status == PaymentLinkStatus.Used).Sum(l => l.TotalFee);

        return Result.Success(new PaymentLinkAnalyticsResult(
            list.Count, active, used, expired,
            totalViews, used, conversionRate, totalVolume, totalFees));
    }

    /// <summary>
    /// Processes expired payment links — marks them as expired and publishes events.
    /// Called periodically by a background service.
    /// </summary>
    public async Task ProcessExpiredLinksAsync()
    {
        var expired = await _repository.GetExpiredLinksAsync();
        foreach (var link in expired)
        {
            link.MarkExpired();
            await _repository.UpdateAsync(link);

            _logger.LogInformation(
                "Payment link auto-expired: {LinkId}, Seller={SellerId}",
                link.Id, link.SellerUserId);
        }
    }

    /// <summary>
    /// True when the DbUpdateException is a duplicate-key violation on the unique
    /// payment-link Token index (Npgsql PostgresException 23505). Matches on both
    /// the structured SqlState/ConstraintName and the message text for robustness
    /// across Npgsql versions (and test doubles).
    /// </summary>
    private static bool IsTokenUniqueViolation(DbUpdateException ex)
    {
        var inner = ex.InnerException;
        while (inner is not null)
        {
            if (inner is Npgsql.PostgresException pg && pg.SqlState == "23505"
                && pg.ConstraintName?.Contains("IX_payment_links_Token", StringComparison.OrdinalIgnoreCase) == true)
                return true;
            if (inner.Message.Contains("IX_payment_links_Token", StringComparison.OrdinalIgnoreCase))
                return true;
            inner = inner.InnerException;
        }
        return false;
    }

    private async Task PublishEventAsync(string eventType, PaymentLink link)
    {
        try
        {
            var message = new PaymentLinkEventMessage(
                link.Id, link.SellerUserId, link.BuyerUserId, link.TransactionId,
                link.EscrowAmount, link.Currency, link.TotalFee,
                eventType, link.Status.ToString(), DateTime.UtcNow);

            await _eventBus.PublishAsync(message);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to publish payment link event {EventType}", eventType);
        }
    }

    private static PaymentLinkResult Map(PaymentLink l) => new(
        l.Id, l.SellerUserId, l.Description, l.DetailedDescription, l.Category,
        l.InspectionWindowHours, l.Quantity, l.UnitPrice,
        l.EscrowAmount, l.BuyerFee, l.TotalPrice,
        l.SellerFee, l.SellerPayout, l.TotalFee,
        l.Currency, l.Status.ToString(),
        $"/pay/{l.Token}", l.ViewCount,
        l.CreatedAt, l.ExpiresAt,
        l.BuyerUserId, l.TransactionId, l.PaidAt,
        ImageUrls: l.ImageUrls.Count > 0 ? l.ImageUrls : null,
        DeliveryFee: l.DeliveryFee,
        SellerFeeBps: l.SellerFeeBps);

    private static PaymentLinkListItemResult MapListItem(PaymentLink l) => new(
        l.Id, l.Description, l.Category, l.TotalPrice, l.EscrowAmount, l.Currency,
        l.Status.ToString(), l.ViewCount,
        l.CreatedAt, l.ExpiresAt,
        l.TransactionId, l.PaidAt,
        $"/pay/{l.Token}",
        DeliveryFee: l.DeliveryFee);
}

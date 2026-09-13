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
    private readonly ILogger<PaymentLinkService> _logger;
    private readonly AdapterConfigurationProvider _configProvider;
    private readonly PaymentLinksOptions? _paymentLinksOptions;

    private static readonly TimeSpan DefaultDirectedExpiry = TimeSpan.FromDays(7);

    // Open-link governance (EscrowID_Hardening §5.3): OPEN links default to a shorter
    // expiry and are capped at a maximum lifetime regardless of the requested value.
    private const string OpenLinkEnabledKey = "ESCROW_LINK_OPEN_ENABLED";
    private const string OpenLinkDefaultHoursKey = "ESCROW_LINK_OPEN_DEFAULT_HOURS";
    private const string OpenLinkMaxHoursKey = "ESCROW_LINK_OPEN_MAX_HOURS";
    private const bool OpenLinkEnabledDefault = true;
    private const int OpenLinkDefaultHours = 24;   // shorter default than directed (7 days)
    private const int OpenLinkMaxHours = 168;      // 7-day hard ceiling for OPEN links

    // Config registry keys for platform fees (basis points). 100 bps = 1%.
    private const string BuyerFeeBpsKey = "BUYER_FEE_BPS";
    private const string SellerFeeBpsKey = "SELLER_FEE_BPS";
    private const int DefaultFeeBps = 100; // 1% fallback

    // Token collisions are astronomically unlikely (random 256-bit token), but
    // a duplicate-key error on the unique Token/TokenHash indexes must not surface
    // as a 500.
    private const int MaxTokenCollisionRetries = 3;

    public PaymentLinkService(
        IPaymentLinkRepository repository,
        IEventBus eventBus,
        Microsoft.Extensions.Configuration.IConfiguration configuration,
        AdapterConfigurationProvider configProvider,
        ILogger<PaymentLinkService> logger,
        PayGuard.Payments.PaymentLinksOptions? paymentLinksOptions = null)
    {
        _repository = repository;
        _eventBus = eventBus;
        _configProvider = configProvider;
        _logger = logger;
        _paymentLinksOptions = paymentLinksOptions;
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

        var linkType = command.LinkType;

        // Link type is always explicit (spec §5.3). Directed is the default/preferred
        // mode and requires an intended buyer; OPEN links must not have one.
        if (linkType == EscrowLinkType.Directed && !command.LockedBuyerId.HasValue)
            return Result.Failure<PaymentLinkResult>(
                "A directed escrow link requires an intended buyer — provide the buyer's Escrow ID");

        if (linkType == EscrowLinkType.Open)
        {
            // §5.3/SHOULD: platform-level opt-out of open links. The config-provider path
            // (OpenLinkEnabledKey) is the legacy control; the new PaymentLinksOptions.AllowOpenLinks
            // is the canonical governance toggle. Both must agree to allow open links.
            var openEnabledViaConfig = await _configProvider.GetBoolAsync(OpenLinkEnabledKey, OpenLinkEnabledDefault);
            var openEnabledViaOptions = _paymentLinksOptions?.AllowOpenLinks ?? true;
            if (!openEnabledViaConfig || !openEnabledViaOptions)
                return Result.Failure<PaymentLinkResult>(
                    "Open (unlocked) escrow links are disabled on this platform");

            if (command.LockedBuyerId.HasValue)
                return Result.Failure<PaymentLinkResult>("An open escrow link cannot be locked to a buyer");
        }

        var now = DateTime.UtcNow;
        var expiry = command.ExpiresAt;

        if (linkType == EscrowLinkType.Open)
        {
            // OPEN links default to a materially shorter expiry than directed links
            // and are hard-capped at a configured maximum lifetime (§5.3).
            var defaultHours = await _configProvider.GetIntAsync(OpenLinkDefaultHoursKey, OpenLinkDefaultHours);
            var maxHours = await _configProvider.GetIntAsync(OpenLinkMaxHoursKey, OpenLinkMaxHours);
            var defaultLifetime = TimeSpan.FromHours(Math.Clamp(defaultHours, 1, OpenLinkMaxHours));
            var maxLifetime = TimeSpan.FromHours(Math.Clamp(maxHours, 1, 24 * 365));
            expiry ??= now.Add(defaultLifetime);
            if (expiry > now.Add(maxLifetime))
            {
                _logger.LogInformation(
                    "Open escrow link requested expiry {Expiry} exceeds the {MaxHours}h ceiling; capping at {Capped}",
                    expiry.Value, maxLifetime.TotalHours, now.Add(maxLifetime));
                expiry = now.Add(maxLifetime);
            }
        }
        else
        {
            expiry ??= now.Add(DefaultDirectedExpiry);
        }

        if (expiry <= now)
            return Result.Failure<PaymentLinkResult>("Expiry must be in the future");

        // Snapshot the current fee rates from the config registry at link
        // creation so the fee quoted to the buyer is the fee actually charged,
        // even if the registry rate changes later.
        var (buyerBps, sellerBps) = await GetFeeRatesAsync();

        // The redemption credential is a fresh CSPRNG 256-bit random token; the DB
        // stores both the token (needed to re-render the shareable link URL for the
        // owner) and its SHA-256 hash (unique, constant-time redemption lookup).
        // The token is never derived from user/escrow identifiers (spec §6.1).
        //
        // R-7 decision (roadmap §9 F-2): storing the raw token is a DOCUMENTED
        // §6.2 deviation, accepted deliberately. The token's only consumption is        // re-rendering the seller's share URL (Map/MapListItem); hash-only storage        // would require a link-ID-keyed share flow (UX change — deferred), and        // encrypting at rest adds no margin while the KMS/key lives beside the DB        // credentials in the same secret store. Compensating controls: the token is        // never logged (§29 — hash prefixes only), redemption is hash-lookup only,        // and the appendix-only access audit records hashes exclusively.
        PaymentLink? link = null;
        for (var attempt = 1; attempt <= MaxTokenCollisionRetries; attempt++)
        {
            link = new PaymentLink(
                command.SellerUserId,
                command.Description,
                command.DetailedDescription,
                command.Category,
                command.Quantity,
                command.UnitPrice,
                command.Currency,
                expiry.Value,
                command.InspectionWindowHours,
                command.ImageUrls,
                lockedBuyerId: linkType == EscrowLinkType.Directed ? command.LockedBuyerId : null,
                deliveryFee: command.DeliveryFee,
                buyerFeeBps: buyerBps,
                sellerFeeBps: sellerBps,
                linkType: linkType,
                authorizationVersion: command.AuthorizationVersion,
                sponsorUserId: command.SponsorUserId,
                delegationId: command.DelegationId);

            try
            {
                await _repository.AddAsync(link);
                break;
            }
            catch (DbUpdateException ex) when (IsTokenUniqueViolation(ex) && attempt < MaxTokenCollisionRetries)
            {
                _logger.LogWarning(ex,
                    "Payment link token collision on attempt {Attempt}/{Max}; retrying with a fresh token",
                    attempt, MaxTokenCollisionRetries);
            }
        }

        // Publish payment-link.created event. `link!` is safe: the loop only
        // exits after a successful AddAsync (final-failure rethrows instead).
        await PublishEventAsync("payment-link.created", link!);

        _logger.LogInformation(
            "Escrow link created: {LinkId}, Type={LinkType}, Seller={SellerId}, IntendedBuyer={BuyerId}, Amount={Amount}, Fee={Fee}, AuthVersion={Version}",
            link!.Id, link.LinkType, link.SellerUserId, link.LockedBuyerId, link.EscrowAmount, link.TotalFee,
            link.AuthorizationVersion);

        return Result.Success(Map(link));
    }

    public virtual async Task<Result<PaymentLinkResult>> GetLinkAsync(string token)
    {
        // Resolve via the hashed credential — constant-time index lookup (spec §6.2).
        var link = await _repository.GetByTokenHashAsync(PaymentLink.ComputeTokenHash(token));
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

    /// <summary>
    /// Atomically claims a link for redemption (spec §22). The caller has already
    /// validated all preconditions (auth, KYC, directed identity match, transaction
    /// creation). The claim is a single compare-and-swap: exactly one concurrent
    /// request can transition an ACTIVE (unexpired) link to USED and record the
    /// claiming buyer + transaction. A zero-row result means another request won
    /// the race (or the link lapsed) — redemption must fail.
    /// </summary>
    public virtual async Task<Result<PaymentLinkResult>> ClaimLinkAsync(
        string token, Guid buyerUserId, Guid transactionId)
    {
        var tokenHash = PaymentLink.ComputeTokenHash(token);
        var claimed = await _repository.TryRedeemAsync(tokenHash, buyerUserId, transactionId);
        if (!claimed)
        {
            _logger.LogWarning(
                "Payment link claim failed (already redeemed or lapsed): tokenHash={TokenHashPrefix}, Buyer={BuyerId}, Transaction={TransactionId}",
                tokenHash[..12], buyerUserId, transactionId);
            return Result.Failure<PaymentLinkResult>(
                "This payment link has already been redeemed");
        }

        var link = await _repository.GetByTokenHashAsync(tokenHash);
        if (link is not null)
        {
            await PublishEventAsync("payment-link.redeemed", link);
            _logger.LogInformation(
                "Payment link redeemed: {LinkId}, Type={LinkType}, Buyer={BuyerId}, Transaction={TransactionId}",
                link.Id, link.LinkType, buyerUserId, transactionId);
            return Result.Success(Map(link));
        }

        return Result.Success<PaymentLinkResult>(null!);
    }

    /// <summary>
    /// Revokes outstanding (ACTIVE) escrow links created by the given user whose
    /// authorization version is older than <paramref name="newAuthorizationVersion"/>
    /// (spec §7.2, §30). Redeemed/paid/expired/cancelled links are historical records
    /// and are never touched (spec §7.4). Returns the number of revoked links.
    /// </summary>
    public virtual async Task<int> RevokeOutstandingLinksAsync(Guid creatorUserId, int newAuthorizationVersion)
    {
        return await _repository.RevokeStaleByCreatorAsync(creatorUserId, newAuthorizationVersion);
    }

    /// <summary>
    /// Revokes outstanding (ACTIVE, un-redeemed) links created under the given
    /// delegation (roadmap D-4 disposition on delegation revocation, spec §14):
    /// when a delegator revokes, un-redeemed sponsored links die; redeemed/paid
    /// links stay governed by their own transaction state machine (Test 16).
    /// Returns the number of links revoked.
    /// </summary>
    public virtual async Task<int> RevokeActiveLinksByDelegationAsync(Guid delegationId)
    {
        var revoked = await _repository.RevokeActiveByDelegationAsync(delegationId);
        if (revoked > 0)
        {
            _logger.LogInformation(
                "Revoked {Count} outstanding sponsored links under delegation {DelegationId}",
                revoked, delegationId);
        }
        return revoked;
    }

    /// <summary>
    /// Revokes a single outstanding link (defense-in-depth used when redemption
    /// encounters a link minted under a stale authorization version that the bulk
    /// rotation revoke missed). Terminal links are never touched (spec §7.4).
    /// </summary>
    public virtual async Task<Result> RevokeLinkAsync(Guid linkId, Guid creatorUserId)
    {
        var link = await _repository.GetByIdAsync(linkId);
        if (link is null)
            return Result.Failure("Payment link not found");

        if (link.SellerUserId != creatorUserId)
            return Result.Failure("Only the creator of this link can revoke it");

        link.Revoke();
        await _repository.UpdateAsync(link);

        await PublishEventAsync("payment-link.revoked", link);
        _logger.LogInformation(
            "Payment link revoked (stale authorization version): {LinkId}, Creator={SellerId}",
            link.Id, link.SellerUserId);

        return Result.Success();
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
        var link = await _repository.GetByTokenHashAsync(PaymentLink.ComputeTokenHash(token));
        if (link is null)
            return Result.Failure("Payment link not found");

        if (link.SellerUserId == buyerUserId)
            return Result.Failure("You cannot decline your own payment link");

        // OPEN links have no single intended buyer — one user must not be able to
        // cancel a shared link for everyone else by declining it.
        if (link.LinkType == EscrowLinkType.Open)
            return Result.Failure("Open escrow links cannot be declined — they are claimed by whichever verified buyer accepts first");

        // Only the locked (intended) buyer may decline (§4 buyer lock)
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
        return await _repository.GetLockedBuyerByTokenHashAsync(PaymentLink.ComputeTokenHash(token));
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
        SellerFeeBps: l.SellerFeeBps,
        LinkType: l.LinkType.ToString(),
        AuthorizationVersion: l.AuthorizationVersion,
        SponsorUserId: l.SponsorUserId,
        DelegationId: l.DelegationId);

    private static PaymentLinkListItemResult MapListItem(PaymentLink l) => new(
        l.Id, l.Description, l.Category, l.TotalPrice, l.EscrowAmount, l.Currency,
        l.Status.ToString(), l.ViewCount,
        l.CreatedAt, l.ExpiresAt,
        l.TransactionId, l.PaidAt,
        $"/pay/{l.Token}",
        DeliveryFee: l.DeliveryFee,
        LinkType: l.LinkType.ToString(),
        AuthorizationVersion: l.AuthorizationVersion);
}

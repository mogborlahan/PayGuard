using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Moq;
using PayGuard.Payments.Application;
using PayGuard.Payments.Domain;
using PayGuard.Payments.Infrastructure;
using PayGuard.Shared.Abstractions;
using PayGuard.Shared.Events;
using PayGuard.Shared.Extensions;

namespace PayGuard.Payments.Tests;

public class PaymentLinkServiceTests
{
    private readonly Mock<IPaymentLinkRepository> _repository;
    private readonly Mock<IEventBus> _eventBus;
    private readonly Mock<ILogger<PaymentLinkService>> _logger;
    // Not readonly: several tests rebuild the service with a different
    // AdapterConfigurationProvider to exercise config-driven fee rates.
    private PaymentLinkService _service;

    private static readonly Guid SellerUserId = Guid.NewGuid();
    private static readonly Guid BuyerUserId = Guid.NewGuid();
    private const string Description = "Premium Widget";
    private const int Quantity = 2;
    private const decimal UnitPrice = 5000m;
    private const string Currency = "NGN";

    public PaymentLinkServiceTests()
    {
        _repository = new Mock<IPaymentLinkRepository>();
        _eventBus = new Mock<IEventBus>();
        _logger = new Mock<ILogger<PaymentLinkService>>();
        var configuration = new Mock<IConfiguration>();
        configuration.Setup(c => c["PaymentLink:SigningKey"]).Returns("test-signing-key-for-unit-tests");
        _service = new PaymentLinkService(_repository.Object, _eventBus.Object, configuration.Object, MakeConfigProvider(), _logger.Object);
    }

    /// <summary>
    /// Config provider whose registry lookups return the given bps values;
    /// keys outside the fee keys return null (so GetIntAsync falls back to 100).
    /// </summary>
    private static AdapterConfigurationProvider MakeConfigProvider(int? buyerBps = null, int? sellerBps = null)
    {
        return new AdapterConfigurationProvider(key => Task.FromResult<string?>(
            key == "BUYER_FEE_BPS" ? buyerBps?.ToString()
            : key == "SELLER_FEE_BPS" ? sellerBps?.ToString()
            : null));
    }

    private static IConfiguration MakeConfiguration()
    {
        var configuration = new Mock<IConfiguration>();
        configuration.Setup(c => c["PaymentLink:SigningKey"]).Returns("test-signing-key-for-unit-tests");
        return configuration.Object;
    }

    // ── Helpers ────────────────────────────────────────────────────────────

    private static CreatePaymentLinkCommand MakeCreateCommand() => new(
        SellerUserId, Description, "Detailed item description for testing", "Electronics", Quantity, UnitPrice, Currency, null, 48)
    {
        LockedBuyerId = BuyerUserId
    };

    private static PaymentLink MakeActiveLink()
    {
        var link = new PaymentLink(SellerUserId, Description, "Brand new premium widget with warranty", "Electronics",
            Quantity, UnitPrice, Currency,
            DateTime.UtcNow.AddDays(7), 48);
        return link;
    }

    // ── CreateLinkAsync ────────────────────────────────────────────────────

    [Fact]
    public async Task CreateLink_WhenQuantityZero_ReturnsFailure()
    {
        // Arrange
        var cmd = new CreatePaymentLinkCommand(SellerUserId, Description, "Detailed desc", "Electronics", 0, UnitPrice, Currency, null, 48)
        {
            LockedBuyerId = BuyerUserId
        };

        // Act
        var result = await _service.CreateLinkAsync(cmd);

        // Assert
        Assert.True(result.IsFailure);
        Assert.Contains("Quantity must be greater than zero", result.Error);
        _repository.Verify(r => r.AddAsync(It.IsAny<PaymentLink>()), Times.Never);
    }

    [Fact]
    public async Task CreateLink_WhenUnitPriceZero_ReturnsFailure()
    {
        // Arrange
        var cmd = new CreatePaymentLinkCommand(SellerUserId, Description, "Detailed desc", "Electronics", Quantity, 0, Currency, null, 48)
        {
            LockedBuyerId = BuyerUserId
        };

        // Act
        var result = await _service.CreateLinkAsync(cmd);

        // Assert
        Assert.True(result.IsFailure);
        Assert.Contains("Unit price must be greater than zero", result.Error);
        _repository.Verify(r => r.AddAsync(It.IsAny<PaymentLink>()), Times.Never);
    }

    [Fact]
    public async Task CreateLink_WhenExpiryInPast_ReturnsFailure()
    {
        // Arrange
        var cmd = new CreatePaymentLinkCommand(SellerUserId, Description, "Detailed desc", "Electronics", Quantity, UnitPrice, Currency,
            DateTime.UtcNow.AddDays(-1), 48)
        {
            LockedBuyerId = BuyerUserId
        };

        // Act
        var result = await _service.CreateLinkAsync(cmd);

        // Assert
        Assert.True(result.IsFailure);
        Assert.Contains("Expiry must be in the future", result.Error);
        _repository.Verify(r => r.AddAsync(It.IsAny<PaymentLink>()), Times.Never);
    }

    [Fact]
    public async Task CreateLink_WhenValid_CreatesLinkAndPublishesEvent()
    {
        // Arrange
        var cmd = MakeCreateCommand();

        // Act
        var result = await _service.CreateLinkAsync(cmd);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Value);
        Assert.Equal(SellerUserId, result.Value.SellerUserId);
        Assert.Equal(Description, result.Value.Description);
        Assert.Equal(Quantity, result.Value.Quantity);
        Assert.Equal(UnitPrice, result.Value.UnitPrice);
        Assert.Equal("Active", result.Value.Status);
        Assert.Equal(10000m, result.Value.EscrowAmount); // 5000 * 2
        Assert.Equal(100m, result.Value.BuyerFee);        // 10000 * 0.01
        Assert.Equal(10100m, result.Value.TotalPrice);    // 10000 * 1.01
        Assert.Equal(100m, result.Value.SellerFee);       // 10000 * 0.01
        Assert.Equal(9900m, result.Value.SellerPayout);   // 10000 * 0.99
        Assert.Equal(200m, result.Value.TotalFee);        // 100 + 100
        Assert.Equal("NGN", result.Value.Currency);
        Assert.Equal(0, result.Value.ViewCount);
        Assert.NotNull(result.Value.ShareUrl);
        Assert.StartsWith("/pay/", result.Value.ShareUrl);

        _repository.Verify(r => r.AddAsync(It.IsAny<PaymentLink>()), Times.Once);
        _eventBus.Verify(e => e.PublishAsync(
            It.Is<PaymentLinkEventMessage>(m => m.EventType == "payment-link.created"),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task CreateLink_FeeCalculation_IsCorrect()
    {
        // Arrange — test with different values
        var cmd = new CreatePaymentLinkCommand(SellerUserId, "Test", "Test detailed description", "Electronics", 3, 1000m, "NGN", null, 48)
        {
            LockedBuyerId = BuyerUserId
        };

        // Act
        var result = await _service.CreateLinkAsync(cmd);

        // Assert
        Assert.True(result.IsSuccess);
        var link = result.Value!;
        Assert.Equal(3000m, link.EscrowAmount);      // 1000 * 3
        Assert.Equal(30m, link.BuyerFee);             // 3000 * 0.01
        Assert.Equal(3030m, link.TotalPrice);         // 3000 * 1.01
        Assert.Equal(30m, link.SellerFee);            // 3000 * 0.01
        Assert.Equal(2970m, link.SellerPayout);       // 3000 * 0.99
        Assert.Equal(60m, link.TotalFee);             // 30 + 30
    }

    [Fact]
    public async Task CreateLink_TwiceForSameBuyer_ProducesDistinctTokens()
    {
        // Arrange — regression for the live 500: "23505 duplicate key value
        // violates unique constraint \"IX_payment_links_Token\"". The token
        // used to be a deterministic HMAC over (buyerId, sellerId), so creating
        // a SECOND link for the same buyer+seller pair collided on the unique
        // Token index and every subsequent create returned a 500. The nonce
        // folded into the signed payload must make each link's token unique.
        PaymentLink? first = null;
        PaymentLink? second = null;
        _repository.Setup(r => r.AddAsync(It.IsAny<PaymentLink>()))
            .Callback<PaymentLink>(l =>
            {
                if (first is null) first = l; else second = l;
            })
            .Returns(Task.CompletedTask);

        var cmd = MakeCreateCommand();

        // Act — create two links with the SAME seller and SAME locked buyer
        var result1 = await _service.CreateLinkAsync(cmd);
        var result2 = await _service.CreateLinkAsync(cmd);

        // Assert — both succeed and carry distinct tokens (no unique-index clash)
        Assert.True(result1.IsSuccess, result1.Error);
        Assert.True(result2.IsSuccess, result2.Error);
        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.Equal(first!.LockedBuyerId, second!.LockedBuyerId);
        Assert.Equal(first.SellerUserId, second.SellerUserId);
        Assert.NotEqual(first.Token, second.Token);

        _repository.Verify(r => r.AddAsync(It.IsAny<PaymentLink>()), Times.Exactly(2));
    }

    [Fact]
    public async Task CreateLink_WhenTokenUniqueViolation_RetriesWithFreshToken()
    {
        // Arrange — the first insert hits the unique Token index (duplicate key,
        // as seen in the live 500 before the nonce fix). The service must retry
        // with a freshly generated token instead of surfacing a DbUpdateException.
        var attempts = 0;
        PaymentLink? captured = null;
        _repository.Setup(r => r.AddAsync(It.IsAny<PaymentLink>()))
            .Callback<PaymentLink>(l =>
            {
                attempts++;
                if (attempts == 1)
                {
                    throw new DbUpdateException(
                        "An error occurred while saving the entity changes. See the inner exception for details.",
                        new Npgsql.PostgresException(
                            "23505: duplicate key value violates unique constraint \"IX_payment_links_Token\"",
                            "", "", "23505"));
                }
                captured = l;
            })
            .Returns(Task.CompletedTask);

        // Act
        var result = await _service.CreateLinkAsync(MakeCreateCommand());

        // Assert — succeeded on the retry with a distinct token
        Assert.True(result.IsSuccess, result.Error);
        Assert.Equal(2, attempts);
        Assert.NotNull(captured);
        Assert.StartsWith("/pay/", result.Value!.ShareUrl);
    }

    [Fact]
    public async Task CreateLink_WhenTokenUniqueViolation_ExhaustsRetriesAndRethrows()
    {
        // Arrange — every attempt collides (simulates a pathological duplicate-key
        // situation). After MaxTokenCollisionRetries (3) attempts the exception
        // must propagate so the caller surfaces a 500 rather than an infinite loop.
        var attempts = 0;
        _repository.Setup(r => r.AddAsync(It.IsAny<PaymentLink>()))
            .Callback<PaymentLink>(_ => attempts++)
            .ThrowsAsync(new DbUpdateException(
                "An error occurred while saving the entity changes. See the inner exception for details.",
                new Npgsql.PostgresException(
                    "23505: duplicate key value violates unique constraint \"IX_payment_links_Token\"",
                    "", "", "23505")));


        // Act & Assert
        await Assert.ThrowsAsync<DbUpdateException>(() => _service.CreateLinkAsync(MakeCreateCommand()));
        Assert.Equal(3, attempts);
    }

    [Fact]
    public void GenerateToken_Credential_Has256BitsAndIsUnguessable()
    {
        // Spec §6.1: the redemption credential is a CSPRNG value of >= 128 bits
        // (here a 32-byte / 256-bit random token), never derived from user IDs,
        // escrow identities, or any predictable input. Two links minted from the
        // same inputs must therefore carry distinct, unrelated credentials.
        var link1 = MakeActiveLink();
        var link2 = MakeActiveLink();

        // 256-bit credential encoded as 64 lowercase hex chars.
        Assert.Equal(64, link1.Token.Length);
        Assert.Matches("^[0-9a-f]{64}$", link1.Token);

        // Same inputs -> unrelated credentials (CSPRNG, not derived from IDs).
        Assert.NotEqual(link1.Token, link2.Token);

        // The stored hash is the SHA-256 of the credential, so lookups never
        // byte-compare raw secrets (spec §6.2).
        Assert.Equal(PaymentLink.ComputeTokenHash(link1.Token), link1.TokenHash);
        Assert.Matches("^[0-9a-f]{64}$", link1.TokenHash);
    }

    // ── GetLinkAsync ───────────────────────────────────────────────────────

    [Fact]
    public async Task GetLink_WhenNotFound_ReturnsFailure()
    {
        // Arrange — the service resolves links by hashed credential (spec §6.2).
        _repository.Setup(r => r.GetByTokenHashAsync(It.IsAny<string>()))
            .ReturnsAsync((PaymentLink?)null);

        // Act
        var result = await _service.GetLinkAsync("invalid-token");

        // Assert
        Assert.True(result.IsFailure);
        Assert.Contains("Payment link not found", result.Error);
    }

    [Fact]
    public async Task GetLink_WhenFound_RecordsViewAndPublishesEvent()
    {
        // Arrange
        var link = MakeActiveLink();
        var initialViewCount = link.ViewCount;

        _repository.Setup(r => r.GetByTokenHashAsync(It.IsAny<string>()))
            .ReturnsAsync(link);

        // Act
        var result = await _service.GetLinkAsync("valid-token");

        // Assert
        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Value);
        Assert.Equal(initialViewCount + 1, result.Value.ViewCount);

        _repository.Verify(r => r.UpdateAsync(It.Is<PaymentLink>(l => l.ViewCount == initialViewCount + 1)), Times.Once);
        _eventBus.Verify(e => e.PublishAsync(
            It.Is<PaymentLinkEventMessage>(m => m.EventType == "payment-link.viewed"),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    // ── ClaimLinkAsync (atomic redemption, spec §22) ────────────────────────

    /// <summary>Hash of a presented token — how the claim resolves the link.</summary>
    private static string HashToken(string token) => PaymentLink.ComputeTokenHash(token);

    [Fact]
    public async Task ClaimLink_WhenCasRejects_ReturnsAlreadyRedeemedFailure()
    {
        // The atomic compare-and-swap is authoritative (spec §22): a zero-row
        // UPDATE means the link was already redeemed, expired, revoked, or never
        // existed — the claim must fail. Precondition differentiation (not found
        // vs. expired vs. already redeemed) is the controller's job before it
        // attempts the claim.
        _repository.Setup(r => r.TryRedeemAsync(It.IsAny<string>(), BuyerUserId, It.IsAny<Guid>()))
            .ReturnsAsync(false);

        var result = await _service.ClaimLinkAsync("stale-or-spent-token", BuyerUserId, Guid.NewGuid());

        Assert.True(result.IsFailure);
        Assert.Contains("already been redeemed", result.Error);
        _eventBus.Verify(e => e.PublishAsync(
            It.Is<PaymentLinkEventMessage>(m => m.EventType == "payment-link.redeemed"),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ClaimLink_WhenCasSucceeds_RedeemsAndPublishesEvent()
    {
        var link = MakeActiveLink();
        var transactionId = Guid.NewGuid();
        var token = link.Token;
        var tokenHash = HashToken(token);

        // The CAS is the DB-side transition (spec §22); once it succeeds the
        // post-claim read reflects the link as redeemed.
        _repository
            .Setup(r => r.TryRedeemAsync(tokenHash, BuyerUserId, transactionId))
            .Callback(() => link.MarkRedeemed(BuyerUserId, transactionId))
            .ReturnsAsync(true);
        _repository.Setup(r => r.GetByTokenHashAsync(tokenHash))
            .ReturnsAsync(link);

        var result = await _service.ClaimLinkAsync(token, BuyerUserId, transactionId);

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Value);
        Assert.Equal("Used", result.Value.Status);
        Assert.Equal(BuyerUserId, result.Value.BuyerUserId);
        Assert.Equal(transactionId, result.Value.TransactionId);

        _eventBus.Verify(e => e.PublishAsync(
            It.Is<PaymentLinkEventMessage>(m => m.EventType == "payment-link.redeemed"),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public void ValidateToken_ConstantTime_AcceptsOnlyMatchingToken()
    {
        // Spec §6.2: raw-token checks must be constant-time (the canonical flow
        // resolves by hash index instead); a presented token that does not match
        // the link's credential must never validate.
        var link = MakeActiveLink();

        Assert.True(link.ValidateToken(link.Token));
        Assert.False(link.ValidateToken("wrong-token"));
        Assert.False(link.ValidateToken(""));
        Assert.False(link.ValidateToken(null!));
    }

    // ── CancelLinkAsync ────────────────────────────────────────────────────

    [Fact]
    public async Task CancelLink_WhenNotFound_ReturnsFailure()
    {
        // Arrange
        _repository.Setup(r => r.GetByIdAsync(It.IsAny<Guid>()))
            .ReturnsAsync((PaymentLink?)null);

        // Act
        var result = await _service.CancelLinkAsync(Guid.NewGuid(), SellerUserId);

        // Assert
        Assert.True(result.IsFailure);
        Assert.Contains("Payment link not found", result.Error);
    }

    [Fact]
    public async Task CancelLink_WhenNotOwner_ReturnsFailure()
    {
        // Arrange
        var link = MakeActiveLink();
        var otherUserId = Guid.NewGuid();

        _repository.Setup(r => r.GetByIdAsync(It.IsAny<Guid>()))
            .ReturnsAsync(link);

        // Act
        var result = await _service.CancelLinkAsync(Guid.NewGuid(), otherUserId);

        // Assert
        Assert.True(result.IsFailure);
        Assert.Contains("Only the seller", result.Error);
        _repository.Verify(r => r.UpdateAsync(It.IsAny<PaymentLink>()), Times.Never);
    }

    [Fact]
    public async Task CancelLink_WhenOwner_CancelsSuccessfully()
    {
        // Arrange
        var link = MakeActiveLink();

        _repository.Setup(r => r.GetByIdAsync(It.IsAny<Guid>()))
            .ReturnsAsync(link);

        // Act
        var result = await _service.CancelLinkAsync(Guid.NewGuid(), SellerUserId);

        // Assert
        Assert.True(result.IsSuccess);
        _repository.Verify(r => r.UpdateAsync(It.Is<PaymentLink>(l =>
            l.Status == PaymentLinkStatus.Cancelled)), Times.Once);
    }

    // ── CancelLinkByTransactionAsync ───────────────────────────────────────

    [Fact]
    public async Task CancelLinkByTransaction_WhenNoLink_NoOp()
    {
        // A non-payment-link transaction (no matching link) must not fail the cancel.
        _repository.Setup(r => r.GetByTransactionIdAsync(It.IsAny<Guid>()))
            .ReturnsAsync((PaymentLink?)null);

        var result = await _service.CancelLinkByTransactionAsync(Guid.NewGuid(), "buyer changed mind");

        Assert.True(result.IsSuccess);
        _repository.Verify(r => r.UpdateAsync(It.IsAny<PaymentLink>()), Times.Never);
    }

    [Fact]
    public async Task CancelLinkByTransaction_WhenLinkStillActive_NoOp()
    {
        // Active links have no transaction yet — nothing to cancel.
        var link = MakeActiveLink();
        _repository.Setup(r => r.GetByTransactionIdAsync(It.IsAny<Guid>()))
            .ReturnsAsync(link);

        var result = await _service.CancelLinkByTransactionAsync(Guid.NewGuid(), "buyer changed mind");

        Assert.True(result.IsSuccess);
        _repository.Verify(r => r.UpdateAsync(It.IsAny<PaymentLink>()), Times.Never);
    }

    [Fact]
    public async Task CancelLinkByTransaction_WhenLinkAlreadyPaid_NoOp()
    {
        // A paid link's transaction can never be cancelled (funded escrows go through
        // refund/dispute instead) — belt-and-braces guard.
        var link = MakeActiveLink();
        link.MarkRedeemed(BuyerUserId, Guid.NewGuid());
        link.MarkPaid();
        _repository.Setup(r => r.GetByTransactionIdAsync(It.IsAny<Guid>()))
            .ReturnsAsync(link);

        var result = await _service.CancelLinkByTransactionAsync(link.TransactionId!.Value, "n/a");

        Assert.True(result.IsSuccess);
        _repository.Verify(r => r.UpdateAsync(It.IsAny<PaymentLink>()), Times.Never);
    }

    [Fact]
    public async Task CancelLinkByTransaction_WhenRedeemedButUnpaid_CancelsLink()
    {
        // The core case: a redeemed-but-unpaid link must be cancelled when its
        // transaction is cancelled, so no live payable link survives the cancel.
        var link = MakeActiveLink();
        link.MarkRedeemed(BuyerUserId, Guid.NewGuid());
        _repository.Setup(r => r.GetByTransactionIdAsync(It.IsAny<Guid>()))
            .ReturnsAsync(link);

        var result = await _service.CancelLinkByTransactionAsync(link.TransactionId!.Value, "buyer changed mind");

        Assert.True(result.IsSuccess);
        _repository.Verify(r => r.UpdateAsync(It.Is<PaymentLink>(l =>
            l.Status == PaymentLinkStatus.Cancelled)), Times.Once);
    }

    // ── ExtendLinkExpiryAsync ──────────────────────────────────────────────

    [Fact]
    public async Task ExtendExpiry_WhenNotOwner_ReturnsFailure()
    {
        // Arrange
        var link = MakeActiveLink();

        _repository.Setup(r => r.GetByIdAsync(It.IsAny<Guid>()))
            .ReturnsAsync(link);

        // Act
        var result = await _service.ExtendLinkExpiryAsync(Guid.NewGuid(), Guid.NewGuid(), TimeSpan.FromDays(7));

        // Assert
        Assert.True(result.IsFailure);
        Assert.Contains("Only the seller", result.Error);
    }

    [Fact]
    public async Task ExtendExpiry_WhenActive_ExtendsExpiry()
    {
        // Arrange
        var link = MakeActiveLink();
        var originalExpiry = link.ExpiresAt;

        _repository.Setup(r => r.GetByIdAsync(It.IsAny<Guid>()))
            .ReturnsAsync(link);

        // Act
        var result = await _service.ExtendLinkExpiryAsync(Guid.NewGuid(), SellerUserId, TimeSpan.FromDays(7));

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal(originalExpiry.AddDays(7), link.ExpiresAt);
        _repository.Verify(r => r.UpdateAsync(It.Is<PaymentLink>(l =>
            l.ExpiresAt == originalExpiry.AddDays(7))), Times.Once);
    }

    // ── MarkLinkAsPaidByTransactionAsync ──────────────────────────────────

    [Fact]
    public async Task MarkPaid_WhenTransactionNotFound_SucceedsSilently()
    {
        // Arrange
        _repository.Setup(r => r.GetByTransactionIdAsync(It.IsAny<Guid>()))
            .ReturnsAsync((PaymentLink?)null);

        // Act
        var result = await _service.MarkLinkAsPaidByTransactionAsync(Guid.NewGuid());

        // Assert — should succeed silently (not a payment link transaction)
        Assert.True(result.IsSuccess);
        _repository.Verify(r => r.UpdateAsync(It.IsAny<PaymentLink>()), Times.Never);
    }

    [Fact]
    public async Task MarkPaid_WhenLinkNotUsed_SucceedsSilently()
    {
        // Arrange
        var link = MakeActiveLink(); // status = Active, not Used

        _repository.Setup(r => r.GetByTransactionIdAsync(It.IsAny<Guid>()))
            .ReturnsAsync(link);

        // Act
        var result = await _service.MarkLinkAsPaidByTransactionAsync(Guid.NewGuid());

        // Assert
        Assert.True(result.IsSuccess);
        _repository.Verify(r => r.UpdateAsync(It.IsAny<PaymentLink>()), Times.Never);
    }

    [Fact]
    public async Task MarkPaid_WhenUsedLink_MarksAsPaidAndPublishesEvent()
    {
        // Arrange
        var link = MakeActiveLink();
        link.MarkRedeemed(BuyerUserId, Guid.NewGuid()); // mark as Used first
        Assert.Equal(PaymentLinkStatus.Used, link.Status);

        _repository.Setup(r => r.GetByTransactionIdAsync(It.IsAny<Guid>()))
            .ReturnsAsync(link);

        // Act
        var result = await _service.MarkLinkAsPaidByTransactionAsync(Guid.NewGuid());

        // Assert
        Assert.True(result.IsSuccess);
        Assert.NotNull(link.PaidAt);
        _repository.Verify(r => r.UpdateAsync(It.Is<PaymentLink>(l =>
            l.PaidAt.HasValue)), Times.Once);
        _eventBus.Verify(e => e.PublishAsync(
            It.Is<PaymentLinkEventMessage>(m => m.EventType == "payment-link.paid"),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    // ── GetAnalyticsAsync ──────────────────────────────────────────────────

    [Fact]
    public async Task GetAnalytics_WhenNoLinks_ReturnsZeroAnalytics()
    {
        // Arrange
        _repository.Setup(r => r.GetBySellerAsync(SellerUserId, null))
            .ReturnsAsync(new List<PaymentLink>());

        // Act
        var result = await _service.GetAnalyticsAsync(SellerUserId);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Value);
        Assert.Equal(0, result.Value.TotalLinks);
        Assert.Equal(0, result.Value.ActiveLinks);
        Assert.Equal(0, result.Value.UsedLinks);
        Assert.Equal(0, result.Value.ExpiredLinks);
        Assert.Equal(0, result.Value.TotalViews);
        Assert.Equal(0, result.Value.TotalConversions);
        Assert.Equal(0, result.Value.ConversionRate);
        Assert.Equal(0m, result.Value.TotalVolume);
        Assert.Equal(0m, result.Value.TotalFees);
    }

    [Fact]
    public async Task GetAnalytics_WithMixedLinks_CalculatesCorrectly()
    {
        // Arrange
        var links = new List<PaymentLink>
        {
            new(SellerUserId, "ActiveLink", "Active item description", "Electronics", 1, 1000m, "NGN", DateTime.UtcNow.AddDays(7), 48),
            new(SellerUserId, "ActiveLink2", "Another active item", "Fashion", 1, 2000m, "NGN", DateTime.UtcNow.AddDays(7), 48),
            new(SellerUserId, "UsedLink", "A used item", "Services", 1, 3000m, "NGN", DateTime.UtcNow.AddDays(7), 48),
            new(SellerUserId, "ExpiredLink", "An expired item", "Other", 1, 4000m, "NGN", DateTime.UtcNow.AddDays(-1), 48),
        };

        // Mark one as used
        links[2].MarkRedeemed(Guid.NewGuid(), Guid.NewGuid());

        // Mark one as expired
        links[3].MarkExpired();

        // Add some views
        links[0].RecordView(); // 1 view, active
        links[1].RecordView(); links[1].RecordView(); // 2 views, active
        links[2].RecordView(); links[2].RecordView(); links[2].RecordView(); // 3 views, used

        _repository.Setup(r => r.GetBySellerAsync(SellerUserId, null))
            .ReturnsAsync(links);

        // Act
        var result = await _service.GetAnalyticsAsync(SellerUserId);

        // Assert
        Assert.True(result.IsSuccess);
        var analytics = result.Value!;
        Assert.Equal(4, analytics.TotalLinks);
        Assert.Equal(2, analytics.ActiveLinks);
        Assert.Equal(1, analytics.UsedLinks);
        Assert.Equal(1, analytics.ExpiredLinks);
        Assert.Equal(6, analytics.TotalViews);
        Assert.Equal(1, analytics.TotalConversions);
        Assert.Equal(16.67, Math.Round(analytics.ConversionRate, 2)); // 1/6 * 100
        Assert.Equal(3000m, analytics.TotalVolume); // only the used link's escrow amount
        Assert.Equal(60m, analytics.TotalFees); // 3000 * 0.02
    }

    // ── GetSellerLinksAsync ────────────────────────────────────────────────

    [Fact]
    public async Task GetSellerLinks_ReturnsMappedList()
    {
        // Arrange
        var links = new List<PaymentLink>
        {
            new(SellerUserId, "Link1", "Link1 detailed desc", "Electronics", 1, 1000m, "NGN", DateTime.UtcNow.AddDays(7), 48),
            new(SellerUserId, "Link2", "Link2 detailed desc", "Fashion", 2, 500m, "NGN", DateTime.UtcNow.AddDays(14), 48),
        };

        _repository.Setup(r => r.GetBySellerAsync(SellerUserId, null))
            .ReturnsAsync(links);

        // Act
        var result = await _service.GetSellerLinksAsync(SellerUserId);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Value);
        Assert.Equal(2, result.Value.Count);
        Assert.Contains(result.Value, l => l.Description == "Link1");
        Assert.Contains(result.Value, l => l.Description == "Link2");
        Assert.All(result.Value, l => Assert.NotNull(l.ShareUrl));
        Assert.All(result.Value, l => Assert.StartsWith("/pay/", l.ShareUrl));
    }

    // ── GetLinkByIdAsync ──────────────────────────────────────────────────

    [Fact]
    public async Task GetLinkById_WhenNotFound_ReturnsFailure()
    {
        // Arrange
        _repository.Setup(r => r.GetByIdAsync(It.IsAny<Guid>()))
            .ReturnsAsync((PaymentLink?)null);

        // Act
        var result = await _service.GetLinkByIdAsync(Guid.NewGuid());

        // Assert
        Assert.True(result.IsFailure);
        Assert.Contains("Payment link not found", result.Error);
    }

    [Fact]
    public async Task GetLinkById_WhenFound_ReturnsLink()
    {
        // Arrange
        var link = MakeActiveLink();

        _repository.Setup(r => r.GetByIdAsync(It.IsAny<Guid>()))
            .ReturnsAsync(link);

        // Act
        var result = await _service.GetLinkByIdAsync(Guid.NewGuid());

        // Assert
        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Value);
        Assert.Equal(SellerUserId, result.Value.SellerUserId);
    }

    // ── ExtendLinkExpiryAsync (additional) ──────────────────────────────────

    [Fact]
    public async Task ExtendExpiry_WhenLinkNotActive_ReturnsFailure()
    {
        // Arrange — a used/cancelled link cannot have its expiry extended
        var link = MakeActiveLink();
        link.MarkRedeemed(BuyerUserId, Guid.NewGuid()); // status becomes Used

        _repository.Setup(r => r.GetByIdAsync(It.IsAny<Guid>()))
            .ReturnsAsync(link);

        // Act
        var result = await _service.ExtendLinkExpiryAsync(Guid.NewGuid(), SellerUserId, TimeSpan.FromDays(7));

        // Assert
        Assert.True(result.IsFailure);
        Assert.Contains("Only active payment links", result.Error);
        _repository.Verify(r => r.UpdateAsync(It.IsAny<PaymentLink>()), Times.Never);
    }

    [Fact]
    public async Task ClaimLink_WhenUnknownToken_CasRejects()
    {
        // Arrange — use a different token than the link's actual token
        // An unknown token hash is indistinguishable from a spent one at the
        // claim layer: the CAS finds no ACTIVE link and redemption fails.
        _repository.Setup(r => r.TryRedeemAsync(HashToken("unknown-token"), BuyerUserId, It.IsAny<Guid>()))
            .ReturnsAsync(false);

        var result = await _service.ClaimLinkAsync("unknown-token", BuyerUserId, Guid.NewGuid());

        Assert.True(result.IsFailure);
        _repository.Verify(r => r.UpdateAsync(It.IsAny<PaymentLink>()), Times.Never);
    }

    // ── PublishEventAsync (exception path) ──────────────────────────────────

    [Fact]
    public async Task CreateLink_WhenEventBusThrows_StillReturnsSuccess()
    {
        // Arrange — eventBus throws, but the service should still succeed
        _eventBus.Setup(e => e.PublishAsync(It.IsAny<PaymentLinkEventMessage>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("RabbitMQ unavailable"));

        var cmd = MakeCreateCommand();

        // Act
        var result = await _service.CreateLinkAsync(cmd);

        // Assert — the link is still created and saved, even though the event failed
        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Value);
        _repository.Verify(r => r.AddAsync(It.IsAny<PaymentLink>()), Times.Once);
    }

    // ── PaymentLinkEventMessage Fields ─────────────────────────────────────

    [Fact]
    public async Task CreateLink_EventMessage_HasAllFieldsPopulated()
    {
        // Arrange
        PaymentLinkEventMessage? capturedMessage = null;
        _eventBus.Setup(e => e.PublishAsync(It.IsAny<PaymentLinkEventMessage>(), It.IsAny<CancellationToken>()))
            .Callback<PaymentLinkEventMessage, CancellationToken>((msg, _) => capturedMessage = msg)
            .Returns(Task.CompletedTask);

        var cmd = MakeCreateCommand();

        // Act
        var result = await _service.CreateLinkAsync(cmd);

        // Assert — verify ALL 10 fields of the event message
        Assert.True(result.IsSuccess);
        Assert.NotNull(capturedMessage);
        var msg = capturedMessage!;

        var link = result.Value!;
        Assert.Equal(link.Id, msg.LinkId);
        Assert.Equal(SellerUserId, msg.SellerUserId);
        Assert.Null(msg.BuyerUserId);
        Assert.Null(msg.TransactionId);
        Assert.Equal(10000m, msg.Amount);
        Assert.Equal("NGN", msg.Currency);
        Assert.Equal(200m, msg.TotalFee);
        Assert.Equal("payment-link.created", msg.EventType);
        Assert.Equal("Active", msg.Status);
        Assert.True(msg.Timestamp > DateTime.UtcNow.AddMinutes(-1));
    }

    [Fact]
    public async Task GetLink_EventMessage_HasBuyerFieldsNull()
    {
        // Arrange
        PaymentLinkEventMessage? capturedMessage = null;
        _eventBus.Setup(e => e.PublishAsync(It.IsAny<PaymentLinkEventMessage>(), It.IsAny<CancellationToken>()))
            .Callback<PaymentLinkEventMessage, CancellationToken>((msg, _) => capturedMessage = msg)
            .Returns(Task.CompletedTask);

        var link = MakeActiveLink();
        _repository.Setup(r => r.GetByTokenHashAsync(It.IsAny<string>()))
            .ReturnsAsync(link);

        // Act
        await _service.GetLinkAsync("valid-token");

        // Assert
        Assert.NotNull(capturedMessage);
        var msg = capturedMessage!;
        Assert.Equal("payment-link.viewed", msg.EventType);
        Assert.Equal(link.Id, msg.LinkId);
        Assert.Equal(SellerUserId, msg.SellerUserId);
        Assert.Null(msg.BuyerUserId);
        Assert.Null(msg.TransactionId);
        Assert.Equal("Active", msg.Status);
    }

    [Fact]
    public async Task RedeemLink_EventMessage_AfterRedeem_HasBuyerFields()
    {
        // Arrange — redeem first, then check the event from MarkPaid
        PaymentLinkEventMessage? capturedPaidMessage = null;
        _eventBus.Setup(e => e.PublishAsync(It.IsAny<PaymentLinkEventMessage>(), It.IsAny<CancellationToken>()))
            .Callback<PaymentLinkEventMessage, CancellationToken>((msg, _) => capturedPaidMessage = msg)
            .Returns(Task.CompletedTask);

        var link = MakeActiveLink();
        var transactionId = Guid.NewGuid();
        link.MarkRedeemed(BuyerUserId, transactionId);

        _repository.Setup(r => r.GetByTransactionIdAsync(It.IsAny<Guid>()))
            .ReturnsAsync(link);

        // Act — MarkLinkAsPaidByTransactionAsync publishes payment-link.paid
        await _service.MarkLinkAsPaidByTransactionAsync(transactionId);

        // Assert
        Assert.NotNull(capturedPaidMessage);
        Assert.Equal("payment-link.paid", capturedPaidMessage.EventType);
        Assert.Equal(link.Id, capturedPaidMessage.LinkId);
        Assert.Equal(SellerUserId, capturedPaidMessage.SellerUserId);
        Assert.Equal(BuyerUserId, capturedPaidMessage.BuyerUserId);
        Assert.Equal(transactionId, capturedPaidMessage.TransactionId);
        Assert.Equal(10000m, capturedPaidMessage.Amount);
        Assert.Equal("NGN", capturedPaidMessage.Currency);
        Assert.Equal(200m, capturedPaidMessage.TotalFee);
        Assert.Equal("Used", capturedPaidMessage.Status); // status at time of event
        Assert.NotEqual(default, capturedPaidMessage.Timestamp);
    }

    [Fact]
    public async Task EventMessage_Timestamp_IsRecentOnCreation()
    {
        // Arrange
        PaymentLinkEventMessage? capturedMessage = null;
        _eventBus.Setup(e => e.PublishAsync(It.IsAny<PaymentLinkEventMessage>(), It.IsAny<CancellationToken>()))
            .Callback<PaymentLinkEventMessage, CancellationToken>((msg, _) => capturedMessage = msg)
            .Returns(Task.CompletedTask);

        var before = DateTime.UtcNow;
        var cmd = MakeCreateCommand();

        // Act
        await _service.CreateLinkAsync(cmd);

        // Assert — timestamp should be between `before` and now
        Assert.NotNull(capturedMessage);
        var msg = capturedMessage!;
        Assert.True(msg.Timestamp >= before,
            $"Timestamp {msg.Timestamp:O} should be >= {before:O}");
        Assert.True(msg.Timestamp <= DateTime.UtcNow,
            $"Timestamp {msg.Timestamp:O} should be <= now");
    }

    // ── Config-driven fee rates (BUYER_FEE_BPS / SELLER_FEE_BPS) ──────────

    [Fact]
    public async Task CreateLink_WhenNoFeeConfig_SnapshotsDefault100Bps()
    {
        // Arrange — config registry returns nothing → 100 bps (1%) fallback
        _service = new PaymentLinkService(_repository.Object, _eventBus.Object,
            MakeConfiguration(), MakeConfigProvider(), _logger.Object);
        var cmd = new CreatePaymentLinkCommand(SellerUserId, Description, "Detailed desc", "Electronics", Quantity, UnitPrice, Currency, null, 48)
        {
            LockedBuyerId = BuyerUserId
        };

        // Act
        var result = await _service.CreateLinkAsync(cmd);

        // Assert — 1% buyer fee, 1% seller fee
        Assert.True(result.IsSuccess);
        Assert.Equal(10000m, result.Value!.EscrowAmount);
        Assert.Equal(100m, result.Value.BuyerFee);
        Assert.Equal(100m, result.Value.SellerFee);
        Assert.Equal(200m, result.Value.TotalFee);
    }

    [Fact]
    public async Task CreateLink_WhenFeeConfigSet_SnapshotsConfiguredRates()
    {
        // Arrange — BUYER_FEE_BPS=200 (2%), SELLER_FEE_BPS=300 (3%)
        _service = new PaymentLinkService(_repository.Object, _eventBus.Object,
            MakeConfiguration(), MakeConfigProvider(200, 300), _logger.Object);
        var cmd = new CreatePaymentLinkCommand(SellerUserId, Description, "Detailed desc", "Electronics", Quantity, UnitPrice, Currency, null, 48)
        {
            LockedBuyerId = BuyerUserId
        };

        // Act
        var result = await _service.CreateLinkAsync(cmd);

        // Assert — escrow 10000, buyer fee 2% = 200, seller fee 3% = 300, total 10200
        Assert.True(result.IsSuccess);
        var link = result.Value!;
        Assert.Equal(10000m, link.EscrowAmount);
        Assert.Equal(200m, link.BuyerFee);
        Assert.Equal(10200m, link.TotalPrice);
        Assert.Equal(300m, link.SellerFee);
        Assert.Equal(9700m, link.SellerPayout);
        Assert.Equal(500m, link.TotalFee);
    }

    [Fact]
    public async Task CreateLink_WhenFeeConfigSet_SnapshotIsPersistedOnEntity()
    {
        // Arrange
        PaymentLink? captured = null;
        _repository.Setup(r => r.AddAsync(It.IsAny<PaymentLink>()))
            .Callback<PaymentLink>(l => captured = l)
            .Returns(Task.CompletedTask);
        _service = new PaymentLinkService(_repository.Object, _eventBus.Object,
            MakeConfiguration(), MakeConfigProvider(250, 500), _logger.Object);
        var cmd = new CreatePaymentLinkCommand(SellerUserId, Description, "Detailed desc", "Electronics", Quantity, UnitPrice, Currency, null, 48)
        {
            LockedBuyerId = BuyerUserId
        };

        // Act
        await _service.CreateLinkAsync(cmd);

        // Assert — the entity carries the snapshotted bps so later registry
        // changes cannot retroactively change the fee on an existing link.
        Assert.NotNull(captured);
        Assert.Equal(250, captured!.BuyerFeeBps);
        Assert.Equal(500, captured.SellerFeeBps);
    }

    [Fact]
    public async Task GetFeePreviewAsync_UsesLiveConfigRates()
    {
        // Arrange
        _service = new PaymentLinkService(_repository.Object, _eventBus.Object,
            MakeConfiguration(), MakeConfigProvider(200, 150), _logger.Object);

        // Act
        var result = await _service.GetFeePreviewAsync(5000m, 2, "NGN");

        // Assert — escrow 10000, buyer 2% = 200, seller 1.5% = 150
        Assert.Equal(10000m, result.EscrowAmount);
        Assert.Equal(200m, result.BuyerFee);
        Assert.Equal(10200m, result.TotalPrice);
        Assert.Equal(150m, result.SellerFee);
        Assert.Equal(9850m, result.SellerPayout);
        Assert.Equal(350m, result.TotalFee);
    }

    [Fact]
    public async Task GetFeePreviewAsync_WhenNoConfig_FallsBackToOnePercent()
    {
        // Arrange — no fee config → 1% fallback
        _service = new PaymentLinkService(_repository.Object, _eventBus.Object,
            MakeConfiguration(), MakeConfigProvider(), _logger.Object);

        // Act
        var result = await _service.GetFeePreviewAsync(5000m, 2, "NGN");

        // Assert
        Assert.Equal(100m, result.BuyerFee);
        Assert.Equal(100m, result.SellerFee);
        Assert.Equal(200m, result.TotalFee);
    }

    // ── FeePreview ────────────────────────────────────────────────────────

    [Fact]
    public void GetFeePreview_CalculatesCorrectly()
    {
        // Arrange
        var unitPrice = 5000m;
        var quantity = 2;
        var currency = "NGN";

        // Act
        var result = PaymentLinkService.GetFeePreview(unitPrice, quantity, currency);

        // Assert
        Assert.Equal(10000m, result.EscrowAmount);   // 5000 * 2
        Assert.Equal(100m, result.BuyerFee);          // 10000 * 0.01
        Assert.Equal(10100m, result.TotalPrice);      // 10000 * 1.01
        Assert.Equal(100m, result.SellerFee);         // 10000 * 0.01
        Assert.Equal(9900m, result.SellerPayout);     // 10000 * 0.99
        Assert.Equal(200m, result.TotalFee);          // 100 + 100
        Assert.Equal("NGN", result.Currency);
    }

    [Fact]
    public void GetFeePreview_WithSingleItem_CalculatesCorrectly()
    {
        // Arrange
        var unitPrice = 100000m;
        var quantity = 1;

        // Act
        var result = PaymentLinkService.GetFeePreview(unitPrice, quantity, "NGN");

        // Assert
        Assert.Equal(100000m, result.EscrowAmount);
        Assert.Equal(1000m, result.BuyerFee);
        Assert.Equal(101000m, result.TotalPrice);
        Assert.Equal(1000m, result.SellerFee);
        Assert.Equal(99000m, result.SellerPayout);
        Assert.Equal(2000m, result.TotalFee);
    }

    // ── Contract Creator: Category Validation ──────────────────────────────

    [Fact]
    public void PaymentLink_InvalidCategory_FallsBackToOther()
    {
        // Arrange & Act — create with a made-up category
        var link = new PaymentLink(SellerUserId, "Test", "Detailed description here", "InvalidCategory", 1, 1000m, "NGN",
            DateTime.UtcNow.AddDays(7), 48);

        // Assert — falls back to "Other"
        Assert.Equal("Other", link.Category);
    }

    [Fact]
    public void PaymentLink_ValidCategory_AcceptedAsProvided()
    {
        // Arrange & Act
        var link = new PaymentLink(SellerUserId, "Test", "Detailed description", "Electronics", 1, 1000m, "NGN",
            DateTime.UtcNow.AddDays(7), 48);

        // Assert
        Assert.Equal("Electronics", link.Category);
    }

    [Fact]
    public void PaymentLink_AllValidCategories_Accepted()
    {
        // Arrange
        var categories = new[] { "Electronics", "Fashion", "Services", "Vehicles",
            "RealEstate", "Collectibles", "Art", "Food",
            "Health", "Sports", "Books", "Music", "Toys",
            "Home", "Office", "Other" };

        foreach (var category in categories)
        {
            // Act
            var link = new PaymentLink(SellerUserId, "Test", "Detailed description", category, 1, 1000m, "NGN",
                DateTime.UtcNow.AddDays(7), 48);

            // Assert
            Assert.Equal(category, link.Category);
        }
    }

    [Fact]
    public void PaymentLink_CaseInsensitiveCategory_Accepted()
    {
        // Arrange & Act
        var link = new PaymentLink(SellerUserId, "Test", "Detailed description", "electronics", 1, 1000m, "NGN",
            DateTime.UtcNow.AddDays(7), 48);

        // Assert — category should be set as provided (ValidateCategory is case-insensitive)
        Assert.Equal("electronics", link.Category);
    }

    [Fact]
    public void PaymentLink_EmptyCategory_FallsBackToOther()
    {
        // Arrange & Act
        var link = new PaymentLink(SellerUserId, "Test", "Detailed description", "", 1, 1000m, "NGN",
            DateTime.UtcNow.AddDays(7), 48);

        // Assert — empty string is not in the valid set, falls back to "Other"
        Assert.Equal("Other", link.Category);
    }

    // ── Contract Creator: DetailedDescription Validation ──────────────────

    [Fact]
    public async Task CreateLink_WhenDetailedDescriptionTooShort_ReturnsFailure()
    {
        // Arrange — detailed description is only 5 chars (below 10 minimum)
        var cmd = new CreatePaymentLinkCommand(SellerUserId, Description, "Short", "Electronics", Quantity, UnitPrice, Currency, null, 48)
        {
            LockedBuyerId = BuyerUserId
        };

        // Act
        var result = await _service.CreateLinkAsync(cmd);

        // Assert
        Assert.True(result.IsFailure);
        Assert.Contains("Detailed description", result.Error);
        _repository.Verify(r => r.AddAsync(It.IsAny<PaymentLink>()), Times.Never);
    }

    [Fact]
    public async Task CreateLink_WhenDetailedDescriptionNull_ReturnsFailure()
    {
        // Arrange
        var cmd = new CreatePaymentLinkCommand(SellerUserId, Description, null!, "Electronics", Quantity, UnitPrice, Currency, null, 48)
        {
            LockedBuyerId = BuyerUserId
        };

        // Act
        var result = await _service.CreateLinkAsync(cmd);

        // Assert
        Assert.True(result.IsFailure);
        Assert.Contains("Detailed description", result.Error);
    }

    // ── Contract Creator: InspectionWindowHours ────────────────────────────

    [Fact]
    public void PaymentLink_InspectionWindow_ClampedToMinimum()
    {
        // Arrange & Act — 0 hours should be clamped to 1
        var link = new PaymentLink(SellerUserId, "Test", "Detailed description", "Electronics", 1, 1000m, "NGN",
            DateTime.UtcNow.AddDays(7), 0);

        // Assert
        Assert.Equal(1, link.InspectionWindowHours);
    }

    [Fact]
    public void PaymentLink_InspectionWindow_ClampedToMaximum()
    {
        // Arrange & Act — 1000 hours should be clamped to 720 (30 days)
        var link = new PaymentLink(SellerUserId, "Test", "Detailed description", "Electronics", 1, 1000m, "NGN",
            DateTime.UtcNow.AddDays(7), 1000);

        // Assert
        Assert.Equal(720, link.InspectionWindowHours);
    }

    [Fact]
    public void PaymentLink_InspectionWindow_DefaultIs48()
    {
        // Arrange & Act — use default parameter
        var link = new PaymentLink(SellerUserId, "Test", "Detailed description", "Electronics", 1, 1000m, "NGN",
            DateTime.UtcNow.AddDays(7));

        // Assert
        Assert.Equal(48, link.InspectionWindowHours);
    }

    // ── Contract Creator: New Fields in Mapped Result ──────────────────────

    [Fact]
    public async Task CreateLink_MappedResult_ContainsCategoryAndDetailedDescription()
    {
        // Arrange
        var cmd = new CreatePaymentLinkCommand(SellerUserId, "iPhone", "Brand new iPhone 14 Pro Max 256GB Deep Purple", "Electronics",
            1, 1200000m, "NGN", null, 72)
        {
            LockedBuyerId = BuyerUserId
        };

        // Act
        var result = await _service.CreateLinkAsync(cmd);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Value);
        Assert.Equal("Electronics", result.Value.Category);
        Assert.Equal("Brand new iPhone 14 Pro Max 256GB Deep Purple", result.Value.DetailedDescription);
        Assert.Equal(72, result.Value.InspectionWindowHours);
    }

    // ── ProcessExpiredLinksAsync ──────────────────────────────────────────

    [Fact]
    public async Task ProcessExpiredLinks_WhenNoExpired_DoesNothing()
    {
        // Arrange
        _repository.Setup(r => r.GetExpiredLinksAsync())
            .ReturnsAsync(new List<PaymentLink>());

        // Act
        await _service.ProcessExpiredLinksAsync();

        // Assert
        _repository.Verify(r => r.UpdateAsync(It.IsAny<PaymentLink>()), Times.Never);
    }

    [Fact]
    public async Task ProcessExpiredLinks_WhenExpiredFound_MarksThem()
    {
        // Arrange
        var link1 = new PaymentLink(SellerUserId, "Old1", "Old item desc", "Other", 1, 100m, "NGN", DateTime.UtcNow.AddDays(-1), 48);
        var link2 = new PaymentLink(SellerUserId, "Old2", "Old item desc 2", "Other", 1, 200m, "NGN", DateTime.UtcNow.AddDays(-2), 48);

        _repository.Setup(r => r.GetExpiredLinksAsync())
            .ReturnsAsync(new List<PaymentLink> { link1, link2 });

        // Act
        await _service.ProcessExpiredLinksAsync();

        // Assert
        Assert.Equal(PaymentLinkStatus.Expired, link1.Status);
        Assert.Equal(PaymentLinkStatus.Expired, link2.Status);
        _repository.Verify(r => r.UpdateAsync(It.IsAny<PaymentLink>()), Times.Exactly(2));
    }

    // ── Escrow-Link hardening (spec §5 / §7) ───────────────────────────────

    /// <summary>Builds a service whose config-registry returns the given entries.</summary>
    private PaymentLinkService MakeServiceWithRegistry(params (string Key, string? Value)[] entries)
    {
        var registry = entries.ToDictionary(e => e.Key, e => e.Value, StringComparer.OrdinalIgnoreCase);
        var provider = new AdapterConfigurationProvider(
            key => Task.FromResult(registry.TryGetValue(key, out var v) ? v : null));
        return new PaymentLinkService(_repository.Object, _eventBus.Object,
            MakeConfiguration(), provider, _logger.Object);
    }

    [Fact]
    public async Task CreateLink_OpenLink_DefaultsToShorterExpiryThanDirected()
    {
        // Spec §5.3: OPEN links default to a materially shorter expiry (24h by
        // default vs. 7 days for directed links) because no identity check
        // backstops a guessed credential.
        var before = DateTime.UtcNow;
        var openCmd = new CreatePaymentLinkCommand(
            SellerUserId, Description, "Detailed item description for testing", "Electronics",
            Quantity, UnitPrice, Currency, null, 48)
        {
            LinkType = EscrowLinkType.Open
        };

        var result = await _service.CreateLinkAsync(openCmd);

        Assert.True(result.IsSuccess);
        Assert.Equal("Open", result.Value!.LinkType);
        Assert.Null(result.Value.BuyerUserId);
        Assert.InRange(result.Value.ExpiresAt, before.AddHours(23.5), DateTime.UtcNow.AddHours(24.5));
    }

    [Fact]
    public async Task CreateLink_OpenLink_WhenPlatformDisabled_ReturnsFailure()
    {
        // §5.3: the platform SHOULD be able to disable open links entirely.
        var service = MakeServiceWithRegistry(("ESCROW_LINK_OPEN_ENABLED", "false"));
        var openCmd = new CreatePaymentLinkCommand(
            SellerUserId, Description, "Detailed item description for testing", "Electronics",
            Quantity, UnitPrice, Currency, null, 48)
        {
            LinkType = EscrowLinkType.Open
        };

        var result = await service.CreateLinkAsync(openCmd);

        Assert.True(result.IsFailure);
        Assert.Contains("disabled", result.Error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task CreateLink_OpenLink_RequestedLongLifetime_CappedAtConfiguredMaximum()
    {
        // §5.3: OPEN links must never outlive the configured maximum lifetime,
        // regardless of what the creator requests.
        var service = MakeServiceWithRegistry(("ESCROW_LINK_OPEN_MAX_HOURS", "12"));
        var openCmd = new CreatePaymentLinkCommand(
            SellerUserId, Description, "Detailed item description for testing", "Electronics",
            Quantity, UnitPrice, Currency, DateTime.UtcNow.AddDays(30), 48)
        {
            LinkType = EscrowLinkType.Open
        };

        var result = await service.CreateLinkAsync(openCmd);

        Assert.True(result.IsSuccess);
        Assert.InRange(result.Value!.ExpiresAt, DateTime.UtcNow, DateTime.UtcNow.AddHours(12).AddSeconds(5));
    }

    [Fact]
    public async Task CreateLink_OpenLink_WithLockedBuyer_ReturnsFailure()
    {
        var openCmd = new CreatePaymentLinkCommand(
            SellerUserId, Description, "Detailed item description for testing", "Electronics",
            Quantity, UnitPrice, Currency, null, 48)
        {
            LinkType = EscrowLinkType.Open,
            LockedBuyerId = BuyerUserId
        };

        var result = await _service.CreateLinkAsync(openCmd);

        Assert.True(result.IsFailure);
        Assert.Contains("cannot be locked", result.Error);
    }

    [Fact]
    public async Task CreateLink_DirectedLink_WithoutIntendedBuyer_ReturnsFailure()
    {
        // §5.2: a directed link MUST carry its intended buyer at creation.
        var cmd = new CreatePaymentLinkCommand(
            SellerUserId, Description, "Detailed item description for testing", "Electronics",
            Quantity, UnitPrice, Currency, null, 48);

        var result = await _service.CreateLinkAsync(cmd);

        Assert.True(result.IsFailure);
        Assert.Contains("intended buyer", result.Error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task DeclineLink_OpenLink_Rejected()
    {
        // §5.3: OPEN links have no single intended buyer — one user must not be
        // able to cancel a shared link for everyone else by declining it.
        var openLink = new PaymentLink(
            SellerUserId, Description, "Detailed description for testing", "Electronics",
            Quantity, UnitPrice, Currency, DateTime.UtcNow.AddDays(7), 48,
            linkType: EscrowLinkType.Open);
        _repository.Setup(r => r.GetByTokenHashAsync(openLink.TokenHash))
            .ReturnsAsync(openLink);

        var result = await _service.DeclineLinkAsync(openLink.Token, BuyerUserId);

        Assert.True(result.IsFailure);
        Assert.Contains("cannot be declined", result.Error);
    }

    [Fact]
    public async Task RevokeOutstandingLinks_DelegatesWithNewAuthorizationVersion()
    {
        // §7.2/§30: rotation revokes outstanding ACTIVE links minted under an
        // older authorization version and reports how many were revoked.
        _repository.Setup(r => r.RevokeStaleByCreatorAsync(SellerUserId, 4))
            .ReturnsAsync(3);

        var revoked = await _service.RevokeOutstandingLinksAsync(SellerUserId, 4);

        Assert.Equal(3, revoked);
        _repository.Verify(r => r.RevokeStaleByCreatorAsync(SellerUserId, 4), Times.Once);
    }

    [Fact]
    public void PaymentLink_OpenConstructor_WithLockedBuyer_Throws()
    {
        Assert.Throws<ArgumentException>(() => new PaymentLink(
            SellerUserId, Description, "Detailed description for testing", "Electronics",
            Quantity, UnitPrice, Currency, DateTime.UtcNow.AddDays(1), 48,
            lockedBuyerId: BuyerUserId,
            linkType: EscrowLinkType.Open));
    }

    [Fact]
    public void PaymentLink_Staleness_RotationDoesNotInvalidateRedeemedHistory()
    {
        // §7.4: rotation governs NEW operations. A link already redeemed under an
        // older authorization version is a historical record and stays valid.
        var link = MakeActiveLink(); // AuthorizationVersion defaults to 1

        Assert.True(link.IsStaleForVersion(2), "An outstanding ACTIVE link under an old version is stale");
        Assert.False(link.IsStaleForVersion(1), "Same version is not stale");

        link.MarkRedeemed(BuyerUserId, Guid.NewGuid());
        Assert.False(link.IsStaleForVersion(2),
            "Redeemed links are historical and survive rotation (§7.4)");
    }

    [Fact]
    public void PaymentLink_IsIntendedFor_DirectedMatchesOnlyLockedBuyer()
    {
        // §5.3: a directed link is intended for exactly its locked buyer;
        // an OPEN link is never "intended" for a specific user.
        var directed = new PaymentLink(
            SellerUserId, Description, "Detailed description for testing", "Electronics",
            Quantity, UnitPrice, Currency, DateTime.UtcNow.AddDays(7), 48,
            lockedBuyerId: BuyerUserId);
        Assert.True(directed.IsIntendedFor(BuyerUserId));
        Assert.False(directed.IsIntendedFor(Guid.NewGuid()));

        var open = new PaymentLink(
            SellerUserId, Description, "Detailed description for testing", "Electronics",
            Quantity, UnitPrice, Currency, DateTime.UtcNow.AddDays(1), 48,
            linkType: EscrowLinkType.Open);
        Assert.False(open.IsIntendedFor(BuyerUserId));
    }
}

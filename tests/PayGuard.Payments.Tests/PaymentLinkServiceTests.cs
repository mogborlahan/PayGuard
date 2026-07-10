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
    private readonly PaymentLinkService _service;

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
        _service = new PaymentLinkService(_repository.Object, _eventBus.Object, _logger.Object);
    }

    // ── Helpers ────────────────────────────────────────────────────────────

    private static CreatePaymentLinkCommand MakeCreateCommand() => new(
        SellerUserId, Description, Quantity, UnitPrice, Currency, null);

    private static PaymentLink MakeActiveLink()
    {
        var link = new PaymentLink(SellerUserId, Description, Quantity, UnitPrice, Currency,
            DateTime.UtcNow.AddDays(7));
        // Simulate the token being set by the constructor
        return link;
    }

    // ── CreateLinkAsync ────────────────────────────────────────────────────

    [Fact]
    public async Task CreateLink_WhenQuantityZero_ReturnsFailure()
    {
        // Arrange
        var cmd = new CreatePaymentLinkCommand(SellerUserId, Description, 0, UnitPrice, Currency, null);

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
        var cmd = new CreatePaymentLinkCommand(SellerUserId, Description, Quantity, 0, Currency, null);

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
        var cmd = new CreatePaymentLinkCommand(SellerUserId, Description, Quantity, UnitPrice, Currency,
            DateTime.UtcNow.AddDays(-1));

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
        var cmd = new CreatePaymentLinkCommand(SellerUserId, "Test", 3, 1000m, "NGN", null);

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

    // ── GetLinkAsync ───────────────────────────────────────────────────────

    [Fact]
    public async Task GetLink_WhenNotFound_ReturnsFailure()
    {
        // Arrange
        _repository.Setup(r => r.GetByTokenAsync(It.IsAny<string>()))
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

        _repository.Setup(r => r.GetByTokenAsync(It.IsAny<string>()))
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

    // ── RedeemLinkAsync ────────────────────────────────────────────────────

    /// <summary>Returns the token from a PaymentLink by peeking at it via reflection or direct read.</summary>
    private static string GetToken(PaymentLink link)
    {
        // PaymentLink.Token is a public getter
        return link.Token;
    }

    [Fact]
    public async Task RedeemLink_WhenNotFound_ReturnsFailure()
    {
        // Arrange
        _repository.Setup(r => r.GetByTokenAsync(It.IsAny<string>()))
            .ReturnsAsync((PaymentLink?)null);

        // Act
        var result = await _service.RedeemLinkAsync("unknown-token", BuyerUserId, Guid.NewGuid());

        // Assert
        Assert.True(result.IsFailure);
        Assert.Contains("Payment link not found", result.Error);
    }

    [Fact]
    public async Task RedeemLink_WhenAlreadyRedeemed_ReturnsFailure()
    {
        // Arrange
        var link = MakeActiveLink();
        link.MarkRedeemed(BuyerUserId, Guid.NewGuid()); // already redeemed
        var token = GetToken(link);

        _repository.Setup(r => r.GetByTokenAsync(token))
            .ReturnsAsync(link);

        // Act
        var result = await _service.RedeemLinkAsync(token, Guid.NewGuid(), Guid.NewGuid());

        // Assert
        Assert.True(result.IsFailure);
        Assert.Contains("already been used", result.Error);
        _repository.Verify(r => r.UpdateAsync(It.IsAny<PaymentLink>()), Times.Never);
    }

    [Fact]
    public async Task RedeemLink_WhenExpired_ReturnsFailure()
    {
        // Arrange
        var link = new PaymentLink(SellerUserId, Description, Quantity, UnitPrice, Currency,
            DateTime.UtcNow.AddDays(-1)); // expired — past expiry
        var token = GetToken(link);

        _repository.Setup(r => r.GetByTokenAsync(token))
            .ReturnsAsync(link);

        // Act
        var result = await _service.RedeemLinkAsync(token, BuyerUserId, Guid.NewGuid());

        // Assert
        Assert.True(result.IsFailure);
        _repository.Verify(r => r.UpdateAsync(It.IsAny<PaymentLink>()), Times.Never);
    }

    [Fact]
    public async Task RedeemLink_WhenValid_RedeemsSuccessfully()
    {
        // Arrange
        var link = MakeActiveLink();
        var transactionId = Guid.NewGuid();
        var token = GetToken(link);

        _repository.Setup(r => r.GetByTokenAsync(token))
            .ReturnsAsync(link);

        // Act
        var result = await _service.RedeemLinkAsync(token, BuyerUserId, transactionId);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Value);
        Assert.Equal("Used", result.Value.Status);
        Assert.Equal(BuyerUserId, result.Value.BuyerUserId);
        Assert.Equal(transactionId, result.Value.TransactionId);

        _repository.Verify(r => r.UpdateAsync(It.Is<PaymentLink>(l =>
            l.Status == PaymentLinkStatus.Used &&
            l.BuyerUserId == BuyerUserId &&
            l.TransactionId == transactionId)), Times.Once);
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
            new(SellerUserId, "ActiveLink", 1, 1000m, "NGN", DateTime.UtcNow.AddDays(7)),
            new(SellerUserId, "ActiveLink2", 1, 2000m, "NGN", DateTime.UtcNow.AddDays(7)),
            new(SellerUserId, "UsedLink", 1, 3000m, "NGN", DateTime.UtcNow.AddDays(7)),
            new(SellerUserId, "ExpiredLink", 1, 4000m, "NGN", DateTime.UtcNow.AddDays(-1)),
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
            new(SellerUserId, "Link1", 1, 1000m, "NGN", DateTime.UtcNow.AddDays(7)),
            new(SellerUserId, "Link2", 2, 500m, "NGN", DateTime.UtcNow.AddDays(14)),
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

    // ── RedeemLinkAsync (additional) ────────────────────────────────────────

    [Fact]
    public async Task RedeemLink_WhenTokenInvalid_ReturnsFailure()
    {
        // Arrange — use a different token than the link's actual token
        var link = MakeActiveLink();
        var realToken = GetToken(link);

        _repository.Setup(r => r.GetByTokenAsync(It.IsAny<string>()))
            .ReturnsAsync(link);

        // Act — pass a token that doesn't match the link's internal HMAC
        var result = await _service.RedeemLinkAsync("invalid-token-that-wont-validate", BuyerUserId, Guid.NewGuid());

        // Assert
        Assert.True(result.IsFailure);
        Assert.Contains("Invalid payment link token", result.Error);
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

        var link = result.Value!;
        Assert.Equal(result.Value.Id, capturedMessage.LinkId);
        Assert.Equal(SellerUserId, capturedMessage.SellerUserId);
        Assert.Null(capturedMessage.BuyerUserId);
        Assert.Null(capturedMessage.TransactionId);
        Assert.Equal(10000m, capturedMessage.Amount);
        Assert.Equal("NGN", capturedMessage.Currency);
        Assert.Equal(200m, capturedMessage.TotalFee);
        Assert.Equal("payment-link.created", capturedMessage.EventType);
        Assert.Equal("Active", capturedMessage.Status);
        Assert.True(capturedMessage.Timestamp > DateTime.UtcNow.AddMinutes(-1));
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
        _repository.Setup(r => r.GetByTokenAsync(It.IsAny<string>()))
            .ReturnsAsync(link);

        // Act
        await _service.GetLinkAsync("valid-token");

        // Assert
        Assert.NotNull(capturedMessage);
        Assert.Equal("payment-link.viewed", capturedMessage.EventType);
        Assert.Equal(link.Id, capturedMessage.LinkId);
        Assert.Equal(SellerUserId, capturedMessage.SellerUserId);
        Assert.Null(capturedMessage.BuyerUserId);
        Assert.Null(capturedMessage.TransactionId);
        Assert.Equal("Active", capturedMessage.Status);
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
        Assert.True(capturedMessage.Timestamp >= before,
            $"Timestamp {capturedMessage.Timestamp:O} should be >= {before:O}");
        Assert.True(capturedMessage.Timestamp <= DateTime.UtcNow,
            $"Timestamp {capturedMessage.Timestamp:O} should be <= now");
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
        var link1 = new PaymentLink(SellerUserId, "Old1", 1, 100m, "NGN", DateTime.UtcNow.AddDays(-1));
        var link2 = new PaymentLink(SellerUserId, "Old2", 1, 200m, "NGN", DateTime.UtcNow.AddDays(-2));

        _repository.Setup(r => r.GetExpiredLinksAsync())
            .ReturnsAsync(new List<PaymentLink> { link1, link2 });

        // Act
        await _service.ProcessExpiredLinksAsync();

        // Assert
        Assert.Equal(PaymentLinkStatus.Expired, link1.Status);
        Assert.Equal(PaymentLinkStatus.Expired, link2.Status);
        _repository.Verify(r => r.UpdateAsync(It.IsAny<PaymentLink>()), Times.Exactly(2));
    }
}

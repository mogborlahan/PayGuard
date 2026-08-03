using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Moq;
using PayGuard.Payments.Application;
using PayGuard.Payments.Domain;
using PayGuard.Payments.Infrastructure;
using PayGuard.Shared.Abstractions;
using PayGuard.Shared.Extensions;

namespace PayGuard.Payments.Tests;

/// <summary>
/// Verifies the config-driven seller fee resolution on the settlement path:
/// the actual payout must match the SellerPayout quoted on the linked payment link
/// (snapshotted SellerFeeBps), falling back to the live SELLER_FEE_BPS registry rate.
/// </summary>
public class SettlementServiceTests
{
    private readonly Mock<TransferService> _transferService;
    private readonly Mock<IPaymentLinkRepository> _linkRepository;
    private readonly SettlementService _settlementService;

    private static readonly Guid SellerId = Guid.NewGuid();
    private static readonly Guid TransactionId = Guid.NewGuid();

    public SettlementServiceTests()
    {
        _transferService = new Mock<TransferService>(
            Mock.Of<IPaystackClient>(),
            Mock.Of<IPaymentRepository>(),
            Mock.Of<ILogger<TransferService>>(),
            Mock.Of<IConfiguration>(),
            new ProviderRegistry(
                Mock.Of<IAdapterSelector<IPaymentProviderAdapter>>(),
                Mock.Of<ILogger<ProviderRegistry>>()));

        _linkRepository = new Mock<IPaymentLinkRepository>();

        // Default: payout succeeds; capture the amount passed through.
        _transferService
            .Setup(t => t.InitiatePayoutAsync(
                It.IsAny<Guid>(), It.IsAny<decimal>(), It.IsAny<string>(), It.IsAny<string>()))
            .ReturnsAsync(Result.Success(new TransferResult(
                "TFR-TEST-001", "pending", "98000", "NGN", "RCP-001", "GTBank", "0123456789")));

        _settlementService = new SettlementService(
            _transferService.Object,
            _linkRepository.Object,
            MakeConfigProvider(),
            Mock.Of<ILogger<SettlementService>>());
    }

    /// <summary>
    /// Config provider whose registry lookups return the given bps values;
    /// keys outside the fee keys return null (so GetIntAsync falls back to 100).
    /// </summary>
    private static AdapterConfigurationProvider MakeConfigProvider(int? sellerBps = null)
    {
        return new AdapterConfigurationProvider(key => Task.FromResult<string?>(
            key == "SELLER_FEE_BPS" ? sellerBps?.ToString() : null));
    }

    private static PaymentLink MakeLinkedLink(int sellerFeeBps)
    {
        return new PaymentLink(
            SellerId, "Premium Widget", "Brand new premium widget with warranty", "Electronics",
            1, 1000m, "NGN", DateTime.UtcNow.AddDays(7), 48,
            buyerFeeBps: 100, sellerFeeBps: sellerFeeBps);
    }

    // ── InitiateSellerPayoutAsync ────────────────────────────────────────

    [Fact]
    public async Task InitiateSellerPayout_UsesSnapshottedLinkFees_AndDeductsBoth()
    {
        // Arrange — linked payment link snapshotted a 200 bps (2%) seller fee and
        // 100 bps (1%) buyer fee; escrow = 1000 (100000 kobo). Delivery fee is 0 here.
        _linkRepository.Setup(r => r.GetByTransactionIdAsync(TransactionId))
            .ReturnsAsync(MakeLinkedLink(sellerFeeBps: 200));

        // Act — gross 100000 kobo (escrow only). Fee base = escrow portion only:
        // seller fee = 2000 kobo, buyer fee = 1000 kobo, total platform fee = 3000, net = 97000
        var result = await _settlementService.InitiateSellerPayoutAsync(
            SellerId, TransactionId, 100000m, "NGN", "PG-REF-001");

        // Assert
        Assert.True(result.IsSuccess, result.Error);
        Assert.Equal(3000, result.Value!.FeeKobo);      // total platform fee (buyer + seller)
        Assert.Equal(1000, result.Value.BuyerFeeKobo);
        Assert.Equal(200, result.Value.SellerFeeBps);
        Assert.Equal(100, result.Value.BuyerFeeBps);

        // The transfer must be initiated with the NET amount (gross − total fee)
        _transferService.Verify(t => t.InitiatePayoutAsync(
            SellerId, 97000m, "NGN", "PG-REF-001"), Times.Once);
    }

    [Fact]
    public async Task InitiateSellerPayout_WithDeliveryFee_ExemptsDeliveryAndMatchesQuotedPayout()
    {
        // Arrange — link: escrow = 25000 (2500000 kobo), deliveryFee = 2000 (200000 kobo),
        // seller 100 bps, buyer 100 bps. TotalPrice = 25000*1.01 + 2000 = 27250 (2725000 kobo).
        // Quoted SellerPayout = 25000*0.99 + 2000 = 26750 (2675000 kobo).
        var link = new PaymentLink(
            SellerId, "Premium Widget", "Brand new premium widget with warranty", "Electronics",
            1, 25000m, "NGN", DateTime.UtcNow.AddDays(7), 48,
            deliveryFee: 2000m, buyerFeeBps: 100, sellerFeeBps: 100);
        _linkRepository.Setup(r => r.GetByTransactionIdAsync(TransactionId))
            .ReturnsAsync(link);

        // Act — gross = full TotalPrice in kobo (escrow + buyer fee + delivery fee)
        var result = await _settlementService.InitiateSellerPayoutAsync(
            SellerId, TransactionId, 2725000m, "NGN", "PG-REF-005");

        // Assert — fees on escrow portion ONLY (delivery exempt): 25000 kobo each.
        Assert.True(result.IsSuccess, result.Error);
        Assert.Equal(50000, result.Value!.FeeKobo);      // 25000 seller + 25000 buyer
        Assert.Equal(25000, result.Value.BuyerFeeKobo);

        // Net = 2725000 − 50000 = 2675000 kobo = exactly the quoted SellerPayout (delivery passes through).
        _transferService.Verify(t => t.InitiatePayoutAsync(
            SellerId, 2675000m, "NGN", "PG-REF-005"), Times.Once);
    }

    [Fact]
    public async Task InitiateSellerPayout_WhenNoLink_FallsBackToConfigRegistryRate()
    {
        // Arrange — no linked payment link; registry returns 300 bps (3%)
        _linkRepository.Setup(r => r.GetByTransactionIdAsync(TransactionId))
            .ReturnsAsync((PaymentLink?)null);

        var service = new SettlementService(
            _transferService.Object,
            _linkRepository.Object,
            MakeConfigProvider(sellerBps: 300),
            Mock.Of<ILogger<SettlementService>>());

        // Act — expected fee = 3000 kobo, net = 97000
        var result = await service.InitiateSellerPayoutAsync(
            SellerId, TransactionId, 100000m, "NGN", "PG-REF-002");

        // Assert
        Assert.True(result.IsSuccess, result.Error);
        Assert.Equal(3000, result.Value!.FeeKobo);
        Assert.Equal(300, result.Value.SellerFeeBps);
        Assert.Equal(0, result.Value.BuyerFeeBps); // no buyer fee on non-link transactions
        Assert.Equal(0, result.Value.BuyerFeeKobo);
        _transferService.Verify(t => t.InitiatePayoutAsync(
            SellerId, 97000m, "NGN", "PG-REF-002"), Times.Once);
    }

    [Fact]
    public async Task InitiateSellerPayout_WhenNoLinkOrConfig_DefaultsToOnePercent()
    {
        // Arrange — no link, no registry value → 100 bps (1%) default
        _linkRepository.Setup(r => r.GetByTransactionIdAsync(TransactionId))
            .ReturnsAsync((PaymentLink?)null);

        // Act — expected fee = 1000 kobo, net = 99000
        var result = await _settlementService.InitiateSellerPayoutAsync(
            SellerId, TransactionId, 100000m, "NGN", "PG-REF-003");

        // Assert
        Assert.True(result.IsSuccess, result.Error);
        Assert.Equal(1000, result.Value!.FeeKobo);
        Assert.Equal(100, result.Value.SellerFeeBps);
        _transferService.Verify(t => t.InitiatePayoutAsync(
            SellerId, 99000m, "NGN", "PG-REF-003"), Times.Once);
    }

    [Fact]
    public async Task InitiateSellerPayout_WhenTransferFails_ReturnsFailure()
    {
        // Arrange — linked link with 100 bps fee, but the transfer itself fails
        _linkRepository.Setup(r => r.GetByTransactionIdAsync(TransactionId))
            .ReturnsAsync(MakeLinkedLink(sellerFeeBps: 100));

        _transferService
            .Setup(t => t.InitiatePayoutAsync(
                It.IsAny<Guid>(), It.IsAny<decimal>(), It.IsAny<string>(), It.IsAny<string>()))
            .ReturnsAsync(Result.Failure<TransferResult>("No active payout account found"));

        // Act
        var result = await _settlementService.InitiateSellerPayoutAsync(
            SellerId, TransactionId, 100000m, "NGN", "PG-REF-004");

        // Assert — the failure propagates
        Assert.True(result.IsFailure);
        Assert.Contains("No active payout account", result.Error);
    }
}

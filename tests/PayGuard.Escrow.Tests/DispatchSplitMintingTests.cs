using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using PayGuard.Escrow.Application;
using PayGuard.Escrow.Domain;
using PayGuard.Escrow.Infrastructure;
using PayGuard.Escrow.Services;
using PayGuard.Notifications.Application;
using PayGuard.Notifications.Infrastructure;
using PayGuard.Shared.Abstractions;
using PayGuard.Shared.Enums;

namespace PayGuard.Escrow.Tests;

/// <summary>
/// DD-T30 (DEC-5): the 12-digit split is minted when the seller opens the dispatch form, not on
/// submit, so the seller can write their own half onto a slip and put that slip in the handoff
/// photo. A code that only comes into existence at submit cannot appear in a photo taken during
/// form completion — which is why the spec's slip instruction was unsatisfiable before this.
///
/// Two properties carry the security weight, and both are tested here:
///
/// 1. **The submitted dispatch reuses the minted split.** If submit regenerated the code, the
///    evidence in the seller's own photo would be validating a code that no longer exists, and
///    the whole reason for minting early would be silently undone. This is the regression that
///    matters most, and it is the reason the harness can also build a service with random codes:
///    under fixed mock codes (111111/111111) reuse and regeneration are indistinguishable.
/// 2. **Only the seller's half is ever returned.** The seller is asked to photograph their own
///    six digits. Handing them the other half would let one party complete both legs.
/// </summary>
public class DispatchSplitMintingTests
{
    private readonly Mock<EscrowRepository> _repository;
    private readonly Mock<NotificationService> _notificationService;

    public DispatchSplitMintingTests()
    {
        var escrowOptions = new DbContextOptionsBuilder<EscrowDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;
        _repository = new Mock<EscrowRepository>(new EscrowDbContext(escrowOptions));

        var notifOptions = new DbContextOptionsBuilder<NotificationDbContext>().Options;
        var notifCtx = new NotificationDbContext(notifOptions);
        var pushService = new FirebasePushService(
            Options.Create(new FirebaseOptions()),
            new DeviceTokenRepository(notifCtx),
            Mock.Of<ILogger<FirebasePushService>>());
        _notificationService = new Mock<NotificationService>(
            new NotificationRepository(notifCtx),
            new NotificationPreferenceRepository(notifCtx),
            pushService,
            Mock.Of<ILogger<NotificationService>>());
    }

    /// <summary>
    /// Builds a DeliveryService. <paramref name="fixedCodes"/> enables the mock 111111/111111
    /// pair; with it off the split is random, which is what makes a reuse assertion meaningful.
    /// </summary>
    private DeliveryService BuildService(bool fixedCodes, int? ttlMinutes = null)
    {
        var settings = new Dictionary<string, string?>
        {
            ["Delivery:UseFixedTestCodes"] = fixedCodes ? "true" : "false",
        };
        if (ttlMinutes is not null)
            settings["Delivery:DispatchCodeTtlMinutes"] = ttlMinutes.Value.ToString();

        var config = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();

        return new DeliveryService(
            _repository.Object,
            _notificationService.Object,
            new PinSplitService(),
            new MockIvrGateway(Mock.Of<ILogger<MockIvrGateway>>()),
            new IvrRateLimiter(_repository.Object, Mock.Of<ILogger<IvrRateLimiter>>()),
            new Mock<IvrRecordingService>(
                Mock.Of<IObjectStorageService>(),
                Mock.Of<IHttpClientFactory>(),
                Mock.Of<ILogger<IvrRecordingService>>()).Object,
            config,
            Mock.Of<ILogger<DeliveryService>>());
    }

    private static (Guid TxnId, Guid SellerId, Guid BuyerId, Transaction Txn) FundedFixture(decimal amount = 50_000m)
    {
        var buyerId = Guid.NewGuid();
        var sellerId = Guid.NewGuid();
        var txn = new Transaction(buyerId, sellerId, amount, "NGN", "Split minting check", 11);
        txn.MarkFunded();
        return (txn.Id, sellerId, buyerId, txn);
    }

    private void WireSaves(Guid txnId, Transaction txn)
    {
        _repository.Setup(r => r.GetByIdAsync(txnId)).ReturnsAsync(txn);
        _repository.Setup(r => r.GetDeliveryByTransactionAsync(txnId)).ReturnsAsync((DeliveryRecord?)null);
        _repository.Setup(r => r.AddDeliveryRecordAsync(It.IsAny<DeliveryRecord>())).Returns(Task.CompletedTask);
        _repository.Setup(r => r.UpdateDeliveryRecordAsync(It.IsAny<DeliveryRecord>())).Returns(Task.CompletedTask);
        _repository.Setup(r => r.UpsertRiderReputationAsync(It.IsAny<RiderReputation>())).Returns(Task.CompletedTask);
        _repository.Setup(r => r.UpdateAsync(txn)).Returns(Task.CompletedTask);
    }

    private static SubmitDispatchCommand Dispatch(Transaction txn, Guid sellerId, string photo) =>
        new(
            TransactionId: txn.Id,
            SellerId: sellerId,
            DispatchType: "InformalRider",
            RiderOrBusName: "Bike Rider",
            RiderOrBusPhone: "08012345678",
            PickupStationName: null,
            PickupStationAddress: null,
            FormalCourierName: null,
            FormalCourierTrackingCode: null,
            HandoffPhotoUrl: photo,
            HandoffPhotoTakenAt: DateTime.UtcNow,
            InformalAcknowledged: true);

    /// <summary>Backdates the split's issue timestamp so the form reads as abandoned.</summary>
    private static void AgeIvrCode(DeliveryRecord record, TimeSpan age)
    {
        typeof(DeliveryRecord)
            .GetProperty("IvrCodeIssuedAt")!
            .SetValue(record, DateTime.UtcNow - age);
    }

    // ── Minting on open ──────────────────────────────────────────────

    [Fact]
    public async Task OpenDispatchFormAsync_MintsSplitAndPersistsBothHalves()
    {
        var service = BuildService(fixedCodes: false);
        var (txnId, sellerId, _, txn) = FundedFixture();
        DeliveryRecord? saved = null;
        _repository.Setup(r => r.GetByIdAsync(txnId)).ReturnsAsync(txn);
        _repository.Setup(r => r.GetDeliveryByTransactionAsync(txnId)).ReturnsAsync((DeliveryRecord?)null);
        _repository.Setup(r => r.AddDeliveryRecordAsync(It.IsAny<DeliveryRecord>()))
            .Callback<DeliveryRecord>(r => saved = r)
            .Returns(Task.CompletedTask);

        var opened = await service.OpenDispatchFormAsync(new OpenDispatchFormCommand(txnId, sellerId));

        Assert.True(opened.IsSuccess, opened.Error);
        Assert.NotNull(saved);

        // The seller is handed their own six digits, before the form is even filled in.
        Assert.Equal(6, opened.Value!.SellerPin.Length);
        Assert.Equal(opened.Value.SellerPin, saved!.SellerPin);

        // The buyer's half exists on the record but was not returned. The record is still
        // AWAITING_DISPATCH: opening a form is not submitting a dispatch.
        Assert.Equal(6, saved.BuyerPin!.Length);
        Assert.NotNull(saved.FullCodeHash);
        Assert.Equal(DeliveryStatus.AwaitingDispatch, saved.Status);
        Assert.True(string.IsNullOrEmpty(saved.RiderOrBusName),
            "Opening a form must not look like a submitted dispatch.");
        Assert.NotNull(saved.IvrCodeIssuedAt);
    }

    [Fact]
    public async Task OpenDispatchFormAsync_ReturnsNoBuyerHalfToTheSeller()
    {
        // Structural guard. The seller is told to photograph their own six digits, so a buyer
        // half anywhere in this response would let one party complete both legs. This fails if
        // someone adds a BuyerPin to the DTO "just for debugging".
        var resultType = typeof(DispatchFormCodeResult);
        var names = resultType.GetProperties().Select(p => p.Name).ToList();

        Assert.DoesNotContain("BuyerPin", names);
        Assert.DoesNotContain("FullCodeHash", names);
        Assert.Contains("SellerPin", names);
    }

    // ── Reopen is idempotent while fresh ─────────────────────────────

    [Fact]
    public async Task OpenDispatchFormAsync_ReopenedWithinWindow_ReturnsTheSameSplit()
    {
        // A seller who closes the form and comes back must not have their photo invalidated:
        // the slip they already photographed carries the code that is still shown.
        var service = BuildService(fixedCodes: false);
        var (txnId, sellerId, _, txn) = FundedFixture();
        var record = new DeliveryRecord(txnId, txn.Amount);
        _repository.Setup(r => r.GetByIdAsync(txnId)).ReturnsAsync(txn);
        _repository.Setup(r => r.GetDeliveryByTransactionAsync(txnId)).ReturnsAsync(record);
        _repository.Setup(r => r.UpdateDeliveryRecordAsync(record)).Returns(Task.CompletedTask);

        var first = await service.OpenDispatchFormAsync(new OpenDispatchFormCommand(txnId, sellerId));
        var firstPin = first.Value!.SellerPin;
        var firstHash = record.FullCodeHash;

        var second = await service.OpenDispatchFormAsync(new OpenDispatchFormCommand(txnId, sellerId));

        Assert.True(second.IsSuccess, second.Error);
        Assert.Equal(firstPin, second.Value!.SellerPin);
        Assert.False(second.Value.Reissued);

        // Exactly one write: the first open persisted its new split, the second wrote nothing
        // because the split it returned was already the one on the record.
        _repository.Verify(r => r.UpdateDeliveryRecordAsync(record), Times.Once());
        Assert.Equal(0, record.ReissueCount);
        Assert.Equal(firstHash, record.FullCodeHash);
    }

    // ── Abandoned forms expire ───────────────────────────────────────

    [Fact]
    public async Task OpenDispatchFormAsync_ExpiredForm_IssuesAFreshSplit()
    {
        // Without this, every abandoned form leaves a live code on the record forever.
        var service = BuildService(fixedCodes: false, ttlMinutes: 60);
        var (txnId, sellerId, _, txn) = FundedFixture();
        var record = new DeliveryRecord(txnId, txn.Amount);
        _repository.Setup(r => r.GetByIdAsync(txnId)).ReturnsAsync(txn);
        _repository.Setup(r => r.GetDeliveryByTransactionAsync(txnId)).ReturnsAsync(record);
        _repository.Setup(r => r.UpdateDeliveryRecordAsync(record)).Returns(Task.CompletedTask);

        await service.OpenDispatchFormAsync(new OpenDispatchFormCommand(txnId, sellerId));
        var stalePin = record.SellerPin;
        var staleHash = record.FullCodeHash;

        AgeIvrCode(record, TimeSpan.FromHours(3));
        var reopened = await service.OpenDispatchFormAsync(new OpenDispatchFormCommand(txnId, sellerId));

        Assert.True(reopened.IsSuccess, reopened.Error);
        Assert.True(reopened.Value!.Reissued);
        Assert.NotEqual(stalePin, reopened.Value.SellerPin);

        // The stale code is dead, not merely superseded in the UI: the hash the record verifies
        // against has changed, so the old digits no longer match anything.
        Assert.NotEqual(staleHash, record.FullCodeHash);
        Assert.Equal(PinSplitService.HashCode(reopened.Value.SellerPin + record.BuyerPin), record.FullCodeHash);

        // And it is charged against the §7 cap.
        Assert.Equal(1, record.ReissueCount);
    }

    [Fact]
    public async Task OpenDispatchFormAsync_ExpiredForm_ChargesTheReissueCap()
    {
        // §7 allows 2 reissues per transaction and DD-T30 charges abandoned forms against it,
        // as the spec requires. Two expiries are served; the third is refused, and refusing it
        // must not mint a code on the way out.
        var service = BuildService(fixedCodes: false, ttlMinutes: 60);
        var (txnId, sellerId, _, txn) = FundedFixture();
        var record = new DeliveryRecord(txnId, txn.Amount);
        _repository.Setup(r => r.GetByIdAsync(txnId)).ReturnsAsync(txn);
        _repository.Setup(r => r.GetDeliveryByTransactionAsync(txnId)).ReturnsAsync(record);
        _repository.Setup(r => r.UpdateDeliveryRecordAsync(record)).Returns(Task.CompletedTask);

        // First open mints the original split; no reissue charged.
        var opened = await service.OpenDispatchFormAsync(new OpenDispatchFormCommand(txnId, sellerId));
        Assert.True(opened.IsSuccess, opened.Error);
        Assert.Equal(0, record.ReissueCount);

        // Two abandoned forms are served fresh splits.
        for (var i = 1; i <= 2; i++)
        {
            AgeIvrCode(record, TimeSpan.FromHours(3));
            var again = await service.OpenDispatchFormAsync(new OpenDispatchFormCommand(txnId, sellerId));
            Assert.True(again.IsSuccess, again.Error);
            Assert.True(again.Value!.Reissued);
            Assert.Equal(i, record.ReissueCount);
        }

        // The third is refused.
        AgeIvrCode(record, TimeSpan.FromHours(3));
        var blocked = await service.OpenDispatchFormAsync(new OpenDispatchFormCommand(txnId, sellerId));

        Assert.True(blocked.IsFailure);
        Assert.Contains("Maximum reissues", blocked.Error!, StringComparison.OrdinalIgnoreCase);

        // Fail closed: nothing was minted past the cap, and the count did not creep.
        Assert.Equal(2, record.ReissueCount);
        Assert.Null(blocked.Value);
    }

    // ── Submit reuses what open minted ───────────────────────────────

    [Fact]
    public async Task SubmitDispatchAsync_ReusesTheSplitMintedWhenTheFormOpened()
    {
        // The central guarantee of DD-T30. Random codes (not the fixed 111111 pair) so that
        // "reused" and "regenerated" are distinguishable outcomes.
        var service = BuildService(fixedCodes: false);
        var (txnId, sellerId, _, txn) = FundedFixture();
        DeliveryRecord? saved = null;
        _repository.Setup(r => r.GetByIdAsync(txnId)).ReturnsAsync(txn);
        _repository.Setup(r => r.GetDeliveryByTransactionAsync(txnId)).ReturnsAsync((DeliveryRecord?)null);
        _repository.Setup(r => r.AddDeliveryRecordAsync(It.IsAny<DeliveryRecord>()))
            .Callback<DeliveryRecord>(r => saved = r)
            .Returns(Task.CompletedTask);
        _repository.Setup(r => r.UpsertRiderReputationAsync(It.IsAny<RiderReputation>())).Returns(Task.CompletedTask);
        _repository.Setup(r => r.UpdateAsync(txn)).Returns(Task.CompletedTask);

        var opened = await service.OpenDispatchFormAsync(new OpenDispatchFormCommand(txnId, sellerId));
        var shownToSeller = opened.Value!.SellerPin;

        // The form now comes back for submit, carrying the same record the open created.
        _repository.Setup(r => r.GetDeliveryByTransactionAsync(txnId)).ReturnsAsync(saved);

        var submitted = await service.SubmitDispatchAsync(
            Dispatch(txn, sellerId, $"https://cdn.payguard.com/slip-{shownToSeller}.jpg"));

        Assert.True(submitted.IsSuccess, submitted.Error);

        // The digits the seller photographed are the digits the record now verifies against.
        Assert.Equal(shownToSeller, saved!.SellerPin);
        Assert.Equal(DeliveryStatus.DispatchPinIssued, saved.Status);
        Assert.NotNull(saved.HandoffPhotoUrl);
    }

    [Fact]
    public async Task SubmitDispatchAsync_WithoutAnOpenedForm_StillMintsOnSubmit()
    {
        // Older clients and the mock flow never call open-dispatch-form. The dispatch leg must
        // still have a code to verify against, so submit mints rather than failing.
        var service = BuildService(fixedCodes: false);
        var (txnId, sellerId, _, txn) = FundedFixture();
        DeliveryRecord? saved = null;
        WireSaves(txnId, txn);
        _repository.Setup(r => r.AddDeliveryRecordAsync(It.IsAny<DeliveryRecord>()))
            .Callback<DeliveryRecord>(r => saved = r)
            .Returns(Task.CompletedTask);

        var submitted = await service.SubmitDispatchAsync(
            Dispatch(txn, sellerId, "https://cdn.payguard.com/handoff.jpg"));

        Assert.True(submitted.IsSuccess, submitted.Error);
        Assert.NotNull(saved!.FullCodeHash);
        Assert.Equal(6, saved.SellerPin!.Length);
    }

    // ── Authorisation ────────────────────────────────────────────────

    [Fact]
    public async Task OpenDispatchFormAsync_RejectsAnyoneButTheSeller()
    {
        var service = BuildService(fixedCodes: false);
        var (txnId, sellerId, buyerId, txn) = FundedFixture();
        _repository.Setup(r => r.GetByIdAsync(txnId)).ReturnsAsync(txn);
        _repository.Setup(r => r.GetDeliveryByTransactionAsync(txnId)).ReturnsAsync((DeliveryRecord?)null);

        var asBuyer = await service.OpenDispatchFormAsync(new OpenDispatchFormCommand(txnId, buyerId));
        Assert.True(asBuyer.IsFailure);

        var asStranger = await service.OpenDispatchFormAsync(new OpenDispatchFormCommand(txnId, Guid.NewGuid()));
        Assert.True(asStranger.IsFailure);

        _repository.Verify(r => r.AddDeliveryRecordAsync(It.IsAny<DeliveryRecord>()), Times.Never);
        Assert.NotEqual(sellerId, buyerId);
    }

    [Fact]
    public async Task OpenDispatchFormAsync_AfterSubmit_IsRejected()
    {
        // A completed dispatch is closed to further form opens — otherwise a seller could keep
        // a record cycling codes after the item is in transit.
        var service = BuildService(fixedCodes: false);
        var (txnId, sellerId, _, txn) = FundedFixture();
        var record = new DeliveryRecord(txnId, txn.Amount);
        record.SubmitDispatch(
            DispatchType.InformalRider, "Bike Rider", "08012345678",
            null, null, null, null, "111111",
            "https://cdn.payguard.com/handoff.jpg", DateTime.UtcNow, informalAcknowledged: true);
        record.SetIvrCodes(PinSplitService.HashCode("111111222222"), "111111", "222222");

        _repository.Setup(r => r.GetByIdAsync(txnId)).ReturnsAsync(txn);
        _repository.Setup(r => r.GetDeliveryByTransactionAsync(txnId)).ReturnsAsync(record);

        var opened = await service.OpenDispatchFormAsync(new OpenDispatchFormCommand(txnId, sellerId));

        Assert.True(opened.IsFailure);
        Assert.Contains("already been submitted", opened.Error!, StringComparison.OrdinalIgnoreCase);
    }

    // ── TTL configuration ────────────────────────────────────────────

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public async Task OpenDispatchFormAsync_NonPositiveTtl_FallsBackToTheDefault(int badTtl)
    {
        // A zero or negative window would expire every split the instant it was minted, so a
        // bad value is treated as "not configured" rather than obeyed.
        var service = BuildService(fixedCodes: false, ttlMinutes: badTtl);
        var (txnId, sellerId, _, txn) = FundedFixture();
        var record = new DeliveryRecord(txnId, txn.Amount);
        _repository.Setup(r => r.GetByIdAsync(txnId)).ReturnsAsync(txn);
        _repository.Setup(r => r.GetDeliveryByTransactionAsync(txnId)).ReturnsAsync(record);
        _repository.Setup(r => r.UpdateDeliveryRecordAsync(record)).Returns(Task.CompletedTask);

        var opened = await service.OpenDispatchFormAsync(new OpenDispatchFormCommand(txnId, sellerId));
        Assert.True(opened.IsSuccess, opened.Error);

        // Default is 60 minutes, so a split aged 30 minutes is still good.
        AgeIvrCode(record, TimeSpan.FromMinutes(30));
        var again = await service.OpenDispatchFormAsync(new OpenDispatchFormCommand(txnId, sellerId));

        Assert.True(again.IsSuccess, again.Error);
        Assert.False(again.Value!.Reissued);
    }
}

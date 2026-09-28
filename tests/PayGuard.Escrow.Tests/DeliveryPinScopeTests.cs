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
/// Party-scoped projection of the split code — the regression guard for DD-T27.
///
/// The 12-digit IVR code is split into a seller half and a buyer half, and
/// `docs/System_Specs/Implemented/Dispatch Architecture.txt` §4/§5.3 treats that split
/// as a security control rather than a display convention. It was not one: the server
/// sent *both* halves to every caller and each client picked which one to render, so a
/// tampered or buggy client could show the other party's code and the control held only
/// as long as every client stayed honest.
///
/// These drive the real service methods rather than asserting on the enum, because the
/// interesting failure is not "is the enum right" but "did the right call site pick it"
/// — and there are six of those, each holding a different party identity.
/// </summary>
public class DeliveryPinScopeTests
{
    private static readonly Guid SellerId = Guid.NewGuid();
    private static readonly Guid BuyerId = Guid.NewGuid();
    private static readonly Guid StrangerId = Guid.NewGuid();

    private const string SellerHalf = "SELL12";
    private const string BuyerHalf = "BUYE34";

    /// <summary>
    /// A funded transaction owned by <see cref="SellerId"/> and <see cref="BuyerId"/>.
    /// The entity generates its own id, so nothing here assumes one.
    /// </summary>
    private static Transaction FundedTransaction()
    {
        var transaction = new Transaction(BuyerId, SellerId, 50_000m, "NGN", "Pin scope", 7);
        transaction.MarkFunded();
        return transaction;
    }

    /// <summary>A dispatched record carrying both halves of the split code.</summary>
    private static DeliveryRecord IssuedRecord(Guid transactionId)
    {
        var record = new DeliveryRecord(transactionId, transactionAmount: 50_000m);
        record.SubmitDispatch(
            DispatchType.InformalRider,
            "Bike Rider",
            "08012345678",
            pickupStationName: null,
            pickupStationAddress: null,
            formalCourierName: null,
            formalCourierTrackingCode: null,
            deliveryPin: "123456",
            handoffPhotoUrl: "https://cdn.payguard.com/handoff-1.jpg",
            handoffPhotoTakenAt: DateTime.UtcNow,
            informalAcknowledged: true,
            warningDisplayed: true);
        record.SetIvrCodes(
            fullCodeHash: "hash-of-both-halves",
            sellerPin: SellerHalf,
            buyerPin: BuyerHalf);
        return record;
    }

    /// <summary>
    /// Builds a service over a funded transaction that already has both halves issued.
    /// Returns the transaction id because the entity owns it.
    /// </summary>
    private static (Guid TxnId, DeliveryService Service) BuildIssued()
    {
        var transaction = FundedTransaction();
        var repo = NewRepositoryMock();
        repo.Setup(r => r.GetByIdAsync(transaction.Id)).ReturnsAsync(transaction);
        repo.Setup(r => r.GetDeliveryByTransactionAsync(transaction.Id))
            .ReturnsAsync(IssuedRecord(transaction.Id));

        return (transaction.Id, BuildService(repo.Object));
    }

    /// <summary>EscrowRepository has no parameterless constructor, so the mock needs a context.</summary>
    private static Mock<EscrowRepository> NewRepositoryMock()
    {
        var options = new DbContextOptionsBuilder<EscrowDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;
        return new Mock<EscrowRepository>(new EscrowDbContext(options));
    }

    private static DeliveryService BuildService(EscrowRepository repo)
    {
        var notifCtx = new NotificationDbContext(new DbContextOptionsBuilder<NotificationDbContext>().Options);
        var notificationService = new NotificationService(
            new NotificationRepository(notifCtx),
            new NotificationPreferenceRepository(notifCtx),
            new FirebasePushService(
                Options.Create(new FirebaseOptions()),
                new DeviceTokenRepository(notifCtx),
                Mock.Of<ILogger<FirebasePushService>>()),
            Mock.Of<ILogger<NotificationService>>());

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Delivery:UseFixedTestCodes"] = "true",
            })
            .Build();

        return new DeliveryService(
            repo,
            notificationService,
            new PinSplitService(),
            new MockIvrGateway(Mock.Of<ILogger<MockIvrGateway>>()),
            new IvrRateLimiter(repo, Mock.Of<ILogger<IvrRateLimiter>>()),
            // A class, not an interface, so the mock needs its constructor arguments even
            // though nothing in these tests records a call.
            new IvrRecordingService(
                Mock.Of<IObjectStorageService>(),
                Mock.Of<IHttpClientFactory>(),
                Mock.Of<ILogger<IvrRecordingService>>()),
            config,
            Mock.Of<ILogger<DeliveryService>>());
    }

    // ── The customer read path ────────────────────────────────────────────────

    [Fact]
    public async Task SellerReadingTheDelivery_GetsTheSellerHalfOnly()
    {
        var (txnId, service) = BuildIssued();

        var result = await service.GetDeliveryForCallerAsync(txnId, SellerId);

        Assert.NotNull(result);
        Assert.Equal(SellerHalf, result!.SellerPin);
        Assert.Null(result.BuyerPin);
    }

    [Fact]
    public async Task BuyerReadingTheDelivery_GetsTheBuyerHalfOnly()
    {
        var (txnId, service) = BuildIssued();

        var result = await service.GetDeliveryForCallerAsync(txnId, BuyerId);

        Assert.NotNull(result);
        Assert.Equal(BuyerHalf, result!.BuyerPin);
        Assert.Null(result.SellerPin);
    }

    [Fact]
    public async Task ANonPartyGetsNothingAtAll()
    {
        // Not "the record with both pins nulled" — nothing. The rider's name, phone and
        // handoff photo are the rest of the disclosure, so withholding only the code would
        // leave the same information reachable by a different route.
        var (txnId, service) = BuildIssued();

        var result = await service.GetDeliveryForCallerAsync(txnId, StrangerId);

        Assert.Null(result);
    }

    [Fact]
    public async Task AnEmptyCallerIdGetsNothing()
    {
        // A missing or unparseable user id must not read as "no opinion" and fall through to
        // a permissive default. It is the untrusted case.
        var (txnId, service) = BuildIssued();

        var result = await service.GetDeliveryForCallerAsync(txnId, Guid.Empty);

        Assert.Null(result);
    }

    [Fact]
    public async Task AMissingTransactionGetsNothingRatherThanBothPins()
    {
        // If the party cannot be resolved, the only safe answer is no record. Returning the
        // record unscoped here would both leak the code and make "transaction lookup failed"
        // indistinguishable from "transaction has no delivery".
        var transaction = FundedTransaction();
        var repo = NewRepositoryMock();
        // GetByIdAsync deliberately left unstubbed — it returns null, the default for Task<T>.
        repo.Setup(r => r.GetDeliveryByTransactionAsync(transaction.Id))
            .ReturnsAsync(IssuedRecord(transaction.Id));

        var result = await BuildService(repo.Object).GetDeliveryForCallerAsync(transaction.Id, SellerId);

        Assert.Null(result);
    }

    [Fact]
    public async Task TheNonPartyResponseCarriesNoFieldDataAtAll()
    {
        // Guards the shape of the fail-closed answer, not just its nullness: if a future change
        // returns a mostly-populated record with the codes stripped, this fails.
        var (txnId, service) = BuildIssued();

        var seller = await service.GetDeliveryForCallerAsync(txnId, SellerId);
        var stranger = await service.GetDeliveryForCallerAsync(txnId, StrangerId);

        Assert.NotNull(seller);
        Assert.Null(stranger);
    }

    // ── The documented exceptions ─────────────────────────────────────────────

    [Fact]
    public async Task TheBothPinsPathStillReturnsBothHalves()
    {
        // Admin/dispute review and the mock IVR scaffolding are the two callers entitled to
        // this. If it ever stops returning both, dispute review silently loses the evidence
        // it was given in order to keep.
        var (txnId, service) = BuildIssued();

        var result = await service.GetDeliveryWithBothPinsAsync(txnId);

        Assert.NotNull(result);
        Assert.Equal(SellerHalf, result!.SellerPin);
        Assert.Equal(BuyerHalf, result.BuyerPin);
    }

    [Fact]
    public void TheBothPinsPathTakesNoCallerIdentity()
    {
        // Structural, and the reason it is worth having: the unscoped method must not be able
        // to accept a caller id, because the moment it can, someone will pass one and believe
        // the result is party-filtered when it is not.
        var method = typeof(DeliveryService).GetMethod(nameof(DeliveryService.GetDeliveryWithBothPinsAsync));

        Assert.NotNull(method);
        Assert.Equal(["transactionId"], method!.GetParameters().Select(p => p.Name).ToList());
    }

    [Fact]
    public void TheCustomerPathDoesTakeACallerIdentity()
    {
        // The mirror of the test above. If a refactor drops the callerId, every caller would
        // have to start guessing the scope, and the compiler would not object.
        var method = typeof(DeliveryService).GetMethod(nameof(DeliveryService.GetDeliveryForCallerAsync));

        Assert.NotNull(method);
        Assert.Equal(["transactionId", "callerId"], method!.GetParameters().Select(p => p.Name).ToList());
    }

    [Fact]
    public void TheOldUnscopedReadMethodNoLongerExists()
    {
        // The pre-DD-T27 signature took no caller, so any authenticated user could read any
        // transaction's delivery record including both code halves. Its absence is the fix; if
        // it ever comes back, this fails rather than the leak returning quietly.
        var removed = typeof(DeliveryService).GetMethod(
            "GetDeliveryByTransactionAsync",
            [typeof(Guid)]);

        Assert.Null(removed);
    }

    // ── The scope type itself ─────────────────────────────────────────────────

    [Fact]
    public void PinScopeDefaultsToNeither()
    {
        // If a future projection forgets to declare a scope, `default(PinScope)` must hand
        // back nothing. The enum's zero value is the security posture, not an accident of
        // numbering.
        Assert.Equal(PinScope.Neither, default(PinScope));
        Assert.Equal(0, (int)PinScope.Neither);
    }
}

using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PayGuard.AdminApi.Infrastructure;
using PayGuard.Dispute.Infrastructure;
using PayGuard.Escrow.Domain;
using PayGuard.Escrow.Infrastructure;
using PayGuard.Identity.Domain;
using PayGuard.KYC.Infrastructure;
using PayGuard.Payments.Domain;
using PayGuard.Payments.Infrastructure;
using PayGuard.Shared.Enums;

namespace PayGuard.AdminApi.Tests.UnitTests;

public class DashboardServiceTests : IDisposable
{
    private readonly EscrowDbContext _escrowDb;
    private readonly DisputeDbContext _disputeDb;
    private readonly KYCDbContext _kycDb;
    private readonly PaymentDbContext _paymentDb;
    private readonly DashboardService _service;

    private readonly Guid _txnId1 = Guid.NewGuid();
    private readonly Guid _txnId2 = Guid.NewGuid();
    private readonly Guid _txnId3 = Guid.NewGuid();
    private readonly Guid _txnId4 = Guid.NewGuid();
    private readonly Guid _txnId5 = Guid.NewGuid();
    private readonly Guid _disputeId = Guid.NewGuid();

    public DashboardServiceTests()
    {
        // Create unique database names per test instance to avoid state leakage
        var dbName = Guid.NewGuid().ToString();

        var escrowOptions = new DbContextOptionsBuilder<EscrowDbContext>()
            .UseInMemoryDatabase($"escrow_{dbName}")
            .Options;
        var disputeOptions = new DbContextOptionsBuilder<DisputeDbContext>()
            .UseInMemoryDatabase($"dispute_{dbName}")
            .Options;
        var kycOptions = new DbContextOptionsBuilder<KYCDbContext>()
            .UseInMemoryDatabase($"kyc_{dbName}")
            .Options;
        var paymentOptions = new DbContextOptionsBuilder<PaymentDbContext>()
            .UseInMemoryDatabase($"payment_{dbName}")
            .Options;

        _escrowDb = new EscrowDbContext(escrowOptions);
        _disputeDb = new DisputeDbContext(disputeOptions);
        _kycDb = new KYCDbContext(kycOptions);
        _paymentDb = new PaymentDbContext(paymentOptions);

        // Mock UserManager — not used by GetDeliveryStatsAsync but required by constructor
        var userStoreMock = new Mock<IUserStore<ApplicationUser>>();
        var identityOptions = Microsoft.Extensions.Options.Options.Create(new IdentityOptions());
        var userManager = new Mock<UserManager<ApplicationUser>>(
            userStoreMock.Object, identityOptions,
            new Mock<IPasswordHasher<ApplicationUser>>().Object,
            Array.Empty<IUserValidator<ApplicationUser>>(),
            Array.Empty<IPasswordValidator<ApplicationUser>>(),
            new Mock<ILookupNormalizer>().Object,
            new IdentityErrorDescriber(),
            new Mock<IServiceProvider>().Object,
            new Mock<ILogger<UserManager<ApplicationUser>>>().Object);

        var logger = Mock.Of<ILogger<DashboardService>>();
        _service = new DashboardService(
            _escrowDb, _disputeDb, _kycDb, _paymentDb, userManager.Object, logger);
    }

    public void Dispose()
    {
        _escrowDb.Dispose();
        _disputeDb.Dispose();
        _kycDb.Dispose();
        _paymentDb.Dispose();
    }

    // ═══════════════════════════════════════════════
    //  Happy path — all counts correct
    // ═══════════════════════════════════════════════

    [Fact]
    public async Task GetDeliveryStatsAsync_WithMixedData_ReturnsCorrectCounts()
    {
        // Arrange
        SeedMixedDeliveries();
        SeedMixedReturns();
        SeedRiders();

        await _escrowDb.SaveChangesAsync();

        // Act
        var result = await _service.GetDeliveryStatsAsync();

        // Assert
        Assert.Equal(2, result.ActiveDeliveries);   // record1 + record2 (both DispatchSubmitted)
        Assert.Equal(1, result.FlaggedDeliveries);   // Only record2 (flagged)
        Assert.Equal(1, result.OverdueDeliveries);   // Only record3 (overdue)
        Assert.Equal(2, result.ActiveReturns);       // ReturnRequired (ret1) + ReturnDispatchSubmitted (ret2)
        Assert.Equal(1, result.OverdueReturns);      // Only ret3 (overdue)
        Assert.Equal(2, result.TotalRiders);         // 2 rider reputations
        Assert.True(result.HasData);
    }

    // ═══════════════════════════════════════════════
    //  Empty database
    // ═══════════════════════════════════════════════

    [Fact]
    public async Task GetDeliveryStatsAsync_WithNoData_ReturnsAllZeros()
    {
        // Act
        var result = await _service.GetDeliveryStatsAsync();

        // Assert
        Assert.Equal(0, result.ActiveDeliveries);
        Assert.Equal(0, result.FlaggedDeliveries);
        Assert.Equal(0, result.OverdueDeliveries);
        Assert.Equal(0, result.ActiveReturns);
        Assert.Equal(0, result.OverdueReturns);
        Assert.Equal(0, result.TotalRiders);
        Assert.False(result.HasData);
    }

    // ═══════════════════════════════════════════════
    //  Delivery statuses — only DispatchSubmitted counts as active
    // ═══════════════════════════════════════════════

    [Fact]
    public async Task GetDeliveryStatsAsync_WithVariousDeliveryStatuses_CountsActiveCorrectly()
    {
        // Arrange
        // AwaitingDispatch — NOT counted
        var awaiting = new DeliveryRecord(_txnId1, 10000m);

        // DispatchSubmitted — counted (use FormalCourier to skip photo requirement)
        var active = new DeliveryRecord(_txnId2, 20000m);
        active.SubmitDispatch(DispatchType.FormalCourier, "Active Rider", "08011111111",
            null, null, "FastCourier", "TRK001", "111111", null, null);

        // DeliveryConfirmed — NOT counted
        var confirmed = new DeliveryRecord(_txnId3, 30000m);
        confirmed.SubmitDispatch(DispatchType.FormalCourier, "Courier Co", "08022222222",
            null, null, "FastCourier", "TRK001", "222222", "http://photo.url", DateTime.UtcNow);
        // Set it as confirmed via reflection for simplicity (we're testing counts, not state machine)
        typeof(DeliveryRecord).GetProperty("Status")?.SetValue(confirmed, DeliveryStatus.DeliveryConfirmed);

        _escrowDb.DeliveryRecords.AddRange(awaiting, active, confirmed);
        await _escrowDb.SaveChangesAsync();

        // Act
        var result = await _service.GetDeliveryStatsAsync();

        // Assert
        Assert.Equal(1, result.ActiveDeliveries);
        Assert.Equal(0, result.FlaggedDeliveries);
        Assert.Equal(0, result.OverdueDeliveries);
        Assert.True(result.HasData);
    }

    // ═══════════════════════════════════════════════
    //  Flagged deliveries counted correctly
    // ═══════════════════════════════════════════════

    [Fact]
    public async Task GetDeliveryStatsAsync_WithFlaggedDeliveries_CountsFlaggedCorrectly()
    {
        // Arrange
        var active1 = CreateDispatchedDelivery(_txnId1, "08011111111");
        var flagged = CreateDispatchedDelivery(_txnId2, "08022222222");
        // Manually flag the delivery
        typeof(DeliveryRecord).GetProperty("FlaggedForReview")?.SetValue(flagged, true);
        typeof(DeliveryRecord).GetProperty("FlaggedReviewReason")?.SetValue(flagged, "Test flag");

        var active3 = CreateDispatchedDelivery(_txnId3, "08033333333");

        _escrowDb.DeliveryRecords.AddRange(active1, flagged, active3);
        await _escrowDb.SaveChangesAsync();

        // Act
        var result = await _service.GetDeliveryStatsAsync();

        // Assert
        Assert.Equal(3, result.ActiveDeliveries);  // All 3 are DispatchSubmitted
        Assert.Equal(1, result.FlaggedDeliveries); // Only the flagged one
        Assert.True(result.HasData);
    }

    // ═══════════════════════════════════════════════
    //  Return statuses — active and overdue counts
    // ═══════════════════════════════════════════════

    [Fact]
    public async Task GetDeliveryStatsAsync_WithVariousReturnStatuses_CountsActiveAndOverdueCorrectly()
    {
        // Arrange
        var retRequired = new ReturnRecord(_txnId1, _disputeId, FaultParty.SellerFault,
            CostResponsibility.Seller, DateTime.UtcNow.AddDays(3));

        var retDispatched = new ReturnRecord(_txnId2, _disputeId, FaultParty.BuyerRemorse,
            CostResponsibility.Buyer, DateTime.UtcNow.AddDays(5));
        retDispatched.SubmitReturnDispatch("Rider", "08044444444", null, "444444",
            "http://photo.url/return", DateTime.UtcNow);

        var retOverdue = new ReturnRecord(_txnId3, _disputeId, FaultParty.Indeterminate,
            CostResponsibility.Split, DateTime.UtcNow.AddDays(-1));
        // Mark overdue
        typeof(ReturnRecord).GetProperty("Status")?.SetValue(retOverdue, ReturnStatus.ReturnOverdue);

        var retConfirmed = new ReturnRecord(_txnId4, _disputeId, FaultParty.SellerFault,
            CostResponsibility.Seller, DateTime.UtcNow.AddDays(7));
        typeof(ReturnRecord).GetProperty("Status")?.SetValue(retConfirmed, ReturnStatus.ReturnReceiptConfirmed);

        _escrowDb.ReturnRecords.AddRange(retRequired, retDispatched, retOverdue, retConfirmed);
        await _escrowDb.SaveChangesAsync();

        // Act
        var result = await _service.GetDeliveryStatsAsync();

        // Assert
        Assert.Equal(2, result.ActiveReturns);       // retRequired + retDispatched
        Assert.Equal(1, result.OverdueReturns);      // retOverdue only
        Assert.True(result.HasData);
    }

    // ═══════════════════════════════════════════════
    //  Rider reputations counted
    // ═══════════════════════════════════════════════

    [Fact]
    public async Task GetDeliveryStatsAsync_WithRiderReputations_CountsRiders()
    {
        // Arrange
        _escrowDb.RiderReputations.AddRange(
            new RiderReputation("08011111111"),
            new RiderReputation("08022222222"),
            new RiderReputation("08033333333"));
        await _escrowDb.SaveChangesAsync();

        // Act
        var result = await _service.GetDeliveryStatsAsync();

        // Assert
        Assert.Equal(3, result.TotalRiders);
        Assert.True(result.HasData);
    }

    // ═══════════════════════════════════════════════
    //  Only flagged deliveries — no active/overdue
    // ═══════════════════════════════════════════════

    [Fact]
    public async Task GetDeliveryStatsAsync_WithOnlyFlagged_ReturnsOneFlagged()
    {
        // Arrange
        var disabledStatus = CreateDispatchedDelivery(_txnId1, "08011111111");
        typeof(DeliveryRecord).GetProperty("Status")?.SetValue(disabledStatus, DeliveryStatus.DeliveryConfirmed);
        typeof(DeliveryRecord).GetProperty("FlaggedForReview")?.SetValue(disabledStatus, true);

        _escrowDb.DeliveryRecords.Add(disabledStatus);
        await _escrowDb.SaveChangesAsync();

        // Act
        var result = await _service.GetDeliveryStatsAsync();

        // Assert
        Assert.Equal(0, result.ActiveDeliveries);
        Assert.Equal(1, result.FlaggedDeliveries);
        Assert.Equal(0, result.OverdueDeliveries);
        Assert.True(result.HasData);
    }

    // ═══════════════════════════════════════════════
    //  HasData is false when only completed/cancelled
    // ═══════════════════════════════════════════════

    [Fact]
    public async Task GetDeliveryStatsAsync_WithOnlyCompletedDeliveries_HasDataIsFalse()
    {
        // Arrange
        var completed = CreateDispatchedDelivery(_txnId1, "08011111111");
        typeof(DeliveryRecord).GetProperty("Status")?.SetValue(completed, DeliveryStatus.DeliveryConfirmed);

        _escrowDb.DeliveryRecords.Add(completed);
        await _escrowDb.SaveChangesAsync();

        // Act
        var result = await _service.GetDeliveryStatsAsync();

        // Assert
        Assert.Equal(0, result.ActiveDeliveries);
        Assert.Equal(0, result.FlaggedDeliveries);
        Assert.Equal(0, result.OverdueDeliveries);
        Assert.Equal(0, result.ActiveReturns);
        Assert.Equal(0, result.OverdueReturns);
        Assert.Equal(0, result.TotalRiders);
        Assert.False(result.HasData); // Only completed delivery, no riders, no returns
    }

    // ═══════════════════════════════════════════════
    //  Helpers
    // ═══════════════════════════════════════════════

    private void SeedMixedDeliveries()
    {
        // Record 1: DispatchSubmitted — counts as active
        var record1 = new DeliveryRecord(_txnId1, 50000m);
        record1.SubmitDispatch(DispatchType.InformalRider, "Rider One", "08012345678",
            null, null, null, null, "111111", "http://photo1.url", DateTime.UtcNow, true);

        // Record 2: DispatchSubmitted + Flagged — counts as active + flagged
        var record2 = new DeliveryRecord(_txnId2, 60000m);
        record2.SubmitDispatch(DispatchType.BusPark, "Bus Contact", "08023456789",
            "Park Name", "Park Address", null, null, "222222", "http://photo2.url", DateTime.UtcNow, true);
        typeof(DeliveryRecord).GetProperty("FlaggedForReview")?.SetValue(record2, true);
        typeof(DeliveryRecord).GetProperty("FlaggedReviewReason")?.SetValue(record2, "Exceeded PIN attempts");

        // Record 3: DeliveryOverdue — counts as overdue
        var record3 = new DeliveryRecord(_txnId3, 70000m);
        record3.SubmitDispatch(DispatchType.FormalCourier, "Courier Pro", "08034567890",
            null, null, "FastShip", "TRK999", "333333", null, null);
        typeof(DeliveryRecord).GetProperty("Status")?.SetValue(record3, DeliveryStatus.DeliveryOverdue);

        // Record 4: AwaitingDispatch — not counted
        var record4 = new DeliveryRecord(_txnId4, 80000m);

        // Record 5: DeliveryConfirmed — not counted (use FormalCourier to skip photo requirement)
        var record5 = new DeliveryRecord(_txnId5, 90000m);
        record5.SubmitDispatch(DispatchType.FormalCourier, "Last Rider", "08045678901",
            null, null, "FastCourier", "TRK005", "555555", null, null);
        typeof(DeliveryRecord).GetProperty("Status")?.SetValue(record5, DeliveryStatus.DeliveryConfirmed);

        _escrowDb.DeliveryRecords.AddRange(record1, record2, record3, record4, record5);
    }

    private void SeedMixedReturns()
    {
        // Ret 1: ReturnRequired — counts as active
        var ret1 = new ReturnRecord(_txnId1, _disputeId, FaultParty.SellerFault,
            CostResponsibility.Seller, DateTime.UtcNow.AddDays(3));

        // Ret 2: ReturnDispatchSubmitted — counts as active
        var ret2 = new ReturnRecord(_txnId2, _disputeId, FaultParty.BuyerRemorse,
            CostResponsibility.Buyer, DateTime.UtcNow.AddDays(5));
        ret2.SubmitReturnDispatch("Rider Return", "08055555555", null, "666666",
            "http://photo.return", DateTime.UtcNow);

        // Ret 3: ReturnOverdue — counts as overdue
        var ret3 = new ReturnRecord(_txnId3, _disputeId, FaultParty.Indeterminate,
            CostResponsibility.Split, DateTime.UtcNow.AddDays(-2));
        typeof(ReturnRecord).GetProperty("Status")?.SetValue(ret3, ReturnStatus.ReturnOverdue);

        // Ret 4: ReturnReceiptConfirmed — not counted
        var ret4 = new ReturnRecord(_txnId4, _disputeId, FaultParty.SellerFault,
            CostResponsibility.Seller, DateTime.UtcNow.AddDays(7));
        typeof(ReturnRecord).GetProperty("Status")?.SetValue(ret4, ReturnStatus.ReturnReceiptConfirmed);

        _escrowDb.ReturnRecords.AddRange(ret1, ret2, ret3, ret4);
    }

    private void SeedRiders()
    {
        _escrowDb.RiderReputations.AddRange(
            new RiderReputation("08011111111"),
            new RiderReputation("08022222222"));
    }

    /// <summary>
    /// Creates a DeliveryRecord in DispatchSubmitted status with the given phone.
    /// Uses FormalCourier dispatch to avoid requiring a photo URL.
    /// </summary>
    private DeliveryRecord CreateDispatchedDelivery(Guid txnId, string phone)
    {
        var record = new DeliveryRecord(txnId, 10000m);
        record.SubmitDispatch(DispatchType.FormalCourier, "Test Rider", phone,
            null, null, "TestCourier", "TRK001", "000000", null, null);
        return record;
    }
}

using Microsoft.EntityFrameworkCore;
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
/// Payment-link reputation sponsorship (EscrowID_Hardening spec §17–§19, roadmap
/// D-3/D-4): links created under a validated delegation are stamped with the
/// sponsor + delegation (sponsor ≠ participant, §17), and revoking the delegation
/// invalidates outstanding (un-redeemed) sponsored links while redeemed/paid links
/// keep their own lifecycle (Test 16 link half).
/// </summary>
public class PaymentLinkSponsorshipTests
{
    private readonly Mock<IPaymentLinkRepository> _repository;
    private readonly Mock<IEventBus> _eventBus;
    private readonly PaymentLinkService _service;

    private static readonly Guid SellerUserId = Guid.NewGuid();
    private static readonly Guid SponsorUserId = Guid.NewGuid();
    private static readonly Guid DelegationId = Guid.NewGuid();
    private static readonly Guid BuyerUserId = Guid.NewGuid();

    public PaymentLinkSponsorshipTests()
    {
        _repository = new Mock<IPaymentLinkRepository>();
        _eventBus = new Mock<IEventBus>();
        var configuration = new Mock<IConfiguration>();
        configuration.Setup(c => c["PaymentLink:SigningKey"]).Returns("test-signing-key-for-unit-tests");
        _service = new PaymentLinkService(
            _repository.Object, _eventBus.Object, configuration.Object,
            new AdapterConfigurationProvider(_ => Task.FromResult<string?>(null)),
            Mock.Of<ILogger<PaymentLinkService>>());
    }

    private static CreatePaymentLinkCommand MakeSponsoredCommand() => new(
        SellerUserId, "Sponsored Widget", "Detailed sponsored item description", "Electronics",
        1, 5000m, "NGN", DateTime.UtcNow.AddDays(3), 48)
    {
        LockedBuyerId = BuyerUserId,
        SponsorUserId = SponsorUserId,
        DelegationId = DelegationId,
    };

    /// <summary>
    /// D-3: a link created under a delegation is stamped with sponsor + delegation
    /// and the result surfaces them — the link truthfully labels sponsor ≠ participant.
    /// </summary>
    [Fact]
    public async Task CreateLink_WithSponsorship_StampsAndSurfacesSponsorMetadata()
    {
        PaymentLink? persisted = null;
        _repository.Setup(r => r.AddAsync(It.IsAny<PaymentLink>()))
            .Callback<PaymentLink>(l => persisted = l)
            .Returns(Task.CompletedTask);

        var result = await _service.CreateLinkAsync(MakeSponsoredCommand());

        Assert.True(result.IsSuccess);
        Assert.NotNull(persisted);
        Assert.Equal(SponsorUserId, persisted!.SponsorUserId);
        Assert.Equal(DelegationId, persisted.DelegationId);
        // Sponsor is never the seller/creator of the same link (§17).
        Assert.NotEqual(SponsorUserId, persisted.SellerUserId);
        // Result surfaces the ids so the controller can enrich the sponsor NAME.
        Assert.Equal(SponsorUserId, result.Value!.SponsorUserId);
        Assert.Equal(DelegationId, result.Value.DelegationId);
    }

    [Fact]
    public async Task CreateLink_WithoutSponsorship_NoSponsorLabels()
    {
        PaymentLink? persisted = null;
        _repository.Setup(r => r.AddAsync(It.IsAny<PaymentLink>()))
            .Callback<PaymentLink>(l => persisted = l)
            .Returns(Task.CompletedTask);

        var cmd = MakeSponsoredCommand() with { SponsorUserId = null, DelegationId = null };
        var result = await _service.CreateLinkAsync(cmd);

        Assert.True(result.IsSuccess);
        Assert.Null(persisted!.SponsorUserId);
        Assert.Null(persisted.DelegationId);
        Assert.Null(result.Value!.SponsorUserId);
        Assert.Null(result.Value.DelegationId);
    }

    /// <summary>
    /// D-4: revoking the delegation invalidates outstanding ACTIVE sponsored links.
    /// </summary>
    [Fact]
    public async Task RevokeActiveLinksByDelegation_RevokesOutstandingSponsoredLinks()
    {
        _repository.Setup(r => r.RevokeActiveByDelegationAsync(DelegationId))
            .ReturnsAsync(3);

        var revoked = await _service.RevokeActiveLinksByDelegationAsync(DelegationId);

        Assert.Equal(3, revoked);
        _repository.Verify(r => r.RevokeActiveByDelegationAsync(DelegationId), Times.Once);
    }

    /// <summary>
    /// D-4/Test 16 (link half): delegation revocation only invalidates UN-REDEEMED
    /// links. Redeemed/paid links are historical records governed by their own
    /// transaction state machine — the disposition query never touches them
    /// (asserted by the repository's WHERE clause; the service delegates as-is).
    /// </summary>
    [Fact]
    public async Task RevokeActiveLinksByDelegation_DelegatesToRepository_NoClientSideFiltering()
    {
        // The service must pass the delegation id through untouched — the ACTIVE-only
        // filtering is the repository's WHERE-clause responsibility (§7.4 semantics).
        await _service.RevokeActiveLinksByDelegationAsync(DelegationId);
        _repository.Verify(r => r.RevokeActiveByDelegationAsync(DelegationId), Times.Once);
    }

    /// <summary>
    /// D-3 entity behavior: sponsorship metadata is creation-only and immutable —
    /// lifecycle mutators never touch it (a later revocation must not rewrite
    /// history; Test 16).
    /// </summary>
    [Fact]
    public void SponsoredLink_MutatorsDoNotAlterSponsorshipAfterCreation()
    {
        var link = new PaymentLink(
            SellerUserId, "Widget", "Detailed description", "Electronics",
            1, 5000m, "NGN", DateTime.UtcNow.AddDays(3), 48,
            lockedBuyerId: BuyerUserId, authorizationVersion: 5,
            sponsorUserId: SponsorUserId, delegationId: DelegationId);

        link.Revoke();
        link.Cancel();

        Assert.Equal(SponsorUserId, link.SponsorUserId);
        Assert.Equal(DelegationId, link.DelegationId);
        Assert.Equal(PaymentLinkStatus.Cancelled, link.Status);
    }

    /// <summary>
    /// D-4/Test 16 (repository half, against REAL Postgres — the disposition is a
    /// raw-SQL conditional UPDATE that InMemory can't execute): revoking a delegation
    /// invalidates ONLY outstanding (ACTIVE) sponsored links. Redeemed/paid links
    /// are historical records governed by their own transaction state machine and
    /// must survive (§7.4); unrelated links are untouched. Skips when no Postgres
    /// is reachable (same convention as the R-1 race tests).
    /// </summary>
    [Fact]
    public async Task RevokeActiveByDelegation_RepositoryOnlyTargetsActiveLinks()
    {
        // Created here, not in a field: the fixture provisions a throwaway database, and xUnit
        // constructs this class once per test method — as a field it created a database per test
        // (six of them) and disposed none, which is exactly the leak the sweep was cleaning up.
        using var fixture = new PostgresRaceFixture();
        if (!fixture.IsAvailable)
            return; // no reachable Postgres — the contract is still pinned by the service tests

        await using var ctx = fixture.CreateContext();
        var repo = new PaymentLinkRepository(ctx);

        // Redeemed link under the delegation — must SURVIVE revocation.
        var redeemed = new PaymentLink(
            SellerUserId, "Redeemed", "Detailed description", "Electronics",
            1, 5000m, "NGN", DateTime.UtcNow.AddDays(3), 48,
            lockedBuyerId: BuyerUserId, authorizationVersion: 5,
            sponsorUserId: SponsorUserId, delegationId: DelegationId);
        redeemed.MarkRedeemed(BuyerUserId, Guid.NewGuid());
        await repo.AddAsync(redeemed);

        // Outstanding (Active) link under the delegation — must be revoked.
        var outstanding = new PaymentLink(
            SellerUserId, "Outstanding", "Detailed description", "Electronics",
            1, 5000m, "NGN", DateTime.UtcNow.AddDays(3), 48,
            lockedBuyerId: BuyerUserId, authorizationVersion: 5,
            sponsorUserId: SponsorUserId, delegationId: DelegationId);
        await repo.AddAsync(outstanding);

        // Unrelated active link (no delegation) — must survive.
        var unrelated = new PaymentLink(
            SellerUserId, "Unrelated", "Detailed description", "Electronics",
            1, 5000m, "NGN", DateTime.UtcNow.AddDays(3), 48,
            lockedBuyerId: BuyerUserId, authorizationVersion: 5);
        await repo.AddAsync(unrelated);

        var revoked = await repo.RevokeActiveByDelegationAsync(DelegationId);

        Assert.Equal(1, revoked);
        var reloaded = ctx.PaymentLinks.ToList();
        Assert.Equal(PaymentLinkStatus.Used, reloaded.Single(l => l.Id == redeemed.Id).Status);      // survivor
        Assert.Equal(PaymentLinkStatus.Revoked, reloaded.Single(l => l.Id == outstanding.Id).Status); // invalidated
        Assert.Equal(PaymentLinkStatus.Active, reloaded.Single(l => l.Id == unrelated.Id).Status);    // untouched
    }
}
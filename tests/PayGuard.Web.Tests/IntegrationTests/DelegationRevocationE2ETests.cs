using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PayGuard.Identity.Application;
using PayGuard.Payments.Application;
using PayGuard.Payments.Domain;
using PayGuard.Payments.Infrastructure;
using PayGuard.Shared.Extensions;
using PayGuard.Shared.Infrastructure;

namespace PayGuard.Web.Tests.IntegrationTests;

/// <summary>
/// E2E (full HTTP pipeline, WebApplicationFactory over InMemory): Test 16 link half +
/// Test 18 cascade through the real API. Bob delegates CreateEscrowLink to Alice;
/// Alice creates a sponsored payment link (link stamped with the delegation); Bob
/// revokes the delegation; the un-redeemed sponsored link is invalidated (Revoked)
/// end-to-end — no service mocking, no direct repository calls (roadmap D-4).
/// </summary>
public class DelegationRevocationE2ETests : IntegrationTestBase
{
    public DelegationRevocationE2ETests(CustomWebApplicationFactory factory) : base(factory) { }

    [Fact]
    public async Task RevokingDelegation_InvalidatesSponsoredLink_EndToEnd()
    {
        // ── Arrange: Bob (sponsor/delegator) and Alice (delegate/seller) ──
        var bobId = Guid.Parse("B0B00000-0000-0000-0000-00000000000B");
        var aliceId = Guid.Parse("A11CE000-0000-0000-0000-0000000000A1");
        var bobEscrowId = EscrowIdGenerator.Generate();
        var aliceEscrowId = EscrowIdGenerator.Generate();

        await EnsureUserAsync(bobId, "bob@payguard.test", "Bob", "Delegator",
            Shared.Enums.KYCStatus.Verified, escrowId: bobEscrowId);
        await EnsureUserAsync(aliceId, "alice@payguard.test", "Alice", "Delegate",
            Shared.Enums.KYCStatus.Verified, escrowId: aliceEscrowId);

        var bobClient = CreateAuthenticatedClient(bobId, "Buyer", Array.Empty<string>());
        var aliceClient = CreateAuthenticatedClient(aliceId, "Seller", new[] { "escrow:release" });

        // ── Act 1: Bob delegates CreateEscrowLink to Alice (§11, scope = 2) ──
        var createDelegation = await bobClient.PostAsync("/api/v1/delegations", ToJson(new
        {
            delegatePublicId = aliceEscrowId,
            purpose = "Alice sells items under Bob's standing",
            scope = 2, // DelegationScope.CreateEscrowLink
            expiresAt = DateTime.UtcNow.AddHours(12)
        }));
        Assert.Equal(HttpStatusCode.OK, createDelegation.StatusCode);
        var delegation = await ReadAsAsync<DelegationService.DelegationResult>(createDelegation);
        Assert.NotNull(delegation);
        Assert.Equal("Active", delegation!.Status);

        // ── Act 2: Alice creates a payment link sponsored by Bob ──
        var createLink = await aliceClient.PostAsync("/api/v1/payment-links", ToJson(new
        {
            description = "Sponsored Widget",
            detailedDescription = "A detailed sponsored widget description for the e2e flow",
            category = "Electronics",
            quantity = 1,
            unitPrice = 5000m,
            currency = "NGN",
            inspectionWindowHours = 48,
            linkType = "Open",
            sponsorPublicId = bobEscrowId
        }));
        Assert.Equal(HttpStatusCode.OK, createLink.StatusCode);
        var link = await ReadAsAsync<PaymentLinkResult>(createLink);
        Assert.NotNull(link);

        // The link is stamped with the delegation — verify at the DB layer
        // (the response surfaces sponsor ids; the stamp itself lives on the row).
        var stampedDelegationId = await ReadLinkDelegationIdAsync(link!.Id);
        Assert.Equal(delegation.Id, stampedDelegationId);

        // ── Act 3: Bob revokes the delegation (§14) ──
        var revoke = await bobClient.DeleteAsync($"/api/v1/delegations/{delegation.Id}");
        Assert.Equal(HttpStatusCode.OK, revoke.StatusCode);

        // ── Assert: the un-redeemed sponsored link is now Revoked (§14, Test 16) ──
        var finalStatus = await ReadLinkStatusAsync(link.Id);
        Assert.Equal(PaymentLinkStatus.Revoked, finalStatus);

        // The seller's own list also surfaces the invalidated link.
        var list = await aliceClient.GetAsync("/api/v1/payment-links");
        var links = await ReadAsAsync<IReadOnlyList<PaymentLinkListItemResult>>(list);
        var listed = links!.Single(l => l.Id == link.Id);
        Assert.Equal("Revoked", listed.Status);
    }

    [Fact]
    public async Task RevokingDelegation_WithoutSponsoredLinks_StillSucceeds()
    {
        // Control: revocation is not dependent on link disposition — a delegation
        // with no sponsored links revokes cleanly (the disposition is best-effort).
        var bobId = Guid.Parse("B0B10000-0000-0000-0000-00000000000B");
        var aliceId = Guid.Parse("A11CE100-0000-0000-0000-0000000000A1");
        var bobEscrowId = EscrowIdGenerator.Generate();
        var aliceEscrowId = EscrowIdGenerator.Generate();

        await EnsureUserAsync(bobId, "bob2@payguard.test", "Bob", "Delegator",
            Shared.Enums.KYCStatus.Verified, escrowId: bobEscrowId);
        await EnsureUserAsync(aliceId, "alice2@payguard.test", "Alice", "Delegate",
            Shared.Enums.KYCStatus.Verified, escrowId: aliceEscrowId);

        var bobClient = CreateAuthenticatedClient(bobId, "Buyer", Array.Empty<string>());

        var createDelegation = await bobClient.PostAsync("/api/v1/delegations", ToJson(new
        {
            delegatePublicId = aliceEscrowId,
            purpose = "Grant with no links to revoke",
            scope = 2,
            expiresAt = DateTime.UtcNow.AddHours(12)
        }));
        Assert.Equal(HttpStatusCode.OK, createDelegation.StatusCode);
        var delegation = await ReadAsAsync<DelegationService.DelegationResult>(createDelegation);

        var revoke = await bobClient.DeleteAsync($"/api/v1/delegations/{delegation!.Id}");

        Assert.Equal(HttpStatusCode.OK, revoke.StatusCode);
    }

    private async Task<Guid?> ReadLinkDelegationIdAsync(Guid linkId)
    {
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PaymentDbContext>();
        return await db.PaymentLinks.Where(l => l.Id == linkId)
            .Select(l => l.DelegationId)
            .SingleAsync();
    }

    private async Task<PaymentLinkStatus> ReadLinkStatusAsync(Guid linkId)
    {
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PaymentDbContext>();
        return await db.PaymentLinks.Where(l => l.Id == linkId)
            .Select(l => l.Status)
            .SingleAsync();
    }
}

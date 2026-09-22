using PayGuard.Web.Middleware;
using Xunit;

namespace PayGuard.Web.Tests.Middleware;

/// <summary>
/// Locks the lockdown route table to routes that actually exist.
///
/// Why this test exists: the table matched paths the app does not serve. `lockdown.releases`
/// listed `escrow/{id}/release-funds` (the route is `/release`) and a dead
/// `/api/transactions/{id}/release`; `lockdown.disputes` listed `/api/v1/disputes` (plural) and
/// `/api/v1/delivery/{id}/open-dispute` (the route is `/dispute-return`). Both aspects were
/// therefore reported as enforced by EnforcedAspects while gating nothing at all: an operator
/// setting lockdown.releases during a funds-release incident got a 200 on every release.
///
/// A pattern that stops matching is silent — no exception, no log, just a control that quietly
/// does nothing — so each aspect is asserted against a real route rather than against the regex
/// text. Paths here are taken from the served OpenAPI document (docs/api/swagger-spec.json).
/// </summary>
public class LockdownRouteTableTests
{
    /// <summary>The routes an operator expects each aspect to gate, per the middleware's own doc block.</summary>
    [Theory]
    // registration
    [InlineData("/api/v1/auth/register", "registration")]
    [InlineData("/api/auth/register", "registration")] // legacy unversioned form
    // transactions (escrow creation)
    [InlineData("/api/v1/escrow", "transactions")]
    // releases — confirm delivery, buyer release, and the auto-release sweep
    [InlineData("/api/v1/escrow/5b2f2f7e-0000-0000-0000-000000000001/confirm-delivery", "releases")]
    [InlineData("/api/v1/escrow/5b2f2f7e-0000-0000-0000-000000000001/release", "releases")]
    [InlineData("/api/v1/escrow/5b2f2f7e-0000-0000-0000-000000000001/auto-release", "releases")]
    // disputes — creation only, in all three places it can be created
    [InlineData("/api/v1/escrow/5b2f2f7e-0000-0000-0000-000000000001/dispute", "disputes")]
    [InlineData("/api/v1/dispute/5b2f2f7e-0000-0000-0000-000000000001", "disputes")]
    [InlineData("/api/v1/delivery/5b2f2f7e-0000-0000-0000-000000000001/dispute-return", "disputes")]
    public void EnforcedRoutesMapToTheirAspect(string path, string expectedAspect)
    {
        Assert.Equal(expectedAspect, LockdownMiddleware.GetMatchingAspect(path));
    }

    /// <summary>
    /// Paths that no controller serves must NOT be claimed by an aspect: matching one is how a
    /// table entry becomes decorative. Both of these were in the original table.
    /// </summary>
    [Theory]
    [InlineData("/api/v1/escrow/5b2f2f7e-0000-0000-0000-000000000001/release-funds")]
    [InlineData("/api/transactions/5b2f2f7e-0000-0000-0000-000000000001/release")]
    [InlineData("/api/v1/disputes")]
    [InlineData("/api/v1/delivery/5b2f2f7e-0000-0000-0000-000000000001/open-dispute")]
    public void RoutesThatDoNotExistAreNotMatched(string path)
    {
        Assert.Null(LockdownMiddleware.GetMatchingAspect(path));
    }

    /// <summary>
    /// Reading a dispute is not opening one. Broadening the pattern to `/dispute/.*` would also
    /// block messaging and admin resolution while a disputes lockdown is up, so the create-only
    /// boundary is pinned.
    /// </summary>
    [Theory]
    [InlineData("/api/v1/dispute/5b2f2f7e-0000-0000-0000-000000000001/messages")]
    [InlineData("/api/v1/dispute/5b2f2f7e-0000-0000-0000-000000000001/resolve")]
    [InlineData("/api/v1/dispute/5b2f2f7e-0000-0000-0000-000000000001/evidence/upload")]
    public void DisputeFollowUpActionsAreNotBlocked(string path)
    {
        Assert.Null(LockdownMiddleware.GetMatchingAspect(path));
    }

    /// <summary>Unrelated mutations must never be gated by a lockdown aspect.</summary>
    [Theory]
    [InlineData("/api/v1/auth/login")]
    [InlineData("/api/v1/payments/initialize")]
    [InlineData("/api/v1/payment-links")]
    [InlineData("/api/v1/kyc/verify-bvn")]
    public void UnrelatedRoutesAreNeverGated(string path)
    {
        Assert.Null(LockdownMiddleware.GetMatchingAspect(path));
    }

    [Fact]
    public void EnforcedAspectsAreExactlyTheDocumentedFour()
    {
        Assert.Equal(
            new[] { "disputes", "registration", "releases", "transactions" },
            LockdownMiddleware.EnforcedAspects.OrderBy(a => a, StringComparer.Ordinal));
    }
}

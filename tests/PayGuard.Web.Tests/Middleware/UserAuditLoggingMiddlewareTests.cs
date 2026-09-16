using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.DependencyInjection;
using PayGuard.Admin.Domain;
using PayGuard.Admin.Infrastructure;
using PayGuard.Web.Middleware;
using Xunit;

namespace PayGuard.Web.Tests.Middleware;

/// <summary>
/// §28/R-6 unit tests for UserAuditLoggingMiddleware — the transport-facts layer of
/// the audit inventory. Locks the behaviors the admin audit deep-links depend on
/// (design-system §5.4/§5.5): which routes get audited, EntityId parsing from the
/// path, token redaction (§29), and the "audit failure never fails the request"
/// guarantee. Uses a real AdminRepository over EF InMemory — the same pattern as
/// KYCControllerRotationTests — so rows are asserted through the actual sink.
/// </summary>
public class UserAuditLoggingMiddlewareTests
{
    private const string ScopeKey = "__scopeFactory";

    private static readonly Guid DelegationId = Guid.Parse("11111111-2222-3333-4444-555555555555");
    private static readonly Guid ActorId = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");

    private static (AdminDbContext Ctx, AdminRepository Repo) CreateAuditRepo()
    {
        var ctx = new AdminDbContext(new DbContextOptionsBuilder<AdminDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        return (ctx, new AdminRepository(ctx, Mock.Of<ILogger<AdminRepository>>()));
    }

    private static (UserAuditLoggingMiddleware Middleware, DefaultHttpContext Context)
        CreateContext(string method, string path, Guid? authenticatedUserId = null)
    {
        var context = new DefaultHttpContext();
        context.Request.Method = method;
        context.Request.Path = path;
        if (authenticatedUserId is { } uid)
        {
            var identity = new ClaimsIdentity(
                new[] { new Claim(ClaimTypes.NameIdentifier, uid.ToString()) },
                authenticationType: "Test");
            context.User = new ClaimsPrincipal(identity);
        }

        // The real pipeline resolves AdminRepository from a request scope; mirror that
        // with a minimal DI-backed IServiceScopeFactory. The factory is stashed in
        // context.Items so tests can read the rows back through the same repository.
        var (ctx, repo) = CreateAuditRepo();
        var services = new ServiceCollection()
            .AddSingleton(repo)
            .AddSingleton(ctx)
            .BuildServiceProvider();
        var scopeFactory = new TestScopeFactory(new TestScope(services));
        context.Items[ScopeKey] = scopeFactory;

        var middleware = new UserAuditLoggingMiddleware(
            _ => Task.CompletedTask, Mock.Of<ILogger<UserAuditLoggingMiddleware>>());
        return (middleware, context);
    }

    // ── EntityId parsing (the deep-link search key, §5.4) ───────────────────

    [Fact]
    public async Task InvokeAsync_DelegationsDelete_WritesAuditRowWithDelegationEntityId()
    {
        var (middleware, context) = CreateContext(
            "DELETE", $"/api/v1/delegations/{DelegationId}", authenticatedUserId: ActorId);

        await middleware.InvokeAsync(context, ScopeFactoryOf(context));

        var row = Assert.Single(AssertRows(context));
        Assert.Equal(DelegationId.ToString(), row.EntityId);
        Assert.Equal("delegation", row.EntityType);
        Assert.Equal($"DELETE /api/v1/delegations/{DelegationId}", row.Action);
        Assert.Equal("User", row.ActorType);
        Assert.Equal(ActorId, row.AdminId);
    }

    [Fact]
    public async Task InvokeAsync_MutationWithoutGuidSegment_HasEmptyEntityId()
    {
        var (middleware, context) = CreateContext("POST", "/api/v1/delegations", authenticatedUserId: ActorId);

        await middleware.InvokeAsync(context, ScopeFactoryOf(context));

        var row = Assert.Single(AssertRows(context));
        Assert.Equal(string.Empty, row.EntityId);
        Assert.Equal("delegation", row.EntityType);
    }

    // ── Route filtering ─────────────────────────────────────────────────────

    [Theory]
    [InlineData("GET", "/api/v1/transactions")]           // plain GET not audited
    [InlineData("POST", "/api/v1/auth/login")]            // auth endpoints skipped
    [InlineData("POST", "/api/health")]                   // health skipped
    [InlineData("POST", "/api/v1/paystack/webhook")]      // webhooks skipped
    [InlineData("GET", "/api/v1/transactions/active")]    // non-audited GET prefix
    public async Task InvokeAsync_UnauditedRoutes_WriteNothing(string method, string path)
    {
        var (middleware, context) = CreateContext(method, path);

        await middleware.InvokeAsync(context, ScopeFactoryOf(context));

        Assert.Empty(AssertRows(context));
    }

    [Theory]
    [InlineData("GET", "/api/v1/escrow/resolve/abc123")]  // audited GET: escrow ID verification decision
    [InlineData("GET", "/api/v1/payment-links/xyz")]      // audited GET: link view decision
    public async Task InvokeAsync_AuditedGetRoutes_WriteRow(string method, string path)
    {
        var (middleware, context) = CreateContext(method, path, authenticatedUserId: ActorId);

        await middleware.InvokeAsync(context, ScopeFactoryOf(context));

        var row = Assert.Single(AssertRows(context));
        Assert.StartsWith("GET", row.Action);
        Assert.Equal("User", row.ActorType);
    }

    // ── Redaction (§29): raw tokens never reach the hash chain ──────────────

    [Fact]
    public async Task InvokeAsync_RedeemPathWithRawToken_AuditsRedactedShape()
    {
        const string token = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
        var (middleware, context) = CreateContext(
            "POST", $"/api/v1/payment-links/{token}/redeem", authenticatedUserId: ActorId);

        await middleware.InvokeAsync(context, ScopeFactoryOf(context));

        var row = Assert.Single(AssertRows(context));
        Assert.Equal("POST /api/v1/payment-links/<redacted>/redeem", row.Action);
        Assert.DoesNotContain(token, row.Action);
        // A 64-hex token is not a GUID: EntityId stays empty.
        Assert.Equal(string.Empty, row.EntityId);
    }

    [Theory]
    [InlineData("/api/v1/payment-links/0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef/redeem",
                "/api/v1/payment-links/<redacted>/redeem")]
    [InlineData("/pay/ffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffff?x=1",
                "/pay/<redacted>?x=1")]
    public void RedactLinkTokens_ReplacesSixtyFourHexSegments(string input, string expected)
    {
        Assert.Equal(expected, UserAuditLoggingMiddleware.RedactLinkTokens(input));
    }

    [Theory]
    [InlineData("/api/v1/payment-links/abc123/redeem")]   // too short — not a token
    [InlineData("/api/v1/payment-links/")]                // nothing to redact
    public void RedactLinkTokens_LeavesShortSegmentsIntact(string input)
    {
        Assert.Equal(input, UserAuditLoggingMiddleware.RedactLinkTokens(input));
    }

    // ── Failure isolation + actor defaults ──────────────────────────────────

    [Fact]
    public async Task InvokeAsync_UnauthenticatedMutation_UsesEmptyActorGuid()
    {
        var (middleware, context) = CreateContext("POST", "/api/v1/transactions");

        await middleware.InvokeAsync(context, ScopeFactoryOf(context));

        var row = Assert.Single(AssertRows(context));
        Assert.Equal(Guid.Empty, row.AdminId);
    }

    [Fact]
    public async Task InvokeAsync_AddAuditLogAsyncThrows_RequestStillSucceeds()
    {
        // A repository whose AddAuditLogAsync throws must not break the pipeline —
        // the finally-block write is best-effort (correctness = domain state change).
        var ctx = new AdminDbContext(new DbContextOptionsBuilder<AdminDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var throwingRepo = new ThrowingAdminRepository(ctx, Mock.Of<ILogger<AdminRepository>>());
        var services = new ServiceCollection().AddSingleton<AdminRepository>(throwingRepo).BuildServiceProvider();

        var context = new DefaultHttpContext();
        context.Request.Method = "POST";
        context.Request.Path = "/api/v1/transactions";
        var middleware = new UserAuditLoggingMiddleware(
            _ => Task.CompletedTask, Mock.Of<ILogger<UserAuditLoggingMiddleware>>());

        var ex = await Record.ExceptionAsync(() =>
            middleware.InvokeAsync(context, new TestScopeFactory(new TestScope(services))));

        Assert.Null(ex);
    }

    private sealed class ThrowingAdminRepository(AdminDbContext context, ILogger<AdminRepository> logger)
        : AdminRepository(context, logger)
    {
        public override Task AddAuditLogAsync(AuditLog log)
            => throw new InvalidOperationException("audit sink down");
    }

    // ── helpers ─────────────────────────────────────────────────────────────

    /// <summary>The factory stashed in context.Items by CreateContext — the same
    /// instance InvokeAsync consumed, so reads go through the identical repository.</summary>
    private static IServiceScopeFactory ScopeFactoryOf(DefaultHttpContext context)
        => (IServiceScopeFactory)context.Items[ScopeKey]!;

    private static IReadOnlyList<AuditLog> AssertRows(DefaultHttpContext context)
    {
        var (ctx, _) = CreateAuditRepoFor(context);
        return ctx.AuditLogs.ToList();
    }

    private static (AdminDbContext, AdminRepository) CreateAuditRepoFor(DefaultHttpContext context)
    {
        var provider = ((IServiceScopeFactory)context.Items[ScopeKey]!).CreateScope().ServiceProvider;
        return (provider.GetRequiredService<AdminDbContext>(),
                provider.GetRequiredService<AdminRepository>());
    }

    private sealed class TestScope(IServiceProvider provider) : IServiceScope
    {
        public IServiceProvider ServiceProvider { get; } = provider;
        public void Dispose() { }
    }

    private sealed class TestScopeFactory(IServiceScope scope) : IServiceScopeFactory
    {
        public IServiceScope CreateScope() => scope;
    }
}

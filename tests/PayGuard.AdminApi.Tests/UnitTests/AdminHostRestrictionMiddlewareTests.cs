using System.Net;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using PayGuard.AdminApi.Middleware;

namespace PayGuard.AdminApi.Tests.UnitTests;

/// <summary>
/// Network admission control for the Admin API host.
///
/// The regression these pin: the allowlist used to match only "/admin*" and "/api[/vN]/admin*",
/// so every privileged controller whose route does not start with "admin" — api/Adapter,
/// api/credential-admin, api/delegation-admin, api/Rules, api/ScoreAppealAdmin,
/// api/ScoringConfigAdmin, api/SplitAdmin — was reachable from the public internet.
/// </summary>
public class AdminHostRestrictionMiddlewareTests
{
    private sealed class FakeHostEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Production";
        public string ApplicationName { get; set; } = "PayGuard.AdminApi.Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();

        public bool IsEnvironment(string environmentName) =>
            string.Equals(EnvironmentName, environmentName, StringComparison.OrdinalIgnoreCase);
    }

    private static (AdminHostRestrictionMiddleware Middleware, bool[] Called) Build(
        IConfiguration configuration, string environment = "Production")
    {
        var called = new[] { false };
        var middleware = new AdminHostRestrictionMiddleware(
            _ => { called[0] = true; return Task.CompletedTask; },
            configuration,
            new FakeHostEnvironment { EnvironmentName = environment },
            NullLogger<AdminHostRestrictionMiddleware>.Instance);
        return (middleware, called);
    }

    private static IConfiguration Config(params (string Key, string Value)[] settings) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(settings.ToDictionary(s => s.Key, s => (string?)s.Value))
            .Build();

    private static HttpContext Context(string path, string? remoteIp, string? forwardedFor = null)
    {
        var context = new DefaultHttpContext();
        context.Request.Path = path;
        context.Request.Method = "GET";
        context.Connection.RemoteIpAddress = remoteIp is null ? null : IPAddress.Parse(remoteIp);
        if (forwardedFor is not null)
            context.Request.Headers["X-Forwarded-For"] = forwardedFor;
        context.Response.Body = new MemoryStream();
        return context;
    }

    [Fact]
    public async Task BlocksAPublicIp_EvenThoughThePathIsNotAnAdminRoute()
    {
        var (middleware, called) = Build(Config());
        var context = Context("/api/Adapter/config", "8.8.8.8");

        await middleware.InvokeAsync(context);

        Assert.False(called[0]);
        Assert.Equal(StatusCodes.Status403Forbidden, context.Response.StatusCode);
    }

    [Theory]
    [InlineData("/api/v1/admin/config")]
    [InlineData("/api/Adapter")]
    [InlineData("/api/credential-admin/rotate")]
    [InlineData("/api/Rules")]
    [InlineData("/api/SplitAdmin")]
    [InlineData("/api/delegation-admin/delegations")]
    [InlineData("/admin/index.html")]
    [InlineData("/hubs/admin/negotiate")]
    public async Task BlocksEveryPrivilegedPathFromAPublicIp(string path)
    {
        var (middleware, called) = Build(Config());
        var context = Context(path, "203.0.113.7");

        await middleware.InvokeAsync(context);

        Assert.False(called[0]);
        Assert.Equal(StatusCodes.Status403Forbidden, context.Response.StatusCode);
    }

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("192.168.1.25")]
    [InlineData("10.1.2.3")]
    [InlineData("172.16.0.9")]
    [InlineData("172.17.0.1")]     // docker bridge
    [InlineData("::1")]
    [InlineData("::ffff:10.0.0.5")] // dual-stack IPv4-mapped peer
    public async Task AllowsInternalAddresses(string remoteIp)
    {
        var (middleware, called) = Build(Config());
        var context = Context("/api/Adapter", remoteIp);

        await middleware.InvokeAsync(context);

        Assert.True(called[0]);
        Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);
    }

    [Fact]
    public async Task BlocksAnUnknownRemoteAddress()
    {
        var (middleware, called) = Build(Config());
        var context = Context("/api/Adapter", remoteIp: null);

        await middleware.InvokeAsync(context);

        Assert.False(called[0]);
        Assert.Equal(StatusCodes.Status403Forbidden, context.Response.StatusCode);
    }

    [Fact]
    public async Task AllowsHealthProbesFromAnywhere()
    {
        var (middleware, called) = Build(Config());
        var context = Context("/api/health/ready", "8.8.8.8");

        await middleware.InvokeAsync(context);

        Assert.True(called[0]);
    }

    [Fact]
    public async Task IgnoresForwardedForWhenNoProxyIsTrusted()
    {
        // The immediate peer is inside the allowlist, so a spoofed X-Forwarded-For must not
        // change the decision — the header is attacker-controlled unless a proxy is named.
        var (middleware, called) = Build(Config());
        var context = Context("/api/Adapter", "10.0.0.9", forwardedFor: "8.8.8.8");

        await middleware.InvokeAsync(context);

        Assert.True(called[0]);
    }

    [Fact]
    public async Task HonoursForwardedForOnlyFromATrustedProxy()
    {
        var configuration = Config(("AdminAccess:TrustedProxies:0", "10.0.0.0/8"));
        var (middleware, called) = Build(configuration);
        var context = Context("/api/Adapter", "10.0.0.9", forwardedFor: "8.8.8.8, 10.0.0.9");

        await middleware.InvokeAsync(context);

        Assert.False(called[0]);
        Assert.Equal(StatusCodes.Status403Forbidden, context.Response.StatusCode);
    }

    [Fact]
    public async Task HonoursForwardedForForTheClientBehindATrustedProxy()
    {
        var configuration = Config(("AdminAccess:TrustedProxies:0", "10.0.0.0/8"));
        var (middleware, called) = Build(configuration);
        var context = Context("/api/Adapter", "10.0.0.9", forwardedFor: "192.168.5.5, 10.0.0.9");

        await middleware.InvokeAsync(context);

        Assert.True(called[0]);
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Test")]
    public async Task IsNotEnforcedInDevelopmentOrTest(string environment)
    {
        var (middleware, called) = Build(Config(), environment);
        var context = Context("/api/Adapter", "8.8.8.8");

        await middleware.InvokeAsync(context);

        Assert.True(called[0]);
    }

    [Fact]
    public async Task IsEnforcedInStaging()
    {
        var (middleware, called) = Build(Config(), "Staging");
        var context = Context("/api/Adapter", "8.8.8.8");

        await middleware.InvokeAsync(context);

        Assert.False(called[0]);
    }

    [Fact]
    public async Task CanBeForcedOnExplicitly()
    {
        var configuration = Config(("AdminAccess:EnforceNetworkRestriction", "true"));
        var (middleware, called) = Build(configuration, "Development");
        var context = Context("/api/Adapter", "8.8.8.8");

        await middleware.InvokeAsync(context);

        Assert.False(called[0]);
    }
}

using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace PayGuard.Web.Tests.IntegrationTests;

/// <summary>
/// P8 regression tests: client-supplied malformed data (e.g. non-base64 credential
/// input) used to surface as a 500/server-error event because FormatException fell
/// through the middleware's status-code switch. It must map to 400 (BAD_REQUEST per
/// the ErrorCatalog) and be classified as a client error, not a server fault.
/// </summary>
public class ExceptionHandlingMiddlewareTests
{
    private static async Task<(IHost Host, HttpClient Client)> CreateHostAsync()
    {
        var host = new HostBuilder()
            .ConfigureWebHost(webBuilder =>
            {
                webBuilder.UseTestServer();
                webBuilder.ConfigureServices(services => { });
                webBuilder.Configure(app =>
                {
                    // The real middleware from the app pipeline.
                    app.UseMiddleware<PayGuard.Web.Middleware.ExceptionHandlingMiddleware>();
                    app.Run(ctx =>
                    {
                        // Minimal stand-in for the credential-decode path that produced the
                        // 09-03 incident: decode client input without validation.
                        _ = Convert.FromBase64String(ctx.Request.Query["data"].ToString());
                        return Task.CompletedTask;
                    });
                });
            })
            .Build();
        await host.StartAsync();
        return (host, host.GetTestClient());
    }

    [Fact]
    public async Task FormatException_FromClientInput_Returns400Not500()
    {
        var (host, client) = await CreateHostAsync();
        try
        {
            using var _ = host;
            using var response = await client.GetAsync("/decode?data=not-valid-base64!!!");

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
        finally
        {
            await host.StopAsync();
        }
    }

    [Fact]
    public async Task FormatException_ResponseCarriesCatalogShape()
    {
        var (host, client) = await CreateHostAsync();
        try
        {
            using var _ = host;
            using var response = await client.GetAsync("/decode?data=@@@");
            var body = await response.Content.ReadAsStringAsync();

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Contains("BAD_REQUEST", body);
            Assert.Contains("correlationId", body);
        }
        finally
        {
            await host.StopAsync();
        }
    }

    [Fact]
    public async Task ValidInput_PassesThrough()
    {
        var (host, client) = await CreateHostAsync();
        try
        {
            using var _ = host;
            // "aGVsbG8=" == "hello" — valid base64, must not throw.
            using var response = await client.GetAsync("/decode?data=aGVsbG8=");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
        finally
        {
            await host.StopAsync();
        }
    }
}

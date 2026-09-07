using System.Net;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Moq;
using PayGuard.Dispute.Infrastructure;

namespace PayGuard.Dispute.Tests;

public class ClamAvFileScannerTests
{
    private static ClamAvFileScanner CreateScanner(
        HttpMessageHandler handler, bool enabled)
    {
        var configuration = new Mock<IConfiguration>();
        // Default: sections exist but carry no value (ConfigurationBinder NREs on null sections).
        configuration.Setup(c => c.GetSection(It.IsAny<string>())).Returns((string _) =>
        {
            var empty = new Mock<IConfigurationSection>();
            empty.SetupGet(s => s.Value).Returns((string?)null);
            return empty.Object;
        });
        if (enabled)
        {
            var section = new Mock<IConfigurationSection>();
            section.Setup(s => s.Value).Returns("true");
            configuration.Setup(c => c.GetSection("ClamAv:Enabled")).Returns(section.Object);
        }
        configuration.Setup(c => c["ClamAv:ScanUrl"]).Returns("http://clamav:3310/scan");

        var client = new HttpClient(handler);
        return new ClamAvFileScanner(client, configuration.Object,
            Mock.Of<ILogger<ClamAvFileScanner>>());
    }

    [Fact]
    public async Task Scan_Disabled_ReturnsCleanWithoutCallingScanner()
    {
        var scanner = CreateScanner(new StubHandler(HttpStatusCode.OK, "stream: OK"), enabled: false);

        var result = await scanner.ScanAsync(new MemoryStream(Encoding.UTF8.GetBytes("hello")), "a.txt");

        Assert.True(result.Clean);
        Assert.Contains("not enabled", result.Detail, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Scan_CleanResponse_ReturnsClean()
    {
        var scanner = CreateScanner(new StubHandler(HttpStatusCode.OK, "stream: OK"), enabled: true);

        var result = await scanner.ScanAsync(new MemoryStream(Encoding.UTF8.GetBytes("clean pdf")), "doc.pdf");

        Assert.True(result.Clean);
        Assert.Contains("clean", result.Detail, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Scan_FoundSignature_ReturnsThreat()
    {
        var scanner = CreateScanner(
            new StubHandler(HttpStatusCode.OK, "stream: Eicar-Test-Signature FOUND"), enabled: true);

        var result = await scanner.ScanAsync(new MemoryStream(Encoding.UTF8.GetBytes("X5O!P%@AP[4\\PZX54(P^)7CC)7}")), "eicar.txt");

        Assert.False(result.Clean);
        Assert.Equal("Eicar-Test-Signature", result.ThreatName);
        Assert.Contains("malware", result.Detail, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Scan_HttpError_FailsClosed()
    {
        var scanner = CreateScanner(new StubHandler(HttpStatusCode.InternalServerError, "boom"), enabled: true);

        var result = await scanner.ScanAsync(new MemoryStream(Encoding.UTF8.GetBytes("x")), "a.png");

        Assert.False(result.Clean);
        Assert.Contains("HTTP 500", result.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Scan_UnreachableScanner_FailsClosed()
    {
        var scanner = CreateScanner(new ThrowingHandler(new IOException("connection refused")), enabled: true);

        var result = await scanner.ScanAsync(new MemoryStream(Encoding.UTF8.GetBytes("x")), "a.png");

        Assert.False(result.Clean);
        Assert.Contains("unavailable", result.Detail, StringComparison.OrdinalIgnoreCase);
    }

    private class StubHandler : HttpMessageHandler
    {
        private readonly HttpStatusCode _status;
        private readonly string _body;

        public StubHandler(HttpStatusCode status, string body)
        {
            _status = status;
            _body = body;
        }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(_status)
            {
                Content = new StringContent(_body)
            });
    }

    private class ThrowingHandler : HttpMessageHandler
    {
        private readonly Exception _exception;

        public ThrowingHandler(Exception exception) => _exception = exception;

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromException<HttpResponseMessage>(_exception);
    }
}

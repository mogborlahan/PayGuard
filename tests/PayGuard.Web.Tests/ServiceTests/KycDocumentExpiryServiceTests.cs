using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PayGuard.KYC.Domain;
using PayGuard.KYC.Infrastructure;
using PayGuard.Shared.Abstractions;
using PayGuard.Shared.Enums;
using PayGuard.Web.Infrastructure;
using System.Reflection;

namespace PayGuard.Web.Tests.ServiceTests;

public class KycDocumentExpiryServiceTests : IDisposable
{
    private readonly KYCDbContext _kycCtx;
    private readonly KYCService _kycService;
    private readonly Mock<ILogger<KycDocumentExpiryService>> _logger;
    private readonly KycDocumentExpiryService _service;

    public KycDocumentExpiryServiceTests()
    {
        // Real InMemory database per test instance
        var dbName = Guid.NewGuid().ToString();
        var options = new DbContextOptionsBuilder<KYCDbContext>()
            .UseInMemoryDatabase(databaseName: dbName)
            .Options;
        _kycCtx = new KYCDbContext(options);
        var realRepo = new KYCRepository(_kycCtx);
        _kycService = new KYCService(realRepo, Options.Create(new KycExpiryOptions()));

        _logger = new Mock<ILogger<KycDocumentExpiryService>>();

        var serviceProvider = new Mock<IServiceProvider>();
        serviceProvider.Setup(sp => sp.GetService(typeof(KYCService)))
            .Returns(_kycService);

        var scope = new Mock<IServiceScope>();
        scope.Setup(s => s.ServiceProvider).Returns(serviceProvider.Object);

        var scopeFactory = new Mock<IServiceScopeFactory>();
        scopeFactory.Setup(sf => sf.CreateScope()).Returns(scope.Object);

        var expiryOptions = Options.Create(new KycExpiryOptions
        {
            CheckInterval = TimeSpan.FromHours(24)
        });

        _service = new KycDocumentExpiryService(scopeFactory.Object, expiryOptions, _logger.Object);
    }

    // ── Helpers ────────────────────────────────────────────────────────

    /// <summary>Sets ExpiresAt via reflection since the property setter is private.</summary>
    private static void SetExpiresAt(KYCDocument doc, DateTime expiresAt)
    {
        var prop = typeof(KYCDocument).GetProperty("ExpiresAt", BindingFlags.Public | BindingFlags.Instance)!;
        prop.SetValue(doc, expiresAt);
    }

    /// <summary>Creates and seeds an approved document with the given expiry.</summary>
    private async Task<KYCDocument> SeedDocumentAsync(DateTime expiresAt)
    {
        var doc = new KYCDocument(Guid.NewGuid(), DocumentType.NationalId, "https://test.com/doc.jpg");
        doc.Approve(Guid.NewGuid(), "Approved");
        SetExpiresAt(doc, expiresAt);
        _kycCtx.KYCDocuments.Add(doc);
        await _kycCtx.SaveChangesAsync();
        return doc;
    }

    /// <summary>
    /// Polls until the predicate is satisfied or the timeout elapses.
    /// The background service processes on its own thread, so a fixed
    /// sleep is flaky under parallel test execution — polling for the
    /// expected state makes the tests deterministic regardless of load.
    /// </summary>
    private static async Task WaitUntilAsync(Func<bool> condition, string failureMessage)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (DateTime.UtcNow < deadline)
        {
            if (condition())
            {
                return;
            }
            await Task.Delay(50);
        }
        Assert.Fail($"Timed out waiting for background service: {failureMessage}");
    }

    /// <summary>True once the service has completed its first pass (started log + pass outcome log).</summary>
    private bool FirstPassCompleted() => _logger.Invocations.Count >= 2;

    // ── Tests ──────────────────────────────────────────────────────────

    [Fact]
    public async Task ExpiresDocuments_ThatHavePassedExpiryDate()
    {
        // Arrange — seed a document that expired 5 days ago
        var expiredDoc = await SeedDocumentAsync(DateTime.UtcNow.AddDays(-5));

        // Act
        await _service.StartAsync(CancellationToken.None);
        await WaitUntilAsync(
            () => _kycCtx.KYCDocuments.Any(d => d.Id == expiredDoc.Id && d.Status == KYCStatus.Expired),
            "the expired document was not marked as expired");
        await _service.StopAsync(CancellationToken.None);

        // Assert — the document should be marked as expired
        var processed = await _kycCtx.KYCDocuments.FindAsync(expiredDoc.Id);
        Assert.NotNull(processed);
        Assert.Equal(KYCStatus.Expired, processed!.Status);
        Assert.NotNull(processed.ExpiredAt);
    }

    [Fact]
    public async Task SkipsDocuments_WithFutureExpiryDate()
    {
        // Arrange — seed a document that expires in 30 days (still valid)
        await SeedDocumentAsync(DateTime.UtcNow.AddDays(30));

        // Act — wait for the service to complete its first pass, then assert nothing expired
        await _service.StartAsync(CancellationToken.None);
        await WaitUntilAsync(FirstPassCompleted, "the service never completed its first pass");
        await _service.StopAsync(CancellationToken.None);

        // Assert — no documents should be expired
        var expiredCount = await _kycCtx.KYCDocuments.CountAsync(d => d.Status == KYCStatus.Expired);
        Assert.Equal(0, expiredCount);
    }

    [Fact]
    public async Task DoesNothing_WhenNoExpiredDocuments()
    {
        // Act — wait for the service to complete its first pass (no documents seeded at all)
        await _service.StartAsync(CancellationToken.None);
        await WaitUntilAsync(FirstPassCompleted, "the service never completed its first pass");
        await _service.StopAsync(CancellationToken.None);

        // Assert
        var expiredCount = await _kycCtx.KYCDocuments.CountAsync(d => d.Status == KYCStatus.Expired);
        Assert.Equal(0, expiredCount);
    }

    [Fact]
    public async Task ExpiresOnlyExpiredDocuments_WhenMixed()
    {
        // Arrange — one expired, one still valid
        var expiredDoc = await SeedDocumentAsync(DateTime.UtcNow.AddDays(-10));
        await SeedDocumentAsync(DateTime.UtcNow.AddDays(30));

        // Act
        await _service.StartAsync(CancellationToken.None);
        await WaitUntilAsync(
            () => _kycCtx.KYCDocuments.Count(d => d.Status == KYCStatus.Expired) == 1,
            "exactly one document was not marked as expired");
        await _service.StopAsync(CancellationToken.None);

        // Assert — only the expired document should be expired
        var expiredDocs = await _kycCtx.KYCDocuments.Where(d => d.Status == KYCStatus.Expired).ToListAsync();
        Assert.Single(expiredDocs);
        Assert.Equal(expiredDoc.Id, expiredDocs[0].Id);
    }

    [Fact]
    public async Task StopsGracefully_OnCancellation()
    {
        // Arrange
        await SeedDocumentAsync(DateTime.UtcNow.AddDays(-5));

        // Act — start and stop should not throw
        await _service.StartAsync(CancellationToken.None);
        await WaitUntilAsync(
            () => _kycCtx.KYCDocuments.Any(d => d.Status == KYCStatus.Expired),
            "the document was not expired before cancellation");
        await _service.StopAsync(CancellationToken.None);

        // Assert — document should have been expired before cancellation
        var expiredCount = await _kycCtx.KYCDocuments.CountAsync(d => d.Status == KYCStatus.Expired);
        Assert.Equal(1, expiredCount);
    }

    public void Dispose()
    {
        _kycCtx.Dispose();
    }
}

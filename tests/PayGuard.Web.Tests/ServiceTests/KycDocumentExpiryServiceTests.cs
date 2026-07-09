using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using PayGuard.KYC.Domain;
using PayGuard.KYC.Infrastructure;
using PayGuard.Shared.Enums;
using PayGuard.Web.Infrastructure;

namespace PayGuard.Web.Tests.ServiceTests;

public class KycDocumentExpiryServiceTests : IDisposable
{
    private readonly KYCDbContext _kycCtx;
    private readonly KYCRepository _kycRepo;
    private readonly KYCService _kycService;
    private readonly Mock<IServiceScopeFactory> _scopeFactory;
    private readonly Mock<IServiceScope> _scope;
    private readonly Mock<IServiceProvider> _serviceProvider;
    private readonly Mock<ILogger<KycDocumentExpiryService>> _logger;
    private readonly IOptions<KycExpiryOptions> _options;

    public KycDocumentExpiryServiceTests()
    {
        // Use InMemory database so the real KYCRepository and KYCService work
        var dbName = Guid.NewGuid().ToString();
        var kycOptions = new DbContextOptionsBuilder<KYCDbContext>()
            .UseInMemoryDatabase(databaseName: dbName)
            .Options;
        _kycCtx = new KYCDbContext(kycOptions);
        _kycRepo = new KYCRepository(_kycCtx);
        _kycService = new KYCService(_kycRepo, Options.Create(new KycExpiryOptions()));

        _scopeFactory = new Mock<IServiceScopeFactory>();
        _scope = new Mock<IServiceScope>();
        _serviceProvider = new Mock<IServiceProvider>();
        _logger = new Mock<ILogger<KycDocumentExpiryService>>();
        _options = Options.Create(new KycExpiryOptions { CheckInterval = TimeSpan.FromHours(24) });

        _scopeFactory.Setup(sf => sf.CreateScope()).Returns(_scope.Object);
        _scope.Setup(s => s.ServiceProvider).Returns(_serviceProvider.Object);
        _serviceProvider.Setup(sp => sp.GetService(typeof(KYCService))).Returns(_kycService);
    }

    [Fact]
    public async Task ExpireDocumentsAsync_WhenNoExpiredDocs_DoesNothing()
    {
        // Arrange — no documents in the InMemory database
        var service = new KycDocumentExpiryService(_scopeFactory.Object, _options, _logger.Object);

        // Act
        await service.StartAsync(CancellationToken.None);
        await Task.Delay(100);
        await service.StopAsync(CancellationToken.None);

        // Assert — no exception, and nothing was expired
    }

    [Fact]
    public async Task ExpireDocumentsAsync_WhenSingleExpiredDoc_ExpiresIt()
    {
        // Arrange — seed an expired document
        var userId = Guid.NewGuid();
        var doc = new KYCDocument(userId, DocumentType.NationalId, "https://test.com/doc.jpg");
        doc.Approve(Guid.NewGuid());
        // Set expiry in the past (domain entity exposes public SetExpiryDate method)
        doc.SetExpiryDate(DateTime.UtcNow.AddDays(-1));
        _kycCtx.KYCDocuments.Add(doc);
        await _kycCtx.SaveChangesAsync();

        var service = new KycDocumentExpiryService(_scopeFactory.Object, _options, _logger.Object);

        // Act
        await service.StartAsync(CancellationToken.None);
        await Task.Delay(500);
        await service.StopAsync(CancellationToken.None);

        // Assert — document should be marked as expired
        var processedDoc = await _kycCtx.KYCDocuments.FindAsync(doc.Id);
        Assert.NotNull(processedDoc);
        Assert.Equal(KYCStatus.Expired, processedDoc!.Status);
        Assert.NotNull(processedDoc.ExpiredAt);
    }

    [Fact]
    public async Task ExpireDocumentsAsync_WhenMultipleExpiredDocs_ExpiresAll()
    {
        // Arrange — seed 3 expired documents
        for (int i = 0; i < 3; i++)
        {
            var doc = new KYCDocument(Guid.NewGuid(), DocumentType.Passport, $"https://test.com/doc{i}.jpg");
            doc.Approve(Guid.NewGuid());
            doc.SetExpiryDate(DateTime.UtcNow.AddDays(-1));
            _kycCtx.KYCDocuments.Add(doc);
        }
        await _kycCtx.SaveChangesAsync();

        var service = new KycDocumentExpiryService(_scopeFactory.Object, _options, _logger.Object);

        // Act
        await service.StartAsync(CancellationToken.None);
        await Task.Delay(500);
        await service.StopAsync(CancellationToken.None);

        // Assert — all 3 should be expired
        var expiredCount = await _kycCtx.KYCDocuments.CountAsync(d => d.Status == KYCStatus.Expired);
        Assert.Equal(3, expiredCount);
    }

    [Fact]
    public async Task ExpireDocumentsAsync_SkipsNonExpiredDocs()
    {
        // Arrange — seed 1 expired + 1 valid document
        var userId = Guid.NewGuid();
        var expiredDoc = new KYCDocument(userId, DocumentType.NationalId, "https://test.com/expired.jpg");
        expiredDoc.Approve(Guid.NewGuid());
        expiredDoc.SetExpiryDate(DateTime.UtcNow.AddDays(-1));

        var validDoc = new KYCDocument(userId, DocumentType.Passport, "https://test.com/valid.jpg");
        validDoc.Approve(Guid.NewGuid());
        validDoc.SetExpiryDate(DateTime.UtcNow.AddDays(30)); // valid for 30 more days

        _kycCtx.KYCDocuments.AddRange(expiredDoc, validDoc);
        await _kycCtx.SaveChangesAsync();

        var service = new KycDocumentExpiryService(_scopeFactory.Object, _options, _logger.Object);

        // Act
        await service.StartAsync(CancellationToken.None);
        // Give the background service enough time to run ProcessExpiredDocumentsAsync
        await Task.Delay(500);
        await service.StopAsync(CancellationToken.None);

        // Assert — only expired doc should be marked as Expired
        var expiredDocs = await _kycCtx.KYCDocuments
            .Where(d => d.Status == KYCStatus.Expired).ToListAsync();
        Assert.True(expiredDocs.Count >= 1,
            $"Expected at least 1 expired document, got {expiredDocs.Count}");
        Assert.Contains(expiredDocs, d => d.Id == expiredDoc.Id);
        Assert.DoesNotContain(expiredDocs, d => d.Id == validDoc.Id);
    }

    [Fact]
    public async Task ExecuteAsync_StopsGracefullyOnCancellation()
    {
        // Arrange
        var service = new KycDocumentExpiryService(_scopeFactory.Object, _options, _logger.Object);

        // Act — start and immediately stop should not throw
        await service.StartAsync(CancellationToken.None);
        await Task.Delay(50);
        var stopTask = service.StopAsync(CancellationToken.None);
        await stopTask;

        // Assert
        Assert.True(stopTask.IsCompletedSuccessfully);
    }

    public void Dispose()
    {
        _kycCtx.Dispose();
    }
}

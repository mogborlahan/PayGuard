using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PayGuard.KYC.Infrastructure;

namespace PayGuard.Web.Infrastructure;

/// <summary>
/// Background service that periodically checks for verified KYC documents
/// that have passed their expiry date and marks them as expired.
/// Runs on a configurable interval (default: every 24 hours).
/// </summary>
public class KycDocumentExpiryService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<KycDocumentExpiryService> _logger;
    private readonly TimeSpan _checkInterval;

    public KycDocumentExpiryService(
        IServiceScopeFactory scopeFactory,
        IOptions<KycExpiryOptions> options,
        ILogger<KycDocumentExpiryService> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
        _checkInterval = options.Value.CheckInterval;
    }

    /// <summary>
    /// Internals visible to the test harness so the expiry cycle can be
    /// triggered deterministically without waiting on the scheduling timer.
    /// </summary>
    internal async Task ExpireDocumentsAsyncPublic(CancellationToken cancellationToken) =>
        await ExpireDocumentsAsync(cancellationToken);


    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation(
            "KYC document expiry service started (check interval: {Interval})",
            _checkInterval);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ExpireDocumentsAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "Error occurred while expiring KYC documents");
            }
            catch (OperationCanceledException)
            {
                _logger.LogInformation("KYC document expiry service stopping");
                break;
            }

            try
            {
                await Task.Delay(_checkInterval, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private async Task ExpireDocumentsAsync(CancellationToken cancellationToken)
    {
        using var scope = _scopeFactory.CreateScope();
        var kycService = scope.ServiceProvider.GetRequiredService<KYCService>();

        var expiredDocs = await kycService.GetExpiredDocumentsAsync();

        if (expiredDocs.Count == 0)
        {
            _logger.LogDebug("No KYC documents to expire");
            return;
        }

        _logger.LogInformation(
            "Expiring {Count} KYC documents that have passed their expiry date",
            expiredDocs.Count);

        var expiredCount = 0;

        foreach (var document in expiredDocs)
        {
            try
            {
                await kycService.MarkDocumentExpiredAsync(document);
                expiredCount++;
                _logger.LogInformation(
                    "Expired KYC document {DocumentId} (type: {DocumentType}, user: {UserId})",
                    document.Id, document.DocumentType, document.UserId);
            }
            catch (Exception ex)
            {
                _logger.LogError(
                    ex,
                    "Failed to expire KYC document {DocumentId}",
                    document.Id);
            }
        }

        _logger.LogInformation(
            "KYC document expiry complete: {ExpiredCount}/{TotalCount} documents expired",
            expiredCount, expiredDocs.Count);
    }
}



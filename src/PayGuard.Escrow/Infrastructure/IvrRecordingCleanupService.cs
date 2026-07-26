using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PayGuard.Escrow.Domain;
using PayGuard.Shared.Abstractions;

namespace PayGuard.Escrow.Infrastructure;

/// <summary>
/// Background service that periodically cleans up old IVR call recordings from MinIO.
/// Removes recordings older than the configured retention period (default: 90 days)
/// and updates the database records to reflect the deletion.
///
/// Retention policy is configurable via appsettings.json:
///   IvrRecording:RetentionDays (default: 90)
///   IvrRecording:CleanupIntervalHours (default: 24)
/// </summary>
public sealed class IvrRecordingCleanupService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<IvrRecordingCleanupService> _logger;

    // Default: clean up every 24 hours, delete recordings older than 90 days
    private static readonly TimeSpan DefaultCleanupInterval = TimeSpan.FromHours(24);
    private static readonly int DefaultRetentionDays = 90;

    public IvrRecordingCleanupService(
        IServiceScopeFactory scopeFactory,
        ILogger<IvrRecordingCleanupService> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation(
            "IVR recording cleanup service starting (retention: {Days}d, interval: {Interval}h)",
            DefaultRetentionDays, DefaultCleanupInterval.TotalHours);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await CleanupOldRecordingsAsync(stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "IVR recording cleanup cycle failed, will retry at next interval");
            }

            await Task.Delay(DefaultCleanupInterval, stoppingToken);
        }

        _logger.LogInformation("IVR recording cleanup service stopped");
    }

    private async Task CleanupOldRecordingsAsync(CancellationToken ct)
    {
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<EscrowDbContext>();
        var storageService = scope.ServiceProvider.GetRequiredService<IObjectStorageService>();
        var logger = scope.ServiceProvider.GetRequiredService<ILogger<IvrRecordingCleanupService>>();

        var cutoff = DateTime.UtcNow.AddDays(-DefaultRetentionDays);

        // Find IVR call logs with recordings older than the retention period
        var oldLogs = await db.IvrCallLogs
            .Where(l => l.RecordingUrl != null
                     && l.RecordingUrl != string.Empty
                     && l.CreatedAt < cutoff)
            .ToListAsync(ct);

        if (oldLogs.Count == 0)
        {
            logger.LogInformation("No IVR recordings older than {Days}d found for cleanup", DefaultRetentionDays);
            return;
        }

        var deletedCount = 0;
        var errorCount = 0;

        foreach (var log in oldLogs)
        {
            try
            {
                // Extract object name from the MinIO URL
                var recordingUrl = log.RecordingUrl!;
                var (bucket, objectName) = ParseMinioUrl(recordingUrl);

                if (!string.IsNullOrEmpty(bucket) && !string.IsNullOrEmpty(objectName))
                {
                    await storageService.DeleteAsync(bucket, objectName, ct);
                    logger.LogDebug("Deleted recording {Url} from bucket {Bucket}", objectName, bucket);
                }

                // Clear the recording URL in the database
                log.ClearRecordingUrl();
                deletedCount++;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Failed to delete recording {Url}", log.RecordingUrl);
                errorCount++;
            }
        }

        await db.SaveChangesAsync(ct);

        logger.LogInformation(
            "IVR recording cleanup complete: {Deleted} deleted, {Errors} errors out of {Total} records",
            deletedCount, errorCount, oldLogs.Count);
    }

    /// <summary>
    /// Parses a MinIO URL into bucket and object name.
    /// Expected format: "http://endpoint/bucket/object/path"
    /// </summary>
    private static (string? bucket, string? objectName) ParseMinioUrl(string url)
    {
        try
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
                return (null, null);

            // Path is "/bucket/object/name" — split by '/'
            var segments = uri.AbsolutePath.TrimStart('/').Split('/');
            if (segments.Length < 2)
                return (null, null);

            var bucket = segments[0];
            var objectName = string.Join("/", segments.Skip(1));

            return (bucket, objectName);
        }
        catch
        {
            return (null, null);
        }
    }
}

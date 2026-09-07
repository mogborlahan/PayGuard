using PayGuard.Admin.Domain;
using PayGuard.Admin.Infrastructure;

namespace PayGuard.AdminApi.Infrastructure;

/// <summary>
/// Scheduled integrity verification for the immutable audit trail
/// (§ PAYGUARD_AUDIT_TRAIL_ARCHITECTURE §6).
///
/// Periodically recomputes the SHA-256 hash chain over audit_logs and confirms every
/// stored RecordHash still validates against its content + PreviousHash. Any break is
/// treated as an active-tampering signal: logged at Critical severity AND written back
/// into the audit trail itself (action "VerifyAuditChainJob"), so the verification
/// process has its own integrity story.
///
/// Configuration (all optional):
///   AuditChain__VerifyIntervalHours  — run interval (default 6)
///   AuditChain__VerifyWindowDays     — how far back each run re-verifies (default 90)
/// </summary>
public sealed class AuditChainIntegrityWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<AuditChainIntegrityWorker> _logger;
    private readonly IConfiguration _configuration;
    private static readonly TimeSpan DefaultInterval = TimeSpan.FromHours(6);

    public AuditChainIntegrityWorker(
        IServiceScopeFactory scopeFactory,
        ILogger<AuditChainIntegrityWorker> logger,
        IConfiguration configuration)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
        _configuration = configuration;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var intervalHours = _configuration.GetValue<int?>("AuditChain:VerifyIntervalHours") ?? 6;
        var interval = TimeSpan.FromHours(Math.Max(1, intervalHours));

        _logger.LogInformation("AuditChainIntegrityWorker started (interval {IntervalHours}h)", interval.TotalHours);

        // Verify shortly after boot, then on the configured interval.
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await VerifyChainOnceAsync(stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "AuditChainIntegrityWorker verification pass failed");
            }

            try
            {
                await Task.Delay(interval, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }

        _logger.LogInformation("AuditChainIntegrityWorker stopped");
    }

    private async Task VerifyChainOnceAsync(CancellationToken ct)
    {
        var windowDays = _configuration.GetValue<int?>("AuditChain:VerifyWindowDays") ?? 90;
        var from = DateTime.UtcNow.AddDays(-Math.Max(1, windowDays));

        using var scope = _scopeFactory.CreateScope();
        var audit = scope.ServiceProvider.GetRequiredService<AuditExportService>();
        var repository = scope.ServiceProvider.GetRequiredService<AdminRepository>();

        var result = await audit.VerifyChainAsync(fromDate: from, ct: ct);

        if (result.IsValid)
        {
            _logger.LogInformation(
                "Audit chain integrity OK — {Verified}/{Total} records verified over the last {WindowDays} days",
                result.VerifiedRecords, result.TotalRecords, windowDays);
            return;
        }

        // Tampering signal: log loud AND record it in the audit trail itself.
        var mismatchedIds = result.MismatchedRecordIds ?? Array.Empty<Guid>();
        var message = $"AUDIT CHAIN INTEGRITY BREACH: {result.MismatchedRecords} of {result.TotalRecords} " +
                      $"record(s) failed hash-chain verification over the last {windowDays} days " +
                      $"(ids: {string.Join(", ", mismatchedIds.Take(20))}). " +
                      "Treat as active tampering — investigate immediately.";
        _logger.LogCritical("{Message}", message);

        try
        {
            var log = new AuditLog(
                adminId: Guid.Empty,
                action: "VerifyAuditChainJob",
                entityType: "AuditLog",
                entityId: mismatchedIds.FirstOrDefault().ToString(),
                details: message,
                actorType: "SYSTEM");
            await repository.AddAuditLogAsync(log);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to record audit-chain breach event into the audit trail");
        }
    }
}
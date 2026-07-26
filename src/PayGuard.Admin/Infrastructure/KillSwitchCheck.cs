using Microsoft.Extensions.Logging;
using PayGuard.Shared.Abstractions;

namespace PayGuard.Admin.Infrastructure;

/// <summary>
/// Reads kill-switch state from the SuperAdmin configuration system.
/// Each kill switch is a config key prefixed 'kill-switch:' in admin.system_configurations.
/// Implements <see cref="IKillSwitchCheck"/> for cross-module enforcement.
/// </summary>
public class KillSwitchCheck : IKillSwitchCheck
{
    private readonly AdminRepository _repository;
    private readonly ILogger<KillSwitchCheck> _logger;

    // Cached values with short TTL to avoid hammering the DB on every request
    private DateTime _lastRefreshAt;
    private static readonly TimeSpan CacheTtl = TimeSpan.FromSeconds(30);
    private bool _cachedNewEscrowsHalted;
    private bool _cachedDisbursementsHalted;
    private bool _cachedNewRegistrationsHalted;

    public KillSwitchCheck(
        AdminRepository repository,
        ILogger<KillSwitchCheck> logger)
    {
        _repository = repository;
        _logger = logger;
    }

    public async Task<bool> IsNewEscrowsHaltedAsync(CancellationToken ct = default)
    {
        await RefreshCacheIfStaleAsync(ct);
        return _cachedNewEscrowsHalted;
    }

    public async Task<bool> IsDisbursementsHaltedAsync(CancellationToken ct = default)
    {
        await RefreshCacheIfStaleAsync(ct);
        return _cachedDisbursementsHalted;
    }

    public async Task<bool> IsNewRegistrationsHaltedAsync(CancellationToken ct = default)
    {
        await RefreshCacheIfStaleAsync(ct);
        return _cachedNewRegistrationsHalted;
    }

    private async Task RefreshCacheIfStaleAsync(CancellationToken ct)
    {
        if ((DateTime.UtcNow - _lastRefreshAt) < CacheTtl)
            return;

        try
        {
            var newEscrows = await _repository.GetConfigurationByKeyAsync("kill-switch:new-escrows");
            var disbursements = await _repository.GetConfigurationByKeyAsync("kill-switch:disbursements");
            var registrations = await _repository.GetConfigurationByKeyAsync("kill-switch:new-registrations");

            _cachedNewEscrowsHalted = newEscrows?.Value == "true";
            _cachedDisbursementsHalted = disbursements?.Value == "true";
            _cachedNewRegistrationsHalted = registrations?.Value == "true";

            _lastRefreshAt = DateTime.UtcNow;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to refresh kill-switch cache. Using stale values.");
            // On failure, keep the previous cached values to avoid false positives
            // (i.e., don't suddenly allow escrows just because the config DB is unreachable)
        }
    }
}

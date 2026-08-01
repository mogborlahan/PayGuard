using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using PayGuard.Admin.Application;
using PayGuard.Admin.Infrastructure;
using PayGuard.Escrow.Infrastructure;
using PayGuard.Payments.Infrastructure;
using PayGuard.Escrow.Services;
using PayGuard.Shared.Abstractions;

namespace PayGuard.AdminApi.Infrastructure;

/// <summary>
/// Monitors the health of all external dependencies (adapter providers and infrastructure services).
/// Tracks last-known-good timestamps, latency, fallback status, and error messages.
/// Used by the Degraded Dependencies view on the admin dashboard.
/// Follows the PayGuard Error Handling Architecture spec §5 — Fallback State Awareness.
/// 
/// Uses IServiceScopeFactory to create scoped DbContexts on each health check,
/// avoiding captive dependency issues when registered as a singleton.
/// </summary>
public class DependencyHealthMonitor
{
    private readonly IAdapterSelector<IPaymentProviderAdapter> _paymentSelector;
    private readonly IAdapterSelector<IIdentityVendorAdapter>? _identitySelector;
    private readonly IAdapterSelector<IIvrGateway>? _ivrSelector;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<DependencyHealthMonitor> _logger;

    // Cached health state with last-known-good tracking
    private readonly Dictionary<string, CachedHealthState> _cache = new();
    private readonly object _lock = new();
    private DateTime _lastRefresh = DateTime.MinValue;
    private static readonly TimeSpan CacheTtl = TimeSpan.FromSeconds(30);

    public DependencyHealthMonitor(
        IAdapterSelector<IPaymentProviderAdapter> paymentSelector,
        IAdapterSelector<IIdentityVendorAdapter>? identitySelector,
        IAdapterSelector<IIvrGateway>? ivrSelector,
        IServiceScopeFactory scopeFactory,
        ILogger<DependencyHealthMonitor> logger)
    {
        _paymentSelector = paymentSelector;
        _identitySelector = identitySelector;
        _ivrSelector = ivrSelector;
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    /// <summary>
    /// Returns the current health status of all external dependencies.
    /// Uses a 30-second TTL cache to avoid hammering downstream services.
    /// </summary>
    public async Task<DegradedDependenciesResult> GetHealthStatusAsync()
    {
        // Check if cache is still fresh
        lock (_lock)
        {
            if (DateTime.UtcNow - _lastRefresh < CacheTtl && _cache.Count > 0)
            {
                return BuildResultFromCache();
            }
        }

        // Refresh all health checks in parallel
        var results = new List<DependencyHealthResult>();
        var tasks = new List<Task>();

        tasks.Add(Task.Run(async () =>
        {
            var paymentResults = await CheckPaymentAdaptersAsync();
            lock (_lock) { results.AddRange(paymentResults); }
        }));

        tasks.Add(Task.Run(async () =>
        {
            var identityResults = await CheckIdentityAdaptersAsync();
            lock (_lock) { results.AddRange(identityResults); }
        }));

        tasks.Add(Task.Run(async () =>
        {
            var ivrResults = await CheckIvrGatewaysAsync();
            lock (_lock) { results.AddRange(ivrResults); }
        }));

        tasks.Add(Task.Run(async () =>
        {
            var infraResults = await CheckInfrastructureAsync();
            lock (_lock) { results.AddRange(infraResults); }
        }));

        await Task.WhenAll(tasks);

        // Update cache
        lock (_lock)
        {
            foreach (var r in results)
            {
                if (_cache.TryGetValue(r.Name, out var existing))
                {
                    _cache[r.Name] = existing with
                    {
                        IsHealthy = r.IsHealthy,
                        IsFallbackActive = r.IsFallbackActive,
                        LastKnownGoodAt = r.IsHealthy ? DateTime.UtcNow : existing.LastKnownGoodAt,
                        LatencyMs = r.LatencyMs,
                        ErrorMessage = r.ErrorMessage
                    };
                }
                else
                {
                    _cache[r.Name] = new CachedHealthState(
                        r.Name, r.Category, r.IsHealthy, r.IsFallbackActive,
                        r.IsHealthy ? DateTime.UtcNow : null,
                        r.LatencyMs, r.ErrorMessage, r.ActiveProvider,
                        r.AvailableCount, r.TotalCount);
                }
            }
            _lastRefresh = DateTime.UtcNow;
        }

        return BuildResultFromCache();
    }

    private async Task<List<DependencyHealthResult>> CheckPaymentAdaptersAsync()
    {
        var results = new List<DependencyHealthResult>();
        try
        {
            var sw = Stopwatch.StartNew();
            var allInfos = _paymentSelector.GetAllAdapterInfos();
            var activeProvider = _paymentSelector.ActiveProviderName;
            sw.Stop();

            var healthyCount = allInfos.Count(i => i.IsHealthy);
            var activeInfo = allInfos.FirstOrDefault(i => i.Name == activeProvider);
            var isFallback = activeInfo != null && !activeInfo.IsHealthy;

            results.Add(new DependencyHealthResult(
                Name: "Payment Gateways",
                Category: "Payment",
                IsHealthy: allInfos.Any(i => i.IsHealthy),
                IsFallbackActive: isFallback,
                LastKnownGoodAt: null, // set by cache
                LatencyMs: sw.ElapsedMilliseconds,
                ErrorMessage: isFallback ? $"Active provider '{activeProvider}' is unhealthy. Fallback mode active." : null,
                ActiveProvider: activeProvider,
                AvailableCount: healthyCount,
                TotalCount: allInfos.Count));

            foreach (var info in allInfos)
            {
                results.Add(new DependencyHealthResult(
                    Name: info.Name,
                    Category: "Payment",
                    IsHealthy: info.IsHealthy,
                    IsFallbackActive: info.Name == activeProvider && !info.IsHealthy,
                    LastKnownGoodAt: null,
                    LatencyMs: 0,
                    ErrorMessage: info.IsHealthy ? null : info.StatusMessage,
                    ActiveProvider: info.Name == activeProvider ? activeProvider : null,
                    AvailableCount: 1,
                    TotalCount: 1));
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to check payment adapter health");
            results.Add(new DependencyHealthResult(
                "Payment Gateways", "Payment", false, true, null, 0,
                $"Health check failed: {ex.Message}", null, 0, 1));
        }
        return results;
    }

    private async Task<List<DependencyHealthResult>> CheckIdentityAdaptersAsync()
    {
        var results = new List<DependencyHealthResult>();
        try
        {
            if (_identitySelector == null)
            {
                results.Add(new DependencyHealthResult(
                    "Identity (KYC)", "Identity", false, false, null, 0,
                    "Identity adapter selector not configured", null, 0, 1));
                return results;
            }

            var sw = Stopwatch.StartNew();
            var allInfos = _identitySelector.GetAllAdapterInfos();
            var activeProvider = _identitySelector.ActiveProviderName;
            sw.Stop();

            var healthyCount = allInfos.Count(i => i.IsHealthy);
            var activeInfo = allInfos.FirstOrDefault(i => i.Name == activeProvider);
            var isFallback = activeInfo != null && !activeInfo.IsHealthy;

            results.Add(new DependencyHealthResult(
                "Identity (KYC)", "Identity",
                allInfos.Any(i => i.IsHealthy), isFallback, null,
                sw.ElapsedMilliseconds,
                isFallback ? $"Active provider '{activeProvider}' is unhealthy." : null,
                activeProvider, healthyCount, allInfos.Count));

            foreach (var info in allInfos)
            {
                results.Add(new DependencyHealthResult(
                    info.Name, "Identity", info.IsHealthy,
                    info.Name == activeProvider && !info.IsHealthy, null, 0,
                    info.IsHealthy ? null : info.StatusMessage,
                    info.Name == activeProvider ? activeProvider : null, 1, 1));
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to check identity adapter health");
            results.Add(new DependencyHealthResult(
                "Identity (KYC)", "Identity", false, true, null, 0,
                $"Health check failed: {ex.Message}", null, 0, 1));
        }
        return results;
    }

    private async Task<List<DependencyHealthResult>> CheckIvrGatewaysAsync()
    {
        var results = new List<DependencyHealthResult>();
        try
        {
            if (_ivrSelector == null)
            {
                results.Add(new DependencyHealthResult(
                    "IVR (Telephony)", "Telephony", false, false, null, 0,
                    "IVR adapter selector not configured", null, 0, 1));
                return results;
            }

            var sw = Stopwatch.StartNew();
            var allInfos = _ivrSelector.GetAllAdapterInfos();
            var activeProvider = _ivrSelector.ActiveProviderName;
            sw.Stop();

            var healthyCount = allInfos.Count(i => i.IsHealthy);
            var activeInfo = allInfos.FirstOrDefault(i => i.Name == activeProvider);
            var isFallback = activeInfo != null && !activeInfo.IsHealthy;

            results.Add(new DependencyHealthResult(
                "IVR (Telephony)", "Telephony",
                allInfos.Any(i => i.IsHealthy), isFallback, null,
                sw.ElapsedMilliseconds,
                isFallback ? $"Active provider '{activeProvider}' is unhealthy." : null,
                activeProvider, healthyCount, allInfos.Count));

            foreach (var info in allInfos)
            {
                results.Add(new DependencyHealthResult(
                    info.Name, "Telephony", info.IsHealthy,
                    info.Name == activeProvider && !info.IsHealthy, null, 0,
                    info.IsHealthy ? null : info.StatusMessage,
                    info.Name == activeProvider ? activeProvider : null, 1, 1));
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to check IVR gateway health");
            results.Add(new DependencyHealthResult(
                "IVR (Telephony)", "Telephony", false, true, null, 0,
                $"Health check failed: {ex.Message}", null, 0, 1));
        }
        return results;
    }

    private async Task<List<DependencyHealthResult>> CheckInfrastructureAsync()
    {
        var results = new List<DependencyHealthResult>();

        // Check PostgreSQL
        results.Add(await CheckDatabaseAsync());

        return results;
    }

    private async Task<DependencyHealthResult> CheckDatabaseAsync()
    {
        var sw = Stopwatch.StartNew();
        try
        {
            // Use scope factory to create a fresh DbContext for each health check
            using var scope = _scopeFactory.CreateScope();
            var escrowDb = scope.ServiceProvider.GetRequiredService<EscrowDbContext>();

            // Non-relational providers (e.g. InMemory in tests) can't run a SQL probe.
            // Report healthy — there is no connection to probe, so nothing to degrade.
            // (Also null-tolerant: a mocked context may expose a null Database facade.)
            var db = escrowDb.Database;
            if (db is null || !db.IsRelational())
            {
                sw.Stop();
                return new DependencyHealthResult(
                    "PostgreSQL", "Infrastructure", true, false, DateTime.UtcNow,
                    sw.ElapsedMilliseconds, null, null, 1, 1);
            }

            await db.ExecuteSqlRawAsync("SELECT 1");
            sw.Stop();

            return new DependencyHealthResult(
                "PostgreSQL", "Infrastructure", true, false, DateTime.UtcNow,
                sw.ElapsedMilliseconds, null, null, 1, 1);
        }
        catch (Exception ex)
        {
            sw.Stop();
            return new DependencyHealthResult(
                "PostgreSQL", "Infrastructure", false, true, null,
                sw.ElapsedMilliseconds, ex.Message, null, 0, 1);
        }
    }

    private DegradedDependenciesResult BuildResultFromCache()
    {
        lock (_lock)
        {
            var all = _cache.Values
                .Select(c => new DependencyHealthResult(
                    c.Name, c.Category, c.IsHealthy, c.IsFallbackActive,
                    c.LastKnownGoodAt, c.LatencyMs, c.ErrorMessage,
                    c.ActiveProvider, c.AvailableCount, c.TotalCount))
                .ToList();

            var degraded = all.Count(d => !d.IsHealthy);
            return new DegradedDependenciesResult(all, degraded, all.Count, degraded > 0);
        }
    }

    /// <summary>
    /// Internal cached state for a dependency, used to retain last-known-good timestamps.
    /// </summary>
    private record CachedHealthState(
        string Name,
        string Category,
        bool IsHealthy,
        bool IsFallbackActive,
        DateTime? LastKnownGoodAt,
        long LatencyMs,
        string? ErrorMessage,
        string? ActiveProvider,
        int AvailableCount,
        int TotalCount);
}

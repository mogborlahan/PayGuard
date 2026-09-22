using System.Collections.Concurrent;

namespace PayGuard.Shared.Abstractions;

/// <summary>
/// Runtime adapter provider configuration loaded from the SystemConfiguration table.
/// Each adapter type (payment, identity, ivr, sms, email, voiceotp, storage) has its own
/// config prefix and set of provider entries. Configuration is cached in memory with a TTL
/// and refreshed on demand.
/// 
/// Config key conventions:
///   {prefix}.adapter.enabled        — bool (default true)
///   {prefix}.adapter.{name}_enabled  — bool (per-provider)
///   {prefix}.adapter.{name}_priority — int  (per-provider, lower=higher priority)
///   {prefix}.routing_mode            — string: "single", "manual", "auto", "user_choice"
///   {prefix}.active_provider         — string: current active provider name
/// 
/// Example:
///   payment.adapter.enabled = true
///   payment.adapter.paystack_enabled = true
///   payment.adapter.paystack_priority = 1
///   payment.adapter.flutterwave_enabled = false
///   payment.adapter.flutterwave_priority = 2
///   payment.routing_mode = single
///   payment.active_provider = paystack
/// </summary>
public class AdapterConfigurationProvider
{
    private readonly Func<string, Task<string?>> _configReader;
    private readonly ConcurrentDictionary<string, string> _cache = new();
    private DateTime _lastRefresh = DateTime.MinValue;
    private static readonly TimeSpan CacheTtl = TimeSpan.FromSeconds(30);
    private readonly object _lock = new();

    /// <summary>
    /// Creates a configuration provider backed by the given config reader function.
    /// In production, this is wired to ConfigurationService.GetConfigurationAsync().
    /// </summary>
    public AdapterConfigurationProvider(Func<string, Task<string?>> configReader)
    {
        _configReader = configReader;
    }

    /// <summary>
    /// Gets a configuration value for the given key. Uses cache with TTL.
    /// </summary>
    public async Task<string?> GetConfigAsync(string key)
    {
        // Check cache
        lock (_lock)
        {
            if (DateTime.UtcNow - _lastRefresh < CacheTtl && _cache.TryGetValue(key, out var cached))
            {
                return cached;
            }
        }

        // Fetch from backend
        var value = await _configReader(key);
        var safeValue = value ?? string.Empty;

        // Update cache
        lock (_lock)
        {
            _cache[key] = safeValue;
            _lastRefresh = DateTime.UtcNow;
        }

        return value;
    }

    /// <summary>
    /// Gets a boolean configuration value.
    /// </summary>
    public async Task<bool> GetBoolAsync(string key, bool defaultValue = false)
    {
        var value = await GetConfigAsync(key);
        if (string.IsNullOrEmpty(value))
            return defaultValue;
        return bool.TryParse(value, out var result) ? result : defaultValue;
    }

    /// <summary>
    /// Gets an integer configuration value.
    /// </summary>
    public async Task<int> GetIntAsync(string key, int defaultValue = 0)
    {
        var value = await GetConfigAsync(key);
        if (string.IsNullOrEmpty(value))
            return defaultValue;
        return int.TryParse(value, out var result) ? result : defaultValue;
    }

    /// <summary>
    /// Gets a string configuration value.
    ///
    /// An absent key and an empty value are treated identically: both fall back to
    /// <paramref name="defaultValue"/>. This matters because absent keys are cached as
    /// <see cref="string.Empty"/> (see <see cref="GetConfigAsync"/>), so a caller relying on
    /// a default used to get it only on the FIRST read in each cache window — every read
    /// inside the 30s TTL saw the cached empty string instead. That is exactly how
    /// <c>payment.active_provider</c> resolved to the registered default on one request and to
    /// <c>""</c> on the next, making the adapter selector throw
    /// "Provider '' is not registered for prefix 'payment'" — surfaced by the exception
    /// middleware as an opaque 409 CONFLICT on /payments/verify.
    /// </summary>
    public async Task<string?> GetStringAsync(string key, string? defaultValue = null)
    {
        var value = await GetConfigAsync(key);
        return string.IsNullOrWhiteSpace(value) ? defaultValue : value;
    }

    /// <summary>
    /// Returns whether any adapter is enabled for the given prefix.
    /// Checks {prefix}.adapter.enabled first, defaults to true.
    /// </summary>
    public async Task<bool> IsAdapterTypeEnabledAsync(string prefix)
    {
        return await GetBoolAsync($"{prefix}.adapter.enabled", true);
    }

    /// <summary>
    /// Returns whether a specific provider is enabled.
    /// Checks {prefix}.adapter.{name}_enabled, defaults to true.
    /// </summary>
    public async Task<bool> IsProviderEnabledAsync(string prefix, string name)
    {
        return await GetBoolAsync($"{prefix}.adapter.{name}_enabled", true);
    }

    /// <summary>
    /// Returns the priority of a specific provider.
    /// Defaults to 99 (low priority) if not configured.
    /// </summary>
    public async Task<int> GetProviderPriorityAsync(string prefix, string name)
    {
        return await GetIntAsync($"{prefix}.adapter.{name}_priority", 99);
    }

    /// <summary>
    /// Returns the current routing mode for the given prefix.
    /// </summary>
    public async Task<RoutingMode> GetRoutingModeAsync(string prefix)
    {
        var mode = await GetStringAsync($"{prefix}.routing_mode", "single");
        return (mode ?? "single").ToLowerInvariant() switch
        {
            "single" => RoutingMode.SingleActive,
            "manual" => RoutingMode.ManualFailover,
            "auto" or "automatic" => RoutingMode.AutomaticFailover,
            "user_choice" or "user-choice" => RoutingMode.UserChoice,
            _ => RoutingMode.SingleActive
        };
    }

    /// <summary>
    /// Returns the active provider name for the given prefix.
    /// </summary>
    public async Task<string> GetActiveProviderNameAsync(string prefix, string defaultProvider)
    {
        return await GetStringAsync($"{prefix}.active_provider", defaultProvider) ?? defaultProvider;
    }

    /// <summary>
    /// Invalidates the cache for the next read.
    /// </summary>
    public void InvalidateCache()
    {
        lock (_lock)
        {
            _lastRefresh = DateTime.MinValue;
        }
    }
}

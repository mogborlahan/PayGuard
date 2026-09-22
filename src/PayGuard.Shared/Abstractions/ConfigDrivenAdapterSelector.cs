using Microsoft.Extensions.Logging;

namespace PayGuard.Shared.Abstractions;

/// <summary>
/// Generic, config-driven adapter selector for runtime-switchable multi-provider patterns.
/// Reads provider configuration from <see cref="AdapterConfigurationProvider"/> (backed by SystemConfiguration table)
/// and supports four routing modes: SingleActive, ManualFailover, AutomaticFailover, and UserChoice.
/// 
/// Thread-safe for all routing operations. Configuration changes propagate within cache TTL (30s).
/// Provider health is checked during auto-failover — unhealthy providers are skipped.
/// 
/// Type parameter T should be an adapter interface (e.g., IPaymentProviderAdapter, IIdentityVendorAdapter)
/// that exposes a string ProviderName/VendorName property and optionally a health check method.
/// </summary>
public class ConfigDrivenAdapterSelector<T> : IAdapterSelector<T>
{
    private readonly IReadOnlyList<T> _allAdapters;
    private readonly Func<T, string> _nameSelector;
    private readonly Func<T, Task<bool>>? _healthCheck;
    private readonly AdapterConfigurationProvider _configProvider;
    private readonly ILogger _logger;
    private readonly string _configPrefix;
    private readonly string _defaultProvider;
    private readonly Func<string, string, Task>? _writeConfig;

    // In-memory routing state (refreshed from config on each operation via TTL cache)
    private RoutingMode _routingMode = RoutingMode.SingleActive;
    private string _activeProviderName;
    private readonly Dictionary<string, ProviderState> _providerStates = new();
    private readonly object _lock = new();

    public string ConfigPrefix => _configPrefix;
    public RoutingMode CurrentRoutingMode { get { lock (_lock) { return _routingMode; } } }
    public string ActiveProviderName { get { lock (_lock) { return _activeProviderName; } } }

    public ConfigDrivenAdapterSelector(
        IEnumerable<T> allAdapters,
        Func<T, string> nameSelector,
        Func<T, Task<bool>>? healthCheck,
        AdapterConfigurationProvider configProvider,
        ILogger logger,
        string configPrefix,
        string defaultProvider,
        Func<string, string, Task>? writeConfig = null)
    {
        _allAdapters = (allAdapters ?? throw new ArgumentNullException(nameof(allAdapters))).ToList();
        _nameSelector = nameSelector ?? throw new ArgumentNullException(nameof(nameSelector));
        _healthCheck = healthCheck;
        _configProvider = configProvider;
        _logger = logger;
        _configPrefix = configPrefix;
        _defaultProvider = defaultProvider;
        _writeConfig = writeConfig;
        _activeProviderName = defaultProvider;

        // Initialize provider states from registered adapters
        foreach (var adapter in allAdapters)
        {
            var name = nameSelector(adapter);
            _providerStates[name] = new ProviderState(name, 99, true);
        }
    }

    /// <summary>
    /// Gets the active adapter based on current configuration and routing mode.
    /// Automatically refreshes configuration from the SystemConfiguration table (cached with 30s TTL).
    /// </summary>
    public T GetActiveAdapter(string? userPreference = null)
    {
        // Async refresh in background (fire-and-forget is acceptable here since config is cached)
        RefreshConfigurationAsync().GetAwaiter().GetResult();

        lock (_lock)
        {
            switch (_routingMode)
            {
                case RoutingMode.SingleActive:
                    return GetAdapterByName(_activeProviderName);

                case RoutingMode.ManualFailover:
                    return GetAdapterByName(_activeProviderName);

                case RoutingMode.AutomaticFailover:
                    return GetHealthiestAdapter();

                case RoutingMode.UserChoice:
                    if (!string.IsNullOrEmpty(userPreference))
                    {
                        try { return GetAdapterByName(userPreference); }
                        catch { /* fall through to default */ }
                    }
                    return GetAdapterByName(_activeProviderName);

                default:
                    return GetAdapterByName(_activeProviderName);
            }
        }
    }

    /// <summary>
    /// Returns all registered adapters with their current status.
    /// </summary>
    public IReadOnlyList<AdapterProviderInfo> GetAllAdapterInfos()
    {
        RefreshConfigurationAsync().GetAwaiter().GetResult();

        lock (_lock)
        {
            return _allAdapters.Select(a =>
            {
                var name = _nameSelector(a);
                var state = _providerStates.GetValueOrDefault(name, new ProviderState(name, 99, true));
                var isHealthy = _healthCheck?.Invoke(a).GetAwaiter().GetResult() ?? true;
                return new AdapterProviderInfo(
                    name,
                    state.Enabled,
                    state.Priority,
                    isHealthy,
                    isHealthy ? "Healthy" : "Unhealthy");
            }).ToList();
        }
    }

    /// <summary>
    /// Returns all registered adapter instances.
    /// </summary>
    public IReadOnlyList<T> GetAllAdapters() => _allAdapters.ToList();

    /// <summary>
    /// Refreshes routing configuration from the SystemConfiguration table.
    /// Uses the AdapterConfigurationProvider's built-in TTL cache (30s).
    /// </summary>
    public async Task RefreshConfigurationAsync()
    {
        try
        {
            _routingMode = await _configProvider.GetRoutingModeAsync(_configPrefix);

            // A blank configured name means "unset", not "provider called ''". Without this
            // guard an unset/blank active_provider reaches GetAdapterByName("") and throws
            // InvalidOperationException, which the API surfaces as a 409 CONFLICT — an opaque
            // failure for what is really just a missing config row. An explicit *unknown* name
            // still throws, so a misconfigured provider fails loudly instead of silently
            // routing money to something else.
            var configuredProvider = await _configProvider.GetActiveProviderNameAsync(_configPrefix, _defaultProvider);
            _activeProviderName = string.IsNullOrWhiteSpace(configuredProvider)
                ? _defaultProvider
                : configuredProvider;

            // Refresh per-provider states
            foreach (var adapter in _allAdapters)
            {
                var name = _nameSelector(adapter);
                var enabled = await _configProvider.IsProviderEnabledAsync(_configPrefix, name);
                var priority = await _configProvider.GetProviderPriorityAsync(_configPrefix, name);

                lock (_lock)
                {
                    _providerStates[name] = new ProviderState(name, priority, enabled);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex,
                "Failed to refresh adapter configuration for prefix '{Prefix}'. Using cached/in-memory defaults.",
                _configPrefix);
        }
    }

    /// <summary>
    /// Sets the active provider for SingleActive/ManualFailover modes.
    /// Persists the change to the SystemConfiguration table.
    /// </summary>
    public async Task SetActiveProviderAsync(string providerName, Guid updatedBy)
    {
        // Validate the provider exists
        GetAdapterByName(providerName);

        // Persist to config table
        await SetConfigValueAsync($"{_configPrefix}.active_provider", providerName);

        lock (_lock)
        {
            _activeProviderName = providerName;
        }

        _logger.LogInformation(
            "Active provider for '{Prefix}' set to {Provider} by admin {AdminId}",
            _configPrefix, providerName, updatedBy);
    }

    /// <summary>
    /// Sets the routing mode at runtime. Persists to config table.
    /// </summary>
    public async Task SetRoutingModeAsync(RoutingMode mode, Guid updatedBy)
    {
        var modeStr = mode switch
        {
            RoutingMode.SingleActive => "single",
            RoutingMode.ManualFailover => "manual",
            RoutingMode.AutomaticFailover => "auto",
            RoutingMode.UserChoice => "user_choice",
            _ => "single"
        };

        await SetConfigValueAsync($"{_configPrefix}.routing_mode", modeStr);

        lock (_lock)
        {
            _routingMode = mode;
        }

        _logger.LogInformation(
            "Routing mode for '{Prefix}' set to {Mode} by admin {AdminId}",
            _configPrefix, mode, updatedBy);
    }

    /// <summary>
    /// Enables or disables a specific provider. Persists to config table.
    /// </summary>
    public async Task SetProviderEnabledAsync(string providerName, bool enabled, Guid updatedBy)
    {
        GetAdapterByName(providerName);

        await SetConfigValueAsync($"{_configPrefix}.adapter.{providerName}_enabled",
            enabled ? "true" : "false");

        lock (_lock)
        {
            if (_providerStates.TryGetValue(providerName, out var state))
            {
                _providerStates[providerName] = state with { Enabled = enabled };
            }
        }

        var statusText = enabled ? "enabled" : "disabled";
        _logger.LogInformation(
            "Provider {Provider} for '{Prefix}' {Status} by admin {AdminId}",
            providerName, _configPrefix, statusText, updatedBy);
    }

    /// <summary>
    /// Sets the priority of a provider. Persists to config table.
    /// </summary>
    public async Task SetProviderPriorityAsync(string providerName, int priority, Guid updatedBy)
    {
        GetAdapterByName(providerName);

        await SetConfigValueAsync($"{_configPrefix}.adapter.{providerName}_priority",
            priority.ToString());

        lock (_lock)
        {
            if (_providerStates.TryGetValue(providerName, out var state))
            {
                _providerStates[providerName] = state with { Priority = priority };
            }
        }

        _logger.LogInformation(
            "Priority for provider {Provider} for '{Prefix}' set to {Priority} by admin {AdminId}",
            providerName, _configPrefix, priority, updatedBy);
    }

    /// <summary>
    /// Gets the healthiest available provider for automatic failover.
    /// Checks providers in priority order, skips disabled/unhealthy ones.
    /// Falls back to active provider if all are unhealthy.
    /// </summary>
    private T GetHealthiestAdapter()
    {
        var ordered = _providerStates
            .Where(kv => kv.Value.Enabled)
            .OrderBy(kv => kv.Value.Priority)
            .ToList();

        foreach (var (name, state) in ordered)
        {
            var adapter = GetAdapterByName(name);
            if (_healthCheck != null)
            {
                var healthy = _healthCheck(adapter).GetAwaiter().GetResult();
                if (healthy)
                    return adapter;
            }
            else
            {
                return adapter; // No health check defined — return first enabled
            }
        }

        // Fallback to active provider (degraded is better than down)
        _logger.LogWarning(
            "No healthy provider found for '{Prefix}' in auto-failover. Falling back to {Provider}",
            _configPrefix, _activeProviderName);
        return GetAdapterByName(_activeProviderName);
    }

    private T GetAdapterByName(string name)
    {
        var adapter = _allAdapters.FirstOrDefault(a =>
            _nameSelector(a).Equals(name, StringComparison.OrdinalIgnoreCase));
        if (adapter is null)
            throw new InvalidOperationException(
                $"Provider '{name}' is not registered for prefix '{_configPrefix}'.");
        return adapter;
    }

    /// <summary>
    /// Persists a configuration value to the SystemConfiguration table via the config provider's delegate.
    /// This requires the config provider to have a write delegate wired up at composition root.
    /// </summary>
    private async Task SetConfigValueAsync(string key, string value)
    {
        try
        {
            // The config provider's write delegate is injected via the write function
            // We use the WriteConfigAsync method if available
            await WriteConfigAsync(key, value);
            _configProvider.InvalidateCache();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to persist adapter config {Key}", key);
            throw;
        }
    }

    /// <summary>
    /// Writes a configuration value. This is wired up at DI registration time to
    /// the actual ConfigurationService.SetConfigurationAsync() method.
    /// Default implementation logs a warning — override via constructor or DI.
    /// </summary>
    private async Task WriteConfigAsync(string key, string value)
    {
        if (_writeConfig != null)
        {
            await _writeConfig(key, value);
        }
        else
        {
            _logger.LogWarning(
                "Adapter config write not wired up for {Key}. Configuration change not persisted to database.",
                key);
        }
    }

    /// <summary>
    /// Internal state for a provider (thread-safe via lock).
    /// </summary>
    private record ProviderState(string Name, int Priority, bool Enabled);
}

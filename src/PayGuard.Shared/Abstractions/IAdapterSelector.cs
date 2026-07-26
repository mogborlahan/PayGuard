namespace PayGuard.Shared.Abstractions;

/// <summary>
/// Information about a registered adapter provider for dashboard display and routing decisions.
/// </summary>
public record AdapterProviderInfo(
    string Name,
    bool Enabled,
    int Priority,
    bool IsHealthy,
    string StatusMessage);

/// <summary>
/// Generic interface for runtime-switchable, multi-provider adapter selection (§6.3 of Hexagonal Isolation).
/// Supports four routing modes matching <see cref="RoutingMode"/>:
/// - SingleActive: one provider processes all operations
/// - ManualFailover: admin manually flips the active provider
/// - AutomaticFailover: health checks trigger automatic route-around
/// - UserChoice: user selects a provider at checkout
/// 
/// Config keys follow the pattern: {prefix}.adapter.{provider}_enabled and {prefix}.adapter.{provider}_priority
/// stored in the SystemConfiguration table. Changes take effect dynamically without code changes.
/// </summary>
/// <typeparam name="T">The adapter interface type (e.g., IPaymentProviderAdapter, IIdentityVendorAdapter).</typeparam>
public interface IAdapterSelector<T>
{
    /// <summary>
    /// Gets the active adapter for new operations based on the current routing mode and health status.
    /// </summary>
    T GetActiveAdapter(string? userPreference = null);

    /// <summary>
    /// Returns all registered adapters with their current status (enabled, priority, health).
    /// </summary>
    IReadOnlyList<AdapterProviderInfo> GetAllAdapterInfos();

    /// <summary>
    /// Returns all registered adapter instances.
    /// </summary>
    IReadOnlyList<T> GetAllAdapters();

    /// <summary>
    /// Refreshes adapter configuration from the SystemConfiguration table.
    /// </summary>
    Task RefreshConfigurationAsync();

    /// <summary>
    /// Sets the active provider for SingleActive/ManualFailover modes at runtime.
    /// Persists the change to the SystemConfiguration table.
    /// </summary>
    Task SetActiveProviderAsync(string providerName, Guid updatedBy);

    /// <summary>
    /// Sets the routing mode at runtime. Persists the change.
    /// </summary>
    Task SetRoutingModeAsync(RoutingMode mode, Guid updatedBy);

    /// <summary>
    /// Enables or disables a specific provider. Persists the change.
    /// </summary>
    Task SetProviderEnabledAsync(string providerName, bool enabled, Guid updatedBy);

    /// <summary>
    /// Sets the priority of a provider (lower number = higher priority for auto-failover).
    /// </summary>
    Task SetProviderPriorityAsync(string providerName, int priority, Guid updatedBy);

    /// <summary>
    /// The current routing mode.
    /// </summary>
    RoutingMode CurrentRoutingMode { get; }

    /// <summary>
    /// The name of the currently active provider.
    /// </summary>
    string ActiveProviderName { get; }

    /// <summary>
    /// The config key prefix for this adapter type (e.g., "payment", "identity", "ivr").
    /// </summary>
    string ConfigPrefix { get; }
}

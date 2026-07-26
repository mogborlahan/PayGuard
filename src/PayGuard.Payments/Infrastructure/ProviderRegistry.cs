using Microsoft.Extensions.Logging;
using PayGuard.Shared.Abstractions;

namespace PayGuard.Payments.Infrastructure;

/// <summary>
/// Registry of available payment providers with config-driven routing (§6.3).
/// Now reads routing configuration from the SystemConfiguration table via <see cref="IAdapterSelector{IPaymentProviderAdapter}"/>,
/// making all routing decisions dynamic at runtime without code changes.
/// 
/// Supports four routing modes:
/// - SingleActive: one provider processes all new transactions
/// - ManualFailover: SuperAdmin manually flips the active provider
/// - AutomaticFailover: health checks trigger automatic route-around
/// - UserChoice: buyer selects a provider at checkout
/// 
/// Config keys (set in admin portal → Configurations):
///   payment.adapter.paystack_enabled = true
///   payment.adapter.paystack_priority = 1
///   payment.adapter.flutterwave_enabled = true
///   payment.adapter.flutterwave_priority = 2
///   payment.adapter.mock_enabled = false
///   payment.routing_mode = single    (single|manual|auto|user_choice)
///   payment.active_provider = paystack
/// 
/// A transaction's provider_id is immutable once set — failover affects only new transactions.
/// </summary>
public class ProviderRegistry
{
    private readonly IAdapterSelector<IPaymentProviderAdapter> _selector;
    private readonly ILogger<ProviderRegistry> _logger;

    public ProviderRegistry(
        IAdapterSelector<IPaymentProviderAdapter> selector,
        ILogger<ProviderRegistry> logger)
    {
        _selector = selector;
        _logger = logger;
    }

    /// <summary>
    /// Gets the active provider for new payment operations based on current config and routing mode.
    /// </summary>
    public IPaymentProviderAdapter GetActiveProvider(string? userPreference = null)
    {
        var provider = _selector.GetActiveAdapter(userPreference);
        _logger.LogDebug("Active payment provider: {Provider} (mode: {Mode})",
            provider.ProviderName, _selector.CurrentRoutingMode);
        return provider;
    }

    /// <summary>
    /// Sets the routing mode. Persisted to SystemConfiguration table.
    /// </summary>
    public async Task SetRoutingModeAsync(RoutingMode mode, Guid updatedBy)
    {
        await _selector.SetRoutingModeAsync(mode, updatedBy);
    }

    /// <summary>
    /// Sets the active provider for SingleActive/ManualFailover modes. Persisted to config.
    /// </summary>
    public async Task SetActiveProviderAsync(string providerName, Guid updatedBy)
    {
        await _selector.SetActiveProviderAsync(providerName, updatedBy);
    }

    /// <summary>
    /// Enables or disables a provider. Persisted to config.
    /// </summary>
    public async Task SetProviderEnabledAsync(string providerName, bool enabled, Guid updatedBy)
    {
        await _selector.SetProviderEnabledAsync(providerName, enabled, updatedBy);
    }

    /// <summary>
    /// Sets provider priority. Persisted to config.
    /// </summary>
    public async Task SetProviderPriorityAsync(string providerName, int priority, Guid updatedBy)
    {
        await _selector.SetProviderPriorityAsync(providerName, priority, updatedBy);
    }

    /// <summary>
    /// Returns all registered providers with their current status.
    /// </summary>
    public IReadOnlyList<AdapterProviderInfo> GetAllProviders() =>
        _selector.GetAllAdapterInfos();

    /// <summary>
    /// Returns all registered provider adapter instances.
    /// </summary>
    public IReadOnlyList<IPaymentProviderAdapter> GetAllProviderInstances() =>
        _selector.GetAllAdapters();

    /// <summary>
    /// Refreshes provider configuration from the SystemConfiguration table.
    /// </summary>
    public async Task RefreshConfigurationAsync()
    {
        await _selector.RefreshConfigurationAsync();
    }

    /// <summary>
    /// Refreshes configuration and returns current routing info.
    /// </summary>
    public (RoutingMode Mode, string ActiveProvider) GetRoutingInfo() =>
        (_selector.CurrentRoutingMode, _selector.ActiveProviderName);
}

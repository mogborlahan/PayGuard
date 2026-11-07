using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PayGuard.Admin.Application;
using PayGuard.Admin.Infrastructure;
using PayGuard.AdminApi.Authorization;
using PayGuard.AdminApi.Infrastructure;
using PayGuard.Payments.Infrastructure;
using PayGuard.KYC.Infrastructure;
using PayGuard.Escrow.Services;
using PayGuard.Shared.Abstractions;
using PayGuard.Shared.DTOs;

namespace PayGuard.AdminApi.Controllers;

/// <summary>
/// Adapter provider management — runtime-switchable external service providers.
/// Allows admins to toggle providers on/off, set routing modes, and view provider health
/// without any code changes. Configuration is persisted to the SystemConfiguration table.
/// 
/// Supported adapter types: payment, identity (KYC), ivr, sms, email, voiceotp, storage
/// </summary>
[ApiController]
[Route("api/[controller]")]
[Authorize(Policy = "AdminOnly")]
[EnableRateLimiting("Global")]
public class AdapterController : AdminBaseController
{
    private static readonly Dictionary<string, Type> IvrProviderTypeMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["africastalking"] = typeof(AfricaTalkingVoiceGateway),
        ["twilio"] = typeof(TwilioVoiceGateway),
        ["mock"] = typeof(MockIvrGateway)
    };

    private readonly ProviderRegistry _providerRegistry;
    private readonly IAdapterSelector<IIdentityVendorAdapter>? _identitySelector;
    private readonly IAdapterSelector<IIvrGateway>? _ivrSelector;
    private readonly IAdapterSelector<IEmailService>? _emailSelector;
    private readonly IEnumerable<IIvrGateway> _allIvrGateways;
    private readonly ConfigurationService _configService;
    private readonly ILogger<AdapterController> _logger;

    public AdapterController(
        ProviderRegistry providerRegistry,
        IAdapterSelector<IIdentityVendorAdapter>? identitySelector,
        IAdapterSelector<IIvrGateway>? ivrSelector,
        IAdapterSelector<IEmailService>? emailSelector,
        IEnumerable<IIvrGateway> allIvrGateways,
        ConfigurationService configService,
        ILogger<AdapterController> logger)
    {
        _providerRegistry = providerRegistry;
        _identitySelector = identitySelector;
        _ivrSelector = ivrSelector;
        _emailSelector = emailSelector;
        _allIvrGateways = allIvrGateways;
        _configService = configService;
        _logger = logger;
    }

    /// <summary>
    /// Returns status of all registered adapter providers grouped by type.
    /// </summary>
    [HttpGet("status")]
    [Authorize(Policy = Permissions.DashboardView)]
    [ProducesResponseType(200)]
    public IActionResult GetAdapterStatus()
    {
        var paymentProviders = _providerRegistry.GetAllProviders();
        var identityProviders = _identitySelector?.GetAllAdapterInfos() ?? [];
        var ivrProviders = _ivrSelector?.GetAllAdapterInfos() ?? [];
        var emailProviders = _emailSelector?.GetAllAdapterInfos() ?? [];

        return Ok(new
        {
            payment = new
            {
                providers = paymentProviders.Select(p => new
                {
                    name = p.Name,
                    enabled = p.Enabled,
                    priority = p.Priority,
                    healthy = p.IsHealthy,
                    status = p.StatusMessage
                }),
                routingMode = _providerRegistry.GetRoutingInfo().Mode.ToString(),
                activeProvider = _providerRegistry.GetRoutingInfo().ActiveProvider
            },
            identity = new
            {
                providers = identityProviders.Select(p => new
                {
                    name = p.Name,
                    enabled = p.Enabled,
                    priority = p.Priority,
                    healthy = p.IsHealthy,
                    status = p.StatusMessage
                }),
                routingMode = _identitySelector?.CurrentRoutingMode.ToString() ?? "SingleActive",
                activeProvider = _identitySelector?.ActiveProviderName ?? "Prembly"
            },
            ivr = new
            {
                providers = ivrProviders.Select(p => new
                {
                    name = p.Name,
                    enabled = p.Enabled,
                    priority = p.Priority,
                    healthy = p.IsHealthy,
                    status = p.StatusMessage
                }),
                routingMode = _ivrSelector?.CurrentRoutingMode.ToString() ?? "SingleActive",
                activeProvider = _ivrSelector?.ActiveProviderName ?? "africastalking"
            },
            email = new
            {
                providers = emailProviders.Select(p => new
                {
                    name = p.Name,
                    enabled = p.Enabled,
                    priority = p.Priority,
                    healthy = p.IsHealthy,
                    status = p.StatusMessage
                }),
                routingMode = _emailSelector?.CurrentRoutingMode.ToString() ?? "SingleActive",
                activeProvider = _emailSelector?.ActiveProviderName ?? "mailgun"
            }
        });
    }

    /// <summary>
    /// Toggles a specific payment provider on/off.
    /// </summary>
    [HttpPut("payment/{providerName}/toggle")]
    [Authorize(Policy = Permissions.ConfigEdit)]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> TogglePaymentProvider(string providerName, [FromBody] ToggleAdapterRequest request)
    {
        try
        {
            await _providerRegistry.SetProviderEnabledAsync(providerName, request.Enabled, GetUserId());
            await LogAdapterActionAsync("TogglePaymentProvider", providerName,
                $"{(request.Enabled ? "Enabled" : "Disabled")} payment provider");
            return Ok(new { message = $"Payment provider '{providerName}' {(request.Enabled ? "enabled" : "disabled")}" });
        }
        catch (Exception ex)
        {
            return BadRequest(new ErrorResponse(
    "What happened: Payment provider operation failed\nWhy it happened: Could not complete the payment provider operation\nAction: Check the provider status and try again",
    400
));
        }
    }

    /// <summary>
    /// Sets the active payment provider for SingleActive/ManualFailover modes.
    /// </summary>
    [HttpPut("payment/active-provider")]
    [Authorize(Policy = Permissions.ConfigEdit)]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> SetActivePaymentProvider([FromBody] SetActiveProviderRequest request)
    {
        try
        {
            await _providerRegistry.SetActiveProviderAsync(request.ProviderName, GetUserId());
            await LogAdapterActionAsync("SetActivePaymentProvider", request.ProviderName,
                $"Set active payment provider to {request.ProviderName}");
            return Ok(new { message = $"Active payment provider set to '{request.ProviderName}'" });
        }
        catch (Exception ex)
        {
            return BadRequest(new ErrorResponse(
    "What happened: Payment provider operation failed\nWhy it happened: Could not complete the payment provider operation\nAction: Check the provider status and try again",
    400
));
        }
    }

    /// <summary>
    /// Sets the payment provider routing mode.
    /// </summary>
    [HttpPut("payment/routing-mode")]
    [Authorize(Policy = Permissions.ConfigEdit)]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> SetPaymentRoutingMode([FromBody] SetRoutingModeRequest request)
    {
        if (!Enum.TryParse<RoutingMode>(request.Mode, true, out var mode))
            return BadRequest(new ErrorResponse($"Invalid routing mode: {request.Mode}. Valid values: SingleActive, ManualFailover, AutomaticFailover, UserChoice", 400));

        try
        {
            await _providerRegistry.SetRoutingModeAsync(mode, GetUserId());
            await LogAdapterActionAsync("SetPaymentRoutingMode", mode.ToString(),
                $"Set payment routing mode to {mode}");
            return Ok(new { message = $"Payment routing mode set to '{mode}'" });
        }
        catch (Exception ex)
        {
            return BadRequest(new ErrorResponse(
    "What happened: Payment provider operation failed\nWhy it happened: Could not complete the payment provider operation\nAction: Check the provider status and try again",
    400
));
        }
    }

    /// <summary>
    /// Sets the priority of a payment provider (lower number = higher priority for auto-failover).
    /// </summary>
    [HttpPut("payment/{providerName}/priority")]
    [Authorize(Policy = Permissions.ConfigEdit)]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> SetPaymentProviderPriority(string providerName, [FromBody] SetPriorityRequest request)
    {
        try
        {
            await _providerRegistry.SetProviderPriorityAsync(providerName, request.Priority, GetUserId());
            await LogAdapterActionAsync("SetPaymentProviderPriority", providerName,
                $"Set priority to {request.Priority}");
            return Ok(new { message = $"Provider '{providerName}' priority set to {request.Priority}" });
        }
        catch (Exception ex)
        {
            return BadRequest(new ErrorResponse(
    "What happened: Payment provider operation failed\nWhy it happened: Could not complete the payment provider operation\nAction: Check the provider status and try again",
    400
));
        }
    }

    /// <summary>
    /// Toggles a specific identity provider (KYC vendor) on/off.
    /// </summary>
    [HttpPut("identity/{providerName}/toggle")]
    [Authorize(Policy = Permissions.ConfigEdit)]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> ToggleIdentityProvider(string providerName, [FromBody] ToggleAdapterRequest request)
    {
        if (_identitySelector is null)
            return BadRequest(new ErrorResponse("Identity adapter selector not available", 400));

        try
        {
            await _identitySelector.SetProviderEnabledAsync(providerName, request.Enabled, GetUserId());
            await LogAdapterActionAsync("ToggleIdentityProvider", providerName,
                $"{(request.Enabled ? "Enabled" : "Disabled")} identity provider");
            return Ok(new { message = $"Identity provider '{providerName}' {(request.Enabled ? "enabled" : "disabled")}" });
        }
        catch (Exception ex)
        {
            return BadRequest(new ErrorResponse(
    "What happened: Payment provider operation failed\nWhy it happened: Could not complete the payment provider operation\nAction: Check the provider status and try again",
    400
));
        }
    }

    /// <summary>
    /// Sets the active identity provider.
    /// </summary>
    [HttpPut("identity/active-provider")]
    [Authorize(Policy = Permissions.ConfigEdit)]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> SetActiveIdentityProvider([FromBody] SetActiveProviderRequest request)
    {
        if (_identitySelector is null)
            return BadRequest(new ErrorResponse("Identity adapter selector not available", 400));

        try
        {
            await _identitySelector.SetActiveProviderAsync(request.ProviderName, GetUserId());
            await LogAdapterActionAsync("SetActiveIdentityProvider", request.ProviderName,
                $"Set active identity provider to {request.ProviderName}");
            return Ok(new { message = $"Active identity provider set to '{request.ProviderName}'" });
        }
        catch (Exception ex)
        {
            return BadRequest(new ErrorResponse(
    "What happened: Payment provider operation failed\nWhy it happened: Could not complete the payment provider operation\nAction: Check the provider status and try again",
    400
));
        }
    }

    /// <summary>
    /// Sets the identity provider routing mode.
    /// </summary>
    [HttpPut("identity/routing-mode")]
    [Authorize(Policy = Permissions.ConfigEdit)]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> SetIdentityRoutingMode([FromBody] SetRoutingModeRequest request)
    {
        if (_identitySelector is null)
            return BadRequest(new ErrorResponse("Identity adapter selector not available", 400));

        if (!Enum.TryParse<RoutingMode>(request.Mode, true, out var mode))
            return BadRequest(new ErrorResponse($"Invalid routing mode: {request.Mode}. Valid values: SingleActive, ManualFailover, AutomaticFailover, UserChoice", 400));

        try
        {
            await _identitySelector.SetRoutingModeAsync(mode, GetUserId());
            await LogAdapterActionAsync("SetIdentityRoutingMode", mode.ToString(),
                $"Set identity routing mode to {mode}");
            return Ok(new { message = $"Identity routing mode set to '{mode}'" });
        }
        catch (Exception ex)
        {
            return BadRequest(new ErrorResponse(
    "What happened: Payment provider operation failed\nWhy it happened: Could not complete the payment provider operation\nAction: Check the provider status and try again",
    400
));
        }
    }

    /// <summary>
    /// Sets the priority of an identity provider.
    /// </summary>
    [HttpPut("identity/{providerName}/priority")]
    [Authorize(Policy = Permissions.ConfigEdit)]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> SetIdentityProviderPriority(string providerName, [FromBody] SetPriorityRequest request)
    {
        if (_identitySelector is null)
            return BadRequest(new ErrorResponse("Identity adapter selector not available", 400));

        try
        {
            await _identitySelector.SetProviderPriorityAsync(providerName, request.Priority, GetUserId());
            await LogAdapterActionAsync("SetIdentityProviderPriority", providerName,
                $"Set priority to {request.Priority}");
            return Ok(new { message = $"Identity provider '{providerName}' priority set to {request.Priority}" });
        }
        catch (Exception ex)
        {
            return BadRequest(new ErrorResponse(
    "What happened: Payment provider operation failed\nWhy it happened: Could not complete the payment provider operation\nAction: Check the provider status and try again",
    400
));
        }
    }

    // ── IVR (Telephony) Adapter Endpoints ──────────────────────────────

    /// <summary>
    /// Toggles a specific IVR provider on/off.
    /// </summary>
    [HttpPut("ivr/{providerName}/toggle")]
    [Authorize(Policy = Permissions.ConfigEdit)]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> ToggleIvrProvider(string providerName, [FromBody] ToggleAdapterRequest request)
    {
        if (_ivrSelector is null)
            return BadRequest(new ErrorResponse("IVR adapter selector not available", 400));

        try
        {
            await _ivrSelector.SetProviderEnabledAsync(providerName, request.Enabled, GetUserId());
            await LogAdapterActionAsync("ToggleIvrProvider", providerName,
                $"{(request.Enabled ? "Enabled" : "Disabled")} IVR provider");
            return Ok(new { message = $"IVR provider '{providerName}' {(request.Enabled ? "enabled" : "disabled")}" });
        }
        catch (Exception ex)
        {
            return BadRequest(new ErrorResponse(
    "What happened: Payment provider operation failed\nWhy it happened: Could not complete the payment provider operation\nAction: Check the provider status and try again",
    400
));
        }
    }

    /// <summary>
    /// Sets the active IVR provider.
    /// </summary>
    [HttpPut("ivr/active-provider")]
    [Authorize(Policy = Permissions.ConfigEdit)]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> SetActiveIvrProvider([FromBody] SetActiveProviderRequest request)
    {
        if (_ivrSelector is null)
            return BadRequest(new ErrorResponse("IVR adapter selector not available", 400));

        try
        {
            await _ivrSelector.SetActiveProviderAsync(request.ProviderName, GetUserId());
            await LogAdapterActionAsync("SetActiveIvrProvider", request.ProviderName,
                $"Set active IVR provider to {request.ProviderName}");
            return Ok(new { message = $"Active IVR provider set to '{request.ProviderName}'" });
        }
        catch (Exception ex)
        {
            return BadRequest(new ErrorResponse(
    "What happened: Payment provider operation failed\nWhy it happened: Could not complete the payment provider operation\nAction: Check the provider status and try again",
    400
));
        }
    }

    /// <summary>
    /// Sets the IVR provider routing mode.
    /// </summary>
    [HttpPut("ivr/routing-mode")]
    [Authorize(Policy = Permissions.ConfigEdit)]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> SetIvrRoutingMode([FromBody] SetRoutingModeRequest request)
    {
        if (_ivrSelector is null)
            return BadRequest(new ErrorResponse("IVR adapter selector not available", 400));

        if (!Enum.TryParse<RoutingMode>(request.Mode, true, out var mode))
            return BadRequest(new ErrorResponse($"Invalid routing mode: {request.Mode}. Valid values: SingleActive, ManualFailover, AutomaticFailover, UserChoice", 400));

        try
        {
            await _ivrSelector.SetRoutingModeAsync(mode, GetUserId());
            await LogAdapterActionAsync("SetIvrRoutingMode", mode.ToString(),
                $"Set IVR routing mode to {mode}");
            return Ok(new { message = $"IVR routing mode set to '{mode}'" });
        }
        catch (Exception ex)
        {
            return BadRequest(new ErrorResponse(
    "What happened: Payment provider operation failed\nWhy it happened: Could not complete the payment provider operation\nAction: Check the provider status and try again",
    400
));
        }
    }

    /// <summary>
    /// Sets the priority of an IVR provider.
    /// </summary>
    [HttpPut("ivr/{providerName}/priority")]
    [Authorize(Policy = Permissions.ConfigEdit)]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> SetIvrProviderPriority(string providerName, [FromBody] SetPriorityRequest request)
    {
        if (_ivrSelector is null)
            return BadRequest(new ErrorResponse("IVR adapter selector not available", 400));

        try
        {
            await _ivrSelector.SetProviderPriorityAsync(providerName, request.Priority, GetUserId());
            await LogAdapterActionAsync("SetIvrProviderPriority", providerName,
                $"Set priority to {request.Priority}");
            return Ok(new { message = $"IVR provider '{providerName}' priority set to {request.Priority}" });
        }
        catch (Exception ex)
        {
            return BadRequest(new ErrorResponse(
    "What happened: Payment provider operation failed\nWhy it happened: Could not complete the payment provider operation\nAction: Check the provider status and try again",
    400
));
        }
    }

    /// <summary>
    /// Tests an IVR provider by placing a brief test call to verify credentials and connectivity.
    /// Useful for admins to validate adapter configuration without initiating an actual delivery flow.
    /// </summary>
    [HttpPost("ivr/{providerName}/test")]
    [Authorize(Policy = Permissions.ConfigEdit)]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> TestIvrProvider(string providerName)
    {
        if (_ivrSelector is null)
            return BadRequest(new ErrorResponse("IVR adapter selector not available", 400));

        try
        {
            // Resolve the provider by matching provider name to registered type via static map
            var adapter = _allIvrGateways.FirstOrDefault(g =>
                IvrProviderTypeMap.TryGetValue(providerName, out var t) && t.IsInstanceOfType(g));

            if (adapter is null)
                return BadRequest(new ErrorResponse($"IVR provider '{providerName}' not found or not registered", 400));

            var adapterInfo = _ivrSelector.GetAllAdapterInfos()
                .FirstOrDefault(a =>
                    string.Equals(a.Name, providerName, StringComparison.OrdinalIgnoreCase));

            var isMock = adapterInfo?.Name?.Contains("Mock", StringComparison.OrdinalIgnoreCase) ?? false;
            if (isMock)
                return Ok(new { success = true, provider = providerName, mode = "mock", 
                    message = "Mock provider — no credentials needed, always operational." });

            // Try placing a brief test call to validate credentials
            // Use a known sandbox/test number that won't actually ring
            var testResult = await adapter.PlaceOutboundCallAsync(
                "+2348000000000",      // Reserved test-only number
                "PayGuard",             // Display name
                5,                       // 5-second timeout for test
                "https://payguard.local/ivr-test-callback");

            if (testResult.CallAccepted)
            {
                await LogAdapterActionAsync("TestIvrProvider", providerName,
                    $"IVR provider '{providerName}' health-check passed (CallSid: {testResult.CallSid})");
                return Ok(new { success = true, provider = providerName, mode = "live",
                    callSid = testResult.CallSid,
                    message = $"Provider '{providerName}' responded successfully." });
            }

            return Ok(new { success = false, provider = providerName, mode = "live",
                error = testResult.FailureReason,
                message = $"Provider '{providerName}' test call failed: {testResult.FailureReason}" });
        }
        catch (Exception ex)
        {
            return BadRequest(new ErrorResponse($"IVR provider '{providerName}' test failed: {ex.Message}", 400));
        }
    }

    private async Task LogAdapterActionAsync(string action, string entityId, string details)
    {
        await _configService.SetConfigurationAsync(new SetConfigurationCommand(
            $"adapter.audit.{action.ToLowerInvariant()}", details, $"Adapter audit: {details}", GetUserId()));
    }
}

// ── Request DTOs ──────────────────────────────────────────────────

public record ToggleAdapterRequest(bool Enabled);
public record SetActiveProviderRequest(string ProviderName);
public record SetRoutingModeRequest(string Mode);
public record SetPriorityRequest(int Priority);

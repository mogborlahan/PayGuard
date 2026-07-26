using Microsoft.Extensions.Logging;
using PayGuard.Admin.Application;
using PayGuard.Admin.Domain;
using PayGuard.Shared.Extensions;

namespace PayGuard.Admin.Infrastructure;

/// <summary>
/// Tier-aware configuration management service (§13.2).
/// - Tier 1 (Standard): applies immediately, single SuperAdmin
/// - Tier 2 (Sensitive): requires maker-checker approval (second distinct SuperAdmin)
/// - Tier 3 (Critical): requires maker-checker approval + WORM audit log
/// All changes are versioned and recorded in the append-only history table.
/// Secrets are masked on read endpoints — never round-tripped in plaintext.
/// </summary>
public class ConfigurationService
{
    private readonly AdminRepository _repository;
    private readonly ConfigValidationService _validator;
    private readonly ApprovalService _approvalService;
    private readonly ILogger<ConfigurationService> _logger;

    public ConfigurationService(
        AdminRepository repository,
        ConfigValidationService validator,
        ApprovalService approvalService,
        ILogger<ConfigurationService> logger)
    {
        _repository = repository;
        _validator = validator;
        _approvalService = approvalService;
        _logger = logger;
    }

    /// <summary>
    /// Lists all configurations, optionally filtered by tier. Secrets are masked.
    /// </summary>
    public async Task<Result<IReadOnlyList<ConfigurationDetailResult>>> GetAllConfigurationsAsync(
        ConfigTier? tierFilter = null)
    {
        var configs = await _repository.GetConfigurationsByTierAsync(tierFilter);
        return Result.Success<IReadOnlyList<ConfigurationDetailResult>>(
            configs.Select(MapDetail).ToList());
    }

    /// <summary>
    /// Returns configurations whose key starts with the specified prefix.
    /// </summary>
    public async Task<Result<IReadOnlyList<ConfigurationDetailResult>>> GetConfigurationsByPrefixAsync(string prefix)
    {
        var configs = await _repository.GetConfigurationsByPrefixAsync(prefix);
        return Result.Success<IReadOnlyList<ConfigurationDetailResult>>(
            configs.Select(MapDetail).ToList());
    }

    /// <summary>
    /// Gets a single configuration by key. Secret values are masked.
    /// </summary>
    public async Task<Result<ConfigurationDetailResult>> GetConfigurationAsync(string key)
    {
        var config = await _repository.GetConfigurationByKeyAsync(key);
        if (config is null)
            return Result.Failure<ConfigurationDetailResult>($"Configuration '{key}' not found.");

        return Result.Success(MapDetail(config));
    }

    /// <summary>
    /// Gets the version history for a configuration key.
    /// </summary>
    public async Task<Result<IReadOnlyList<ConfigHistoryResult>>> GetConfigurationHistoryAsync(
        string key, int page = 1, int pageSize = 50)
    {
        var config = await _repository.GetConfigurationByKeyAsync(key);
        if (config is null)
            return Result.Failure<IReadOnlyList<ConfigHistoryResult>>($"Configuration '{key}' not found.");

        var skip = (Math.Max(page, 1) - 1) * Math.Clamp(pageSize, 1, 200);
        var history = await _repository.GetConfigurationHistoryAsync(key, skip, Math.Clamp(pageSize, 1, 200));

        return Result.Success<IReadOnlyList<ConfigHistoryResult>>(
            history.Select(h => new ConfigHistoryResult(
                h.Id, h.Key, h.OldValueMasked, h.NewValueMasked,
                h.ChangedBy, h.ChangedAt, h.Reason, h.Action,
                h.ApprovalStatus.ToString(), h.ApprovedBy, h.ApprovedAt, h.NewVersion)).ToList());
    }

    /// <summary>
    /// Validates and applies a configuration change, respecting tier governance.
    /// Tier 1: validates + applies immediately.
    /// Tier 2/3: validates + creates maker-checker approval request (change pending).
    /// Returns the change result, which may indicate pending approval.
    /// </summary>
    public async Task<Result<ConfigurationChangeResult>> SetConfigurationAsync(
        SetConfigurationCommand command)
    {
        // 1. Validate the input
        var configResult = await ValidateChangeAsync(command.Key, command.Value, command.Tier, command.IsSecret);
        if (configResult.IsFailure)
            return Result.Failure<ConfigurationChangeResult>(configResult.Error!);

        var config = configResult.Value!;

        // 2. Validate the value against the key's declared type/range
        var validationResult = await _validator.ValidateAsync(command.Key, command.Value, config.ValueType, config.Tier);
        if (validationResult.IsFailure)
            return Result.Failure<ConfigurationChangeResult>(validationResult.Error!);

        // 3. Apply based on tier
        switch (config.Tier)
        {
            case ConfigTier.Standard:
                return await ApplyImmediatelyAsync(config, command);

            case ConfigTier.Sensitive:
            case ConfigTier.Critical:
                return await CreateApprovalAsync(config, command);

            default:
                return Result.Failure<ConfigurationChangeResult>($"Unknown config tier: {config.Tier}");
        }
    }

    /// <summary>
    /// Applies a Tier 1 change immediately, after the maker-checker gate passes (or is not needed).
    /// </summary>
    public async Task<Result<ConfigurationChangeResult>> ApplyImmediatelyAsync(
        SystemConfiguration config, SetConfigurationCommand command)
    {
        var oldValueMasked = config.GetMaskedValue();

        var updateResult = config.Update(command.Value, command.UpdatedBy, command.ExpectedVersion, command.Reason);
        if (updateResult.IsFailure)
            return Result.Failure<ConfigurationChangeResult>(updateResult.Error!);

        await _repository.UpdateConfigurationAsync(config);

        // Record in append-only history
        var history = new SystemConfigurationHistory(
            config.Key, oldValueMasked, config.GetMaskedValue(),
            command.UpdatedBy, command.Reason ?? "Updated", "updated",
            config.Version, ConfigChangeApprovalStatus.NotRequired);
        await _repository.AddConfigurationHistoryAsync(history);

        _logger.LogInformation(
            "Tier 1 config {Key} updated to version {Version} by {AdminId}",
            config.Key, config.Version, command.UpdatedBy);

        return Result.Success(new ConfigurationChangeResult(
            config.Key, config.GetMaskedValue(), config.Tier, config.Version,
            "applied", null, null, config.GetMaskedValue()));
    }

    /// <summary>
    /// Creates a maker-checker approval request for Tier 2/3 changes.
    /// The change is NOT applied until a second distinct SuperAdmin approves.
    /// </summary>
    private async Task<Result<ConfigurationChangeResult>> CreateApprovalAsync(
        SystemConfiguration config, SetConfigurationCommand command)
    {
        var requestType = config.Tier switch
        {
            ConfigTier.Sensitive => ApprovalRequestType.ConfigChangeTier2,
            ConfigTier.Critical => ApprovalRequestType.ConfigChangeTier3,
            _ => throw new InvalidOperationException($"Unexpected tier: {config.Tier}")
        };

        // Check if there's already a pending change for this key
        var existingApproval = await _repository.GetPendingConfigChangeApprovalAsync(config.Key);
        if (existingApproval is not null)
        {
            return Result.Success(new ConfigurationChangeResult(
                config.Key, config.GetMaskedValue(), config.Tier, config.Version,
                "pending_approval", existingApproval.Id, $"A change for '{config.Key}' is already pending approval (created by admin {existingApproval.RequestedBy}).",
                config.GetMaskedValue()));
        }

        // Create an approval request using the existing ApprovalService infrastructure
        // We reuse ApprovalRequest by using TransactionId as a config-key surrogate,
        // Amount as version placeholder, and reason to store the proposed new value.
        var approvalResult = await _approvalService.CheckRequiresConfigChangeApprovalAsync(
            config.Key, command.Value, requestType, command.UpdatedBy, command.Reason ?? "No reason provided");

        if (approvalResult.IsFailure)
            return Result.Failure<ConfigurationChangeResult>(approvalResult.Error!);

        var check = approvalResult.Value!;

        // Record as pending in history
        var history = new SystemConfigurationHistory(
            config.Key, config.GetMaskedValue(), "**pending**",
            command.UpdatedBy, command.Reason ?? "Pending change",
            "update_pending", config.Version, ConfigChangeApprovalStatus.Pending);
        await _repository.AddConfigurationHistoryAsync(history);

        _logger.LogInformation(
            "Tier {Tier} config change for {Key} pending approval (request {ApprovalId})",
            config.Tier, config.Key, check.ApprovalRequest?.Id);

        return Result.Success(new ConfigurationChangeResult(
            config.Key, config.GetMaskedValue(), config.Tier, config.Version,
            "pending_approval", check.ApprovalRequest?.Id,
            check.Message, config.GetMaskedValue()));
    }

    /// <summary>
    /// Validates the proposed change against existing configuration metadata.
    /// For new keys, creates a default entry. For existing keys, validates tier/type compatibility.
    /// </summary>
    private async Task<Result<SystemConfiguration>> ValidateChangeAsync(
        string key, string value, int? tierInput, bool? isSecretInput)
    {
        var existing = await _repository.GetConfigurationByKeyAsync(key);

        if (existing is not null)
            return Result.Success(existing);

        // New key: create with sensible defaults based on key name
        var tier = tierInput.HasValue ? (ConfigTier)tierInput.Value : ConfigTier.Standard;
        var isSecret = isSecretInput ?? false;
        var category = InferCategoryFromKey(key);
        var valueType = InferValueTypeFromKey(key, value);

        var newConfig = new SystemConfiguration(
            key, value, null, tier, valueType, isSecret, category);

        await _repository.AddConfigurationAsync(newConfig);

        // Record creation in history
        var history = new SystemConfigurationHistory(
            key, null, newConfig.GetMaskedValue(),
            Guid.Empty, "Initial creation", "created", 1);
        await _repository.AddConfigurationHistoryAsync(history);

        return Result.Success(newConfig);
    }

    /// <summary>
    /// Rolls back a configuration to a prior version.
    /// The rollback itself is subject to the same tier approval flow.
    /// </summary>
    public async Task<Result<ConfigurationChangeResult>> RollbackAsync(
        string key, int targetVersion, Guid adminId, string reason)
    {
        var config = await _repository.GetConfigurationByKeyAsync(key);
        if (config is null)
            return Result.Failure<ConfigurationChangeResult>($"Configuration '{key}' not found.");

        if (targetVersion <= 0 || targetVersion >= config.Version)
            return Result.Failure<ConfigurationChangeResult>(
                $"Target version {targetVersion} must be between 1 and {config.Version - 1}.");

        // Find the history entry that corresponds to the target version
        var historyEntries = await _repository.GetConfigurationHistoryAsync(key, 0, 1000);
        var targetEntry = historyEntries.FirstOrDefault(h => h.NewVersion == targetVersion && h.Action != "rollback");
        if (targetEntry is null)
            return Result.Failure<ConfigurationChangeResult>(
                $"Could not find a snapshot for version {targetVersion} of '{key}'.");

        // Delegate to the standard set flow (which handles tier-based gating)
        var command = new SetConfigurationCommand(
            key,
            targetEntry.NewValueMasked ?? string.Empty,
            reason,
            adminId)
        {
            ExpectedVersion = config.Version,
            Tier = (int)config.Tier,
            IsSecret = config.IsSecret
        };

        return await SetConfigurationAsync(command);
    }

    private static ConfigCategory InferCategoryFromKey(string key)
    {
        return key.ToUpperInvariant() switch
        {
            var k when k.Contains("FEE") || k.Contains("AMOUNT") || k.Contains("KOBO") => ConfigCategory.Money,
            var k when k.Contains("WINDOW") || k.Contains("DAYS") || k.Contains("HOURS") || k.Contains("MINUTES") => ConfigCategory.Timing,
            var k when k.Contains("PROVIDER") || k.Contains("BAAS") || k.Contains("PAYSTACK") || k.Contains("FLUTTERWAVE") => ConfigCategory.BaaS,
            var k when k.Contains("NIN") || k.Contains("BVN") || k.Contains("KYC") || k.Contains("IDENTITY") || k.Contains("FACE") || k.Contains("PREM") => ConfigCategory.Identity,
            var k when k.Contains("FRAUD") || k.Contains("TRUST") || k.Contains("SCORE") || k.Contains("VPN") => ConfigCategory.Fraud,
            var k when k.Contains("JWT") || k.Contains("TOKEN") || k.Contains("LOCKOUT") || k.Contains("PASSWORD") || k.Contains("RATE") || k.Contains("CIDR") => ConfigCategory.Security,
            var k when k.Contains("NOTIFICATION") || k.Contains("DIGEST") || k.Contains("SMS") || k.Contains("EMAIL") || k.Contains("PUSH") => ConfigCategory.Notifications,
            var k when k.Contains("KILL") || k.Contains("MAINTENANCE") || k.Contains("HALT") || k.Contains("DISABLE") => ConfigCategory.FeatureFlags,
            _ => ConfigCategory.Money
        };
    }

    private static ConfigValueType InferValueTypeFromKey(string key, string value)
    {
        return key.ToUpperInvariant() switch
        {
            var k when k.Contains("FEATURE") || k.Contains("ENABLED") || k.Contains("MAINTENANCE") => ConfigValueType.Bool,
            var k when k.Contains("BPS") || k.Contains("KOBO") || k.Contains("DAYS") || k.Contains("HOURS") || k.Contains("MINUTES") => ConfigValueType.Int,
            var k when k.Contains("CONFIDENCE") || k.Contains("THRESHOLD") || k.Contains("SIMILARITY") => ConfigValueType.Decimal,
            var k when k.Contains("MATRIX") || k.Contains("POLICY") || k.Contains("BY_CATEGORY") || k.Contains("RULES") => ConfigValueType.Json,
            _ => ConfigValueType.String
        };
    }

    private static ConfigurationDetailResult MapDetail(SystemConfiguration c) => new(
        c.Id, c.Key, c.IsSecret ? c.GetMaskedValue() : c.Value,
        c.Description, c.Tier, c.ValueType.ToString(), c.IsSecret,
        c.Version, c.Category.ToString(), c.UpdatedAt, c.UpdatedBy);
}

/// <summary>
/// Extended configuration detail result with governance metadata.
/// </summary>
public record ConfigurationDetailResult(
    Guid Id,
    string Key,
    string Value,
    string? Description,
    ConfigTier Tier,
    string ValueType,
    bool IsSecret,
    int Version,
    string Category,
    DateTime UpdatedAt,
    Guid? UpdatedBy);

/// <summary>
/// Result of a configuration change operation.
/// </summary>
public record ConfigurationChangeResult(
    string Key,
    string CurrentValue,
    ConfigTier Tier,
    int Version,
    string Status, // "applied", "pending_approval"
    Guid? ApprovalId,
    string? Message,
    string? ProposedValue);

using System.Security.Cryptography;
using System.Text;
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

    /// <summary>Configuration key holding the emergency lockdown bypass token.</summary>
    public const string LockdownBypassTokenKey = "lockdown.bypass_token";

    /// <summary>
    /// True when a presented X-Lockdown-Override header matches the configured bypass token.
    ///
    /// The raw value is read deliberately: the public read path masks secrets, and
    /// <see cref="SystemConfiguration.GetMaskedValue"/> returns the constant "****" for any
    /// secret of 4 characters or fewer. Comparing the header against that made the kill switch
    /// FAIL OPEN — any client sending "X-Lockdown-Override: ****" bypassed an active lockdown —
    /// while a longer token could never match, so the documented emergency bypass silently did
    /// nothing. The comparison is constant-time so the token cannot be recovered by timing.
    /// </summary>
    public async Task<bool> IsValidLockdownBypassTokenAsync(string? presentedToken)
    {
        if (string.IsNullOrEmpty(presentedToken))
            return false;

        var expected = await _repository.GetRawConfigurationValueAsync(LockdownBypassTokenKey);
        if (string.IsNullOrEmpty(expected))
            return false;

        return CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(presentedToken),
            Encoding.UTF8.GetBytes(expected));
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

        var (config, isNewKey) = configResult.Value!;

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
                return await CreateApprovalAsync(config, command, isNewKey);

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
        SystemConfiguration config, SetConfigurationCommand command, bool isNewKey = false)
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
                config.Key, isNewKey ? string.Empty : config.GetMaskedValue(), config.Tier, config.Version,
                "pending_approval", existingApproval.Id, $"A change for '{config.Key}' is already pending approval (created by admin {existingApproval.RequestedBy}).",
                MaskValue(config, command.Value)));
        }

        // Create an approval request using the existing ApprovalService infrastructure
        // We reuse ApprovalRequest by using TransactionId as a config-key surrogate,
        // Amount as version placeholder, and reason to store the proposed new value.
        var approvalResult = await _approvalService.CheckRequiresConfigChangeApprovalAsync(
            config.Key, command.Value, requestType, command.UpdatedBy, command.Reason ?? "No reason provided");

        if (approvalResult.IsFailure)
            return Result.Failure<ConfigurationChangeResult>(approvalResult.Error!);

        var check = approvalResult.Value!;

        // Record as pending in history. The proposed value is stored (masked when the key is
        // secret) so the audit trail shows what was requested, not just that something was.
        // A brand-new key has no current value, and no config row is written until approval.
        var history = new SystemConfigurationHistory(
            config.Key, isNewKey ? null : config.GetMaskedValue(), MaskValue(config, command.Value),
            command.UpdatedBy, command.Reason ?? "Pending change",
            isNewKey ? "create_pending" : "update_pending",
            config.Version, ConfigChangeApprovalStatus.Pending);
        await _repository.AddConfigurationHistoryAsync(history);

        _logger.LogInformation(
            "Tier {Tier} config change for {Key} pending approval (request {ApprovalId}, new key: {IsNewKey})",
            config.Tier, config.Key, check.ApprovalRequest?.Id, isNewKey);

        return Result.Success(new ConfigurationChangeResult(
            config.Key, isNewKey ? string.Empty : config.GetMaskedValue(), config.Tier, config.Version,
            "pending_approval", check.ApprovalRequest?.Id,
            check.Message, MaskValue(config, command.Value)));
    }

    /// <summary>
    /// Applies a Tier 2/3 change that a second, distinct SuperAdmin has approved (checker action).
    /// This is the half of maker-checker that used to be missing: approving a request only ever
    /// flipped its status, so an approved kill-switch change was never written to the config table
    /// and the system stayed locked while the UI reported success.
    /// </summary>
    public async Task<Result<ConfigurationChangeResult>> ApplyApprovedChangeAsync(
        string key,
        string proposedValue,
        ApprovalRequestType requestType,
        Guid makerId,
        Guid checkerId,
        string? reason)
    {
        var config = await _repository.GetConfigurationByKeyAsync(key);

        // A new key has no config row until now: it is deliberately not written at request time
        // (see ValidateChangeAsync), so approving the request is what brings the key into existence.
        if (config is null)
            return await CreateApprovedConfigAsync(key, proposedValue, requestType, makerId, checkerId, reason);

        var validationResult = await _validator.ValidateAsync(key, proposedValue, config.ValueType, config.Tier);
        if (validationResult.IsFailure)
            return Result.Failure<ConfigurationChangeResult>(validationResult.Error!);

        var oldValueMasked = config.GetMaskedValue();

        var updateResult = config.Update(proposedValue, checkerId, config.Version, reason);
        if (updateResult.IsFailure)
            return Result.Failure<ConfigurationChangeResult>(updateResult.Error!);

        await _repository.UpdateConfigurationAsync(config);

        // Append-only history: changed by the maker, approved by the checker.
        var history = new SystemConfigurationHistory(
            config.Key, oldValueMasked, config.GetMaskedValue(),
            makerId, reason ?? "Approved configuration change", "updated",
            config.Version, ConfigChangeApprovalStatus.Approved);
        history.RecordApproval(checkerId, ConfigChangeApprovalStatus.Approved);
        await _repository.AddConfigurationHistoryAsync(history);

        _logger.LogInformation(
            "Tier {Tier} config {Key} applied by approval of {CheckerId} (maker {MakerId}) → version {Version}",
            config.Tier, config.Key, checkerId, makerId, config.Version);

        return Result.Success(new ConfigurationChangeResult(
            config.Key, config.GetMaskedValue(), config.Tier, config.Version,
            "applied", null,
            $"Approved by {checkerId} and applied (version {config.Version}).",
            config.GetMaskedValue()));
    }

    /// <summary>
    /// Creates a configuration key that a second SuperAdmin has approved. The tier comes from the
    /// approval request type (the maker's declared tier), and the value type/category are inferred
    /// from the key the same way a normal write does.
    /// </summary>
    private async Task<Result<ConfigurationChangeResult>> CreateApprovedConfigAsync(
        string key,
        string proposedValue,
        ApprovalRequestType requestType,
        Guid makerId,
        Guid checkerId,
        string? reason)
    {
        // Secretness is not carried on an approval request, so a credential key must never be
        // *created* by one: it would be created non-secret and every read path would hand the
        // value out in plaintext. (The request path refuses new secrets too — see
        // ValidateChangeAsync — but an out-of-band or pre-existing request must not slip past.)
        if (KeyNameImpliesSecret(key))
        {
            return Result.Failure<ConfigurationChangeResult>(
                $"'{key}' looks like it holds a credential, and a new secret key cannot be " +
                "created by an approval. Seed the key first, then change its value through maker-checker.");
        }

        var requestTier = TierForRequestType(requestType);
        var floor = MinimumTierForKey(key);

        // Defense in depth: the request path floors the declared tier, so this should be
        // unreachable — but an approval created out of band (or before the floor existed)
        // must not be honoured at less than the key's floor, which would let a Tier-2
        // approval create a key that needs Tier 3.
        if (requestTier < floor)
        {
            return Result.Failure<ConfigurationChangeResult>(
                $"'{key}' requires at least Tier {(int)floor} ({floor}), but this approval was " +
                $"raised at Tier {(int)requestTier} ({requestTier}). Reject it and request the change again.");
        }

        var tier = requestTier;
        var valueType = InferValueTypeFromKey(key, proposedValue);
        var category = InferCategoryFromKey(key);

        var validationResult = await _validator.ValidateAsync(key, proposedValue, valueType, tier);
        if (validationResult.IsFailure)
            return Result.Failure<ConfigurationChangeResult>(validationResult.Error!);

        var created = new SystemConfiguration(key, proposedValue, null, tier, valueType, false, category);
        await _repository.AddConfigurationAsync(created);

        var history = new SystemConfigurationHistory(
            key, null, created.GetMaskedValue(),
            makerId, reason ?? "Created by approved config change", "created",
            created.Version, ConfigChangeApprovalStatus.Approved);
        history.RecordApproval(checkerId, ConfigChangeApprovalStatus.Approved);
        await _repository.AddConfigurationHistoryAsync(history);

        _logger.LogInformation(
            "Tier {Tier} config {Key} created by approval of {CheckerId} (maker {MakerId}) → version {Version}",
            tier, key, checkerId, makerId, created.Version);

        return Result.Success(new ConfigurationChangeResult(
            key, created.GetMaskedValue(), tier, created.Version,
            "applied", null,
            $"Approved by {checkerId} and created (version {created.Version}).",
            created.GetMaskedValue()));
    }

    /// <summary>The tier a Tier 2/3 approval request maps to.</summary>
    private static ConfigTier TierForRequestType(ApprovalRequestType type) => type switch
    {
        ApprovalRequestType.ConfigChangeTier3 => ConfigTier.Critical,
        _ => ConfigTier.Sensitive
    };

    private static ConfigTier MaxTier(ConfigTier a, ConfigTier b) => a > b ? a : b;

    /// <summary>
    /// The tier a new key may never be declared below, derived from its namespace.
    ///
    /// The tier is a property of what the key controls, not of the request that creates it,
    /// so the maker's declaration is only ever allowed to raise it. Without this floor a
    /// single admin could POST a new "lockdown.registration" (or a credential key) at Tier 1
    /// and have it applied instantly, no second SuperAdmin involved. Existing keys are
    /// unaffected: their tier is metadata that is never recomputed from the name.
    /// </summary>
    public static ConfigTier MinimumTierForKey(string key)
    {
        var k = key.Trim().ToLowerInvariant();

        // Credentials, trust anchors and bypass tokens are the crown jewels: never single-admin.
        if (KeyNameImpliesSecret(k))
            return ConfigTier.Critical;

        // Emergency brakes: a kill switch must always go through four eyes.
        if (k.StartsWith("lockdown.", StringComparison.Ordinal)
            || k.StartsWith("kill-switch", StringComparison.Ordinal)
            || k.Contains("kill_switch") || k.Contains("killswitch"))
            return ConfigTier.Sensitive;

        return ConfigTier.Standard;
    }

    /// <summary>
    /// True when a key name says the value is a credential. Such a key must be declared
    /// secret, so it is masked on every read path instead of being returned in plaintext to
    /// whoever can list configuration.
    /// </summary>
    public static bool KeyNameImpliesSecret(string key)
    {
        var k = key.Trim().ToLowerInvariant();
        return k.Contains("secret") || k.Contains("password") || k.Contains("passwd")
            || k.Contains("bypass") || k.Contains("private_key") || k.Contains("apikey")
            || k.Contains("api_key") || k.Contains("signing") || k.Contains("hmac")
            || k.Contains("webhook");
    }

    /// <summary>Masks a value the same way reads do, so history never leaks a secret.</summary>
    private static string MaskValue(SystemConfiguration config, string value)
    {
        if (!config.IsSecret)
            return value;

        return value.Length <= 4 ? "****" : new string('*', value.Length - 4) + value[^4..];
    }

    /// <summary>
    /// Resolves the target of a change: an existing key, or a new key described by the request.
    /// </summary>
    private record ValidatedConfigChange(SystemConfiguration Config, bool IsNewKey);

    /// <summary>
    /// Validates the proposed change against existing configuration metadata.
    /// For existing keys, validates tier/type compatibility. A new Tier 1 key is created here;
    /// a new Tier 2/3 key is returned unpersisted so no value exists before approval.
    /// </summary>
    private async Task<Result<ValidatedConfigChange>> ValidateChangeAsync(
        string key, string value, int? tierInput, bool? isSecretInput)
    {
        var existing = await _repository.GetConfigurationByKeyAsync(key);

        if (existing is not null)
            return Result.Success(new ValidatedConfigChange(existing, IsNewKey: false));

        // New key: create with sensible defaults based on key name. The declared tier is
        // floored by the key's namespace — a maker must not be able to self-declare a new
        // emergency-brake or credential key as Tier 1 and have it apply instantly, which is
        // how maker-checker was bypassed for every brand-new key.
        var declaredTier = tierInput.HasValue ? (ConfigTier)tierInput.Value : ConfigTier.Standard;
        var tier = MaxTier(declaredTier, MinimumTierForKey(key));
        var isSecret = isSecretInput ?? false;
        var category = InferCategoryFromKey(key);
        var valueType = InferValueTypeFromKey(key, value);

        if (tier is ConfigTier.Sensitive or ConfigTier.Critical)
        {
            // Governance: a new Tier 2/3 key must not exist until a second SuperAdmin approves it.
            // Persisting it here (as this used to) meant the proposed value was already live while
            // the change sat "pending" — maker-checker was bypassed for every new key.
            if (isSecret)
            {
                return Result.Failure<ValidatedConfigChange>(
                    $"'{key}' is a new secret key. Secret-ness is not carried on an approval request, " +
                    "so seed the key first and change its value through maker-checker.");
            }

            var pending = new SystemConfiguration(key, value, null, tier, valueType, false, category);
            return Result.Success(new ValidatedConfigChange(pending, IsNewKey: true));
        }

        var newConfig = new SystemConfiguration(
            key, value, null, tier, valueType, isSecret, category);

        await _repository.AddConfigurationAsync(newConfig);

        // Record creation in history
        var history = new SystemConfigurationHistory(
            key, null, newConfig.GetMaskedValue(),
            Guid.Empty, "Initial creation", "created", 1);
        await _repository.AddConfigurationHistoryAsync(history);

        return Result.Success(new ValidatedConfigChange(newConfig, IsNewKey: true));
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

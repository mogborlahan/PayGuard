using System.Text.Json;
using Microsoft.Extensions.Logging;
using PayGuard.Admin.Domain;
using PayGuard.Shared.Extensions;

namespace PayGuard.Admin.Infrastructure;

/// <summary>
/// Validates configuration values against their declared type, allowed ranges/enums,
/// and cross-field dependency rules. Per §13.2, every key has a declared type,
/// allowed range/enum, and cross-field dependency rules.
/// Cross-field checks use the repository to read related keys.
/// </summary>
public class ConfigValidationService
{
    private readonly AdminRepository _repository;
    private readonly ILogger<ConfigValidationService> _logger;

    public ConfigValidationService(AdminRepository repository, ILogger<ConfigValidationService> logger)
    {
        _repository = repository;
        _logger = logger;
    }

    /// <summary>
    /// Validates a configuration value. Returns success with parsed/coerced value string,
    /// or failure with a specific error message.
    /// </summary>
    public async Task<Result<string>> ValidateAsync(
        string key,
        string value,
        ConfigValueType valueType,
        ConfigTier tier)
    {
        // 1. Type validation
        var typeResult = await ValidateType(value, valueType, key);
        if (typeResult.IsFailure)
            return typeResult;

        // 2. Key-specific range/enum validation
        var rangeResult = await ValidateKeySpecificAsync(key, value, valueType, tier);
        if (rangeResult.IsFailure)
            return rangeResult;

        return Result.Success(value);
    }

    /// <summary>
    /// Validates that the value can be parsed/coerced to the declared type.
    /// </summary>
    private async Task<Result<string>> ValidateType(string value, ConfigValueType valueType, string key)
    {
        // The lockdown bypass token is the one key whose "off" state IS the empty value: the
        // middleware treats an empty stored token as "no bypass configured" (fail closed), and
        // the key is seeded empty. Without this exception the admin UI's "clear bypass token"
        // action can only fail validation, leaving a stale bypass in place.
        if (string.IsNullOrEmpty(value))
        {
            return string.Equals(key, ConfigurationService.LockdownBypassTokenKey, StringComparison.OrdinalIgnoreCase)
                ? Result.Success(value)
                : Result.Failure<string>($"Value for '{key}' cannot be empty.");
        }

        return valueType switch
        {
            ConfigValueType.Int => int.TryParse(value, out _)
                ? Result.Success(value)
                : Result.Failure<string>($"Value for '{key}' must be a valid integer."),

            ConfigValueType.Decimal => decimal.TryParse(value, out _)
                ? Result.Success(value)
                : Result.Failure<string>($"Value for '{key}' must be a valid decimal number."),

            ConfigValueType.Bool => bool.TryParse(value, out _)
                ? Result.Success(value)
                : Result.Failure<string>($"Value for '{key}' must be 'true' or 'false'."),

            ConfigValueType.Json => await ValidateJson(value, key),

            ConfigValueType.String => Result.Success(value),

            _ => Result.Failure<string>($"Unknown value type for '{key}'.")
        };
    }

    private async Task<Result<string>> ValidateJson(string value, string key)
    {
        try
        {
            JsonDocument.Parse(value);
            return Result.Success(value);
        }
        catch (JsonException ex)
        {
            return Result.Failure<string>($"Value for '{key}' must be valid JSON: {ex.Message}");
        }
    }

    /// <summary>
    /// Key-specific validation rules. Checks ranges, enums, and cross-field constraints.
    /// </summary>
    private async Task<Result<string>> ValidateKeySpecificAsync(
        string key, string value, ConfigValueType valueType, ConfigTier tier)
    {
        // Range validation for numeric keys
        if (valueType is ConfigValueType.Int or ConfigValueType.Decimal)
        {
            var numericResult = await ValidateNumericRange(key, value, valueType, tier);
            if (numericResult.IsFailure)
                return numericResult;
        }

        // Key-specific cross-field validation
        var upperKey = key.ToUpperInvariant();
        return upperKey switch
        {
            "BUYER_FEE_BPS" or "SELLER_FEE_BPS" => await ValidateBps(key, value),
            "MIN_TRANSACTION_AMOUNT_KOBO" => await ValidateMinMax(key, value, "MAX_TRANSACTION_AMOUNT_KOBO", mustBeLessThan: true),
            "MAX_TRANSACTION_AMOUNT_KOBO" => await ValidateMinMax(key, value, "MIN_TRANSACTION_AMOUNT_KOBO", mustBeLessThan: false),
            "INSPECTION_WINDOW_MIN_HOURS" => await ValidateMinMax(key, value, "INSPECTION_WINDOW_MAX_HOURS", mustBeLessThan: true),
            "INSPECTION_WINDOW_MAX_HOURS" => await ValidateMinMax(key, value, "INSPECTION_WINDOW_MIN_HOURS", mustBeLessThan: false),
            "MAKER_CHECKER_THRESHOLD_KOBO" => await ValidateMakerCheckerThreshold(value, tier),
            "AUTO_RELEASE_DAYS" or "DISPUTE_AUTO_ESCALATION_DAYS" => await ValidatePositiveInt(key, value),
            "PAYMENT_WINDOW_MINUTES" or "PENDING_PAYMENT_REMINDER_INTERVAL_HOURS" => await ValidatePositiveInt(key, value),
            "DISPUTE_EVIDENCE_WINDOW_HOURS" or "APPEAL_WINDOW_HOURS" => await ValidatePositiveInt(key, value),
            _ => Result.Success(value)
        };
    }

    private async Task<Result<string>> ValidateNumericRange(string key, string value, ConfigValueType valueType, ConfigTier tier)
    {
        if (valueType == ConfigValueType.Int)
        {
            if (!int.TryParse(value, out var intVal))
                return Result.Failure<string>($"Value for '{key}' must be a valid integer.");

            if (intVal < 0 || intVal > 100_000_000)
                return Result.Failure<string>($"Value for '{key}' ({intVal}) is outside the allowed range (0-100,000,000).");
        }
        else if (valueType == ConfigValueType.Decimal)
        {
            if (!decimal.TryParse(value, out var decVal))
                return Result.Failure<string>($"Value for '{key}' must be a valid decimal number.");

            if (decVal < 0 || decVal > 1_000_000_000_000m)
                return Result.Failure<string>($"Value for '{key}' ({decVal:N}) is outside the allowed range.");
        }

        return Result.Success(value);
    }

    private async Task<Result<string>> ValidateBps(string key, string value)
    {
        if (!int.TryParse(value, out var bps) || bps < 0 || bps > 10000)
            return Result.Failure<string>($"'{key}' must be between 0 and 10000 basis points (0% to 100%).");

        return Result.Success(value);
    }

    private async Task<Result<string>> ValidatePositiveInt(string key, string value)
    {
        if (!int.TryParse(value, out var intVal) || intVal <= 0 || intVal > 36500)
            return Result.Failure<string>($"'{key}' must be a positive integer between 1 and 36500.");

        return Result.Success(value);
    }

    /// <summary>
    /// Validates MIN less-than-or-equal-to MAX cross-field constraints.
    /// </summary>
    private async Task<Result<string>> ValidateMinMax(
        string key, string value, string relatedKey, bool mustBeLessThan)
    {
        if (!decimal.TryParse(value, out var val))
            return Result.Failure<string>($"'{key}' must be a valid number.");

        var related = await _repository.GetConfigurationByKeyAsync(relatedKey);
        if (related is null)
            return Result.Success(value);

        if (!decimal.TryParse(related.Value, out var relatedVal))
            return Result.Success(value);

        if (mustBeLessThan && val > relatedVal)
            return Result.Failure<string>($"'{key}' ({val}) must be <= '{relatedKey}' ({relatedVal}).");

        if (!mustBeLessThan && val < relatedVal)
            return Result.Failure<string>($"'{key}' ({val}) must be >= '{relatedKey}' ({relatedVal}).");

        return Result.Success(value);
    }

    /// <summary>
    /// The maker-checker threshold itself is always Tier 3 (circular-risk guard per §9.2).
    /// </summary>
    private async Task<Result<string>> ValidateMakerCheckerThreshold(string value, ConfigTier tier)
    {
        if (tier != ConfigTier.Critical)
            return Result.Failure<string>(
                "MAKER_CHECKER_THRESHOLD_KOBO must always be Tier 3 (Critical) per §9.2 circular-risk guard.");

        if (!long.TryParse(value, out var threshold) || threshold < 0)
            return Result.Failure<string>("MAKER_CHECKER_THRESHOLD_KOBO must be a non-negative integer (in kobo).");

        return Result.Success(value);
    }
}

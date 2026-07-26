using PayGuard.Shared.Abstractions;
using PayGuard.Shared.Extensions;

namespace PayGuard.Admin.Domain;

/// <summary>
/// The configuration tier (1=Standard, 2=Sensitive, 3=Critical).
/// Per §13.2: Tier 1 applies immediately, Tier 2/3 require maker-checker approval.
/// Tier 3 additionally requires a WORM audit log entry.
/// </summary>
public enum ConfigTier
{
    Standard = 1,
    Sensitive = 2,
    Critical = 3
}

/// <summary>
/// The data type of a configuration value, used for validation and type coercion.
/// </summary>
public enum ConfigValueType
{
    String = 0,
    Int = 1,
    Decimal = 2,
    Bool = 3,
    Json = 4
}

/// <summary>
/// Functional category grouping for configuration keys.
/// </summary>
public enum ConfigCategory
{
    Money = 0,
    Timing = 1,
    BaaS = 2,
    Identity = 3,
    Fraud = 4,
    Security = 5,
    Notifications = 6,
    FeatureFlags = 7
}

/// <summary>
/// Represents a single configuration key with governance metadata.
/// Per §13: every configuration value that affects money movement, fraud tolerance,
/// provider routing, or identity verification is versioned, tiered, and audited.
/// Secrets never round-trip in plaintext on read endpoints.
/// </summary>
public class SystemConfiguration : BaseEntity
{
    public string Key { get; private set; }
    public string Value { get; private set; }
    public string? Description { get; private set; }
    public Guid? UpdatedBy { get; private set; }

    /// <summary>1=Standard (immediate), 2=Sensitive (maker-checker), 3=Critical (maker-checker+WORM).</summary>
    public ConfigTier Tier { get; private set; }

    /// <summary>The data type for validation and client-side coercion.</summary>
    public ConfigValueType ValueType { get; private set; }

    /// <summary>If true, value is encrypted at rest and masked (last 4 chars) on read endpoints.</summary>
    public bool IsSecret { get; private set; }

    /// <summary>Optimistic concurrency version. Incremented on every update.</summary>
    public int Version { get; private set; }

    /// <summary>Functional category for grouping in the admin UI.</summary>
    public ConfigCategory Category { get; private set; }

    private SystemConfiguration()
    {
        Key = string.Empty;
        Value = string.Empty;
    }

    public SystemConfiguration(
        string key,
        string value,
        string? description = null,
        ConfigTier tier = ConfigTier.Standard,
        ConfigValueType valueType = ConfigValueType.String,
        bool isSecret = false,
        ConfigCategory category = ConfigCategory.Money)
    {
        Key = key;
        Value = value;
        Description = description;
        Tier = tier;
        ValueType = valueType;
        IsSecret = isSecret;
        Category = category;
        Version = 1;
    }

    /// <summary>
    /// Updates the configuration value. Increments version for optimistic concurrency.
    /// Returns a failure if the provided version does not match the current version (stale write).
    /// </summary>
    public Result Update(string value, Guid updatedBy, int expectedVersion, string? description = null)
    {
        if (expectedVersion != Version)
            return Result.Failure(
                $"Version conflict: expected version {expectedVersion}, current version {Version}. " +
                "The configuration was modified by another admin. Refresh and retry.");

        Value = value;
        UpdatedBy = updatedBy;
        Version++;
        if (description is not null)
            Description = description;
        UpdatedAt = DateTime.UtcNow;
        return Result.Success();
    }

    /// <summary>Returns a masked version of the value (last 4 chars only) for secret fields.</summary>
    public string GetMaskedValue()
    {
        if (!IsSecret || string.IsNullOrEmpty(Value))
            return Value;

        if (Value.Length <= 4)
            return "****";

        return new string('*', Value.Length - 4) + Value[^4..];
    }
}

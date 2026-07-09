using PayGuard.Shared.Abstractions;

namespace PayGuard.Notifications.Domain;

/// <summary>
/// Stores Firebase Cloud Messaging (FCM) device registration tokens per user.
/// A user may have multiple devices and thus multiple tokens.
/// Tokens can become stale (e.g., app reinstall) so old tokens are replaced.
/// </summary>
public class DeviceToken : BaseEntity
{
    /// <summary>The user who owns this device token.</summary>
    public Guid UserId { get; private set; }

    /// <summary>The FCM registration token (device-specific).</summary>
    public string Token { get; private set; }

    /// <summary>Device platform description (e.g., "android", "ios", "web").</summary>
    public string Platform { get; private set; }

    /// <summary>Whether this token is still active. Inactive tokens are skipped during push delivery.</summary>
    public bool IsActive { get; private set; } = true;

    /// <summary>Last time this token was used to successfully send a notification.</summary>
    public DateTime? LastUsedAt { get; private set; }

    private DeviceToken()
    {
        Token = string.Empty;
        Platform = string.Empty;
    }

    public DeviceToken(Guid userId, string token, string platform)
    {
        UserId = userId;
        Token = token;
        Platform = platform.ToLowerInvariant();
    }

    /// <summary>Marks this token as used (called after successful push delivery).</summary>
    public void MarkUsed()
    {
        LastUsedAt = DateTime.UtcNow;
        UpdatedAt = DateTime.UtcNow;
    }

    /// <summary>Deactivates this token (e.g., FCM reported it as invalid).</summary>
    public void Deactivate()
    {
        IsActive = false;
        UpdatedAt = DateTime.UtcNow;
    }
}

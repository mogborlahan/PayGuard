namespace PayGuard.Identity.Domain;

/// <summary>
/// Tracks a user's active session. The single source of truth for session validity.
/// Every authenticated request checks the session status — JWTs alone are not trusted.
/// A partial unique index on (UserId) WHERE Status = 'Active' enforces the
/// one-session-per-user concurrency limit at the database level.
/// </summary>
public class UserSession
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }

    /// <summary>Active, ExpiredIdle, ExpiredAbsolute, Revoked</summary>
    public string Status { get; set; } = "Active";

    /// <summary>
    /// The role the session was created with (Buyer or Seller). Persisted so that
    /// token refresh mints a new JWT with the SAME active role — previously refresh
    /// used roles.FirstOrDefault() (Buyer), which silently demoted users who were
    /// in Seller view back to Buyer and caused 403 "Access denied. Required role:
    /// Seller" on seller-only endpoints after the 401 auto-refresh.
    /// </summary>
    public string? ActiveRole { get; set; }

    /// <summary>Human-readable device label (e.g. "Chrome on Windows")</summary>
    public string? DeviceLabel { get; set; }

    /// <summary>IP address at session creation</summary>
    public string? IpAddress { get; set; }

    /// <summary>User-Agent header at session creation</summary>
    public string? UserAgent { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime LastActivityAt { get; set; } = DateTime.UtcNow;

    /// <summary>Rolling idle timeout — extended on each valid request, capped by AbsoluteExpiresAt</summary>
    public DateTime? IdleExpiresAt { get; set; }

    /// <summary>Fixed at creation — forces full re-login when hit regardless of activity</summary>
    public DateTime? AbsoluteExpiresAt { get; set; }

    public DateTime? RevokedAt { get; set; }

    /// <summary>USER, ADMIN, SYSTEM_CONCURRENT_LIMIT, SYSTEM_PASSWORD_CHANGE, SYSTEM_TOKEN_REUSE_DETECTED</summary>
    public string? RevokedBy { get; set; }
    public string? RevocationReason { get; set; }

    /// <summary>Groups refresh tokens from one login for reuse detection</summary>
    public string? RefreshTokenFamilyId { get; set; }

    /// <summary>
    /// Device fingerprint hash — derived from User-Agent, Accept-Language, and other
    /// browser/device characteristics at session creation. Used for anomaly detection:
    /// if a subsequent request presents a fingerprint that drastically differs from
    /// this stored value, the session may be compromised and can be flagged.
    /// SHA-256 of concatenated header values for privacy preservation.
    /// </summary>
    public string? DeviceFingerprintHash { get; set; }

    /// <summary>Incremented on each token rotation within the family</summary>
    public int RefreshTokenVersion { get; set; }

    /// <summary>Current access token's JWT ID (jti)</summary>
    public string? CurrentJti { get; set; }

    /// <summary>
    /// True when this session's CurrentJti was stored by pre-fix code (a random GUID
    /// instead of the access token's real jti) or the real jti could not be parsed.
    /// The now-live per-request session check cannot match such a session's token, so
    /// it will force a re-login on the user's next request. Surfaced in the admin
    /// Sessions view so ops can identify sessions affected by the jti fix.
    /// </summary>
    public bool CurrentJtiLegacy { get; set; }

    /// <summary>Hash of the current refresh token</summary>
    public string? RefreshTokenHash { get; set; }

    // Navigation property
    public ApplicationUser User { get; set; } = null!;
}

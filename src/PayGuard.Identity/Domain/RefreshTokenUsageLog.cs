using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace PayGuard.Identity.Domain;

/// <summary>
/// Append-only log for refresh token usage, required for reuse detection audits (§5 of Session Management spec).
/// Records every refresh token operation — both VALID and REUSE_DETECTED — for audit trail purposes.
/// This table is NEVER mutated; only INSERTs are performed.
/// </summary>
[Table("refresh_token_usage_log", Schema = "identity")]
public class RefreshTokenUsageLog
{
    /// <summary>
    /// Primary key.
    /// </summary>
    [Key]
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>
    /// The session associated with this token (nullable for reuse detections against already-revoked sessions).
    /// </summary>
    public Guid? SessionId { get; set; }

    /// <summary>
    /// The family ID that groups all rotated tokens from one login session.
    /// </summary>
    [MaxLength(64)]
    public string TokenFamilyId { get; set; } = string.Empty;

    /// <summary>
    /// The JWT ID (jti) associated with this token.
    /// </summary>
    [MaxLength(64)]
    public string? Jti { get; set; }

    /// <summary>
    /// When the token was used.
    /// </summary>
    public DateTime UsedAt { get; set; } = DateTime.UtcNow;

    /// <summary>
    /// IP address from which the token was presented (for fraud analysis).
    /// </summary>
    [MaxLength(50)]
    public string? IpAddress { get; set; }

    /// <summary>
    /// Result of the token usage: 0 = VALID, 1 = REUSE_DETECTED.
    /// </summary>
    public int Result { get; set; } // 0 = VALID, 1 = REUSE_DETECTED
}

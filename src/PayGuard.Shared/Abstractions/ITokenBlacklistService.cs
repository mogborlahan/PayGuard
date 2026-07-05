namespace PayGuard.Shared.Abstractions;

/// <summary>
/// Service for blacklisting JWT access tokens to prevent their use after logout,
/// token refresh, or account suspension. Uses Redis with TTL matching the token's
/// remaining lifetime so blacklist entries auto-expire.
/// </summary>
public interface ITokenBlacklistService
{
    /// <summary>
    /// Blacklists a JWT identified by its jti (JWT ID) claim.
    /// The entry will auto-expire after the specified TTL (matching the token's remaining lifetime).
    /// </summary>
    Task BlacklistJwtAsync(string jti, TimeSpan ttl);

    /// <summary>
    /// Checks whether a JWT (identified by its jti) has been blacklisted.
    /// </summary>
    Task<bool> IsJwtBlacklistedAsync(string jti);

    /// <summary>
    /// Revokes all active tokens for a user: deletes all refresh tokens and
    /// stores a user-level blacklist entry so that existing JWTs are rejected
    /// on the next authenticated request. The user will need to log in again.
    /// </summary>
    Task RevokeAllUserTokensAsync(Guid userId);

    /// <summary>
    /// Checks whether a user-level token revocation has been issued.
    /// When true, the user's existing JWTs should be rejected regardless of their jti.
    /// </summary>
    Task<bool> IsUserBlacklistedAsync(Guid userId);

    /// <summary>
    /// Removes the user-level blacklist entry, typically called when an admin
    /// re-enables a previously suspended account. After clearing, the user can
    /// log in and obtain tokens that will pass validation.
    /// </summary>
    Task ClearUserBlacklistAsync(Guid userId);
}

using PayGuard.Admin.Domain;

namespace PayGuard.Admin.Application;

/// <summary>
/// Result returned when listing break-glass sessions.
/// </summary>
public record BreakGlassSessionResult(
    Guid Id,
    string RequestedByName,
    string Aspect,
    string Reason,
    string Status,
    DateTime ExpiresAt,
    DateTime CreatedAt,
    bool IsActive,
    bool IsDrill,
    Guid? RevokedBy,
    string? RevocationReason,
    DateTime? ResolvedAt);

/// <summary>
/// Command to activate a new break-glass session.
/// </summary>
public record ActivateBreakGlassCommand(
    Guid RequestedBy,
    string Aspect,
    string Reason,
    int DurationMinutes = 60,
    bool IsDrill = false);

/// <summary>
/// Command to revoke an active break-glass session.
/// </summary>
public record RevokeBreakGlassCommand(
    Guid BreakGlassId,
    Guid RevokedBy,
    string Reason);

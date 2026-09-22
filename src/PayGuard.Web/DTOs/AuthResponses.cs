using PayGuard.Shared.DTOs;

namespace PayGuard.Web.DTOs;

/// <summary>
/// Response returned after NIN-only registration (step 1 of 3).
/// Contains the registration token needed for subsequent steps and the
/// NIN-verified identity data (name + photo) for the masked confirmation UI.
/// AuthResponse and ErrorResponse are defined in PayGuard.Shared.DTOs.
/// </summary>
public record RegisterResponse(
    string RegistrationToken,
    string? FirstName = null,
    string? LastName = null,
    string? PhotoUrl = null);

/// <summary>
/// One row of the user's own session list (GET /api/v1/auth/sessions). "My Sessions"
/// gives users visibility into which devices/IPs are attached to their account —
/// the same data ops sees in the admin Sessions view, scoped to the caller.
/// IsCurrent marks the session backing the token used for this request.
/// </summary>
public record UserSessionInfo(
    Guid Id,
    string? DeviceLabel,
    string? IpAddress,
    string? ActiveRole,
    string Status,
    DateTime CreatedAt,
    DateTime LastActivityAt,
    DateTime? IdleExpiresAt,
    DateTime? AbsoluteExpiresAt,
    bool IsCurrent = false);

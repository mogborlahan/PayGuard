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

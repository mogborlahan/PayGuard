namespace PayGuard.Shared.DTOs;

public record AuthResponse(
    string AccessToken,
    string RefreshToken,
    DateTime ExpiresAt,
    Guid UserId,
    string Email,
    string FirstName,
    string LastName,
    IReadOnlyList<string> Roles,
    string? Username = null,
    string? DeviceId = null,
    bool MustChangePassword = false)
{
    /// <summary>The user's active role ("Buyer" or "Seller") from the JWT active_role claim.</summary>
    public string ActiveRole { get; init; } = Roles.FirstOrDefault() ?? "Buyer";
};

public record ErrorResponse(string Error, int StatusCode);

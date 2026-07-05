using PayGuard.Shared.Extensions;

namespace PayGuard.Identity.Application;

/// <summary>Command to register a new user account.</summary>
public record RegisterCommand(
    string Email,
    string Phone,
    string Password,
    string FirstName,
    string LastName);

/// <summary>Command to authenticate a user with email and password.</summary>
public record LoginCommand(string Email, string Password);
/// <summary>Command to refresh an expired JWT access token.</summary>
public record RefreshTokenCommand(string RefreshToken);
/// <summary>Command to verify a user's email address using an OTP.</summary>
public record VerifyEmailCommand(string Email, string Otp);
/// <summary>Command to verify a user's phone number using an OTP.</summary>
public record VerifyPhoneCommand(string Phone, string Otp);
/// <summary>Command to initiate a password reset flow for the given email.</summary>
public record ForgotPasswordCommand(string Email);
/// <summary>Command to reset a password using a reset code sent to the user's email.</summary>
public record ResetPasswordCommand(string Email, string ResetCode, string NewPassword);

/// <summary>Result returned after successful authentication containing tokens and user info.</summary>
public record AuthResult(
    string AccessToken,
    string RefreshToken,
    DateTime ExpiresAt,
    Guid UserId,
    string Email,
    string FirstName,
    string LastName);

/// <summary>User profile information returned from the profile endpoint.</summary>
public record UserProfileResult(
    Guid Id,
    string Email,
    string FirstName,
    string LastName,
    bool EmailVerified,
    bool PhoneVerified);

/// <summary>Service for user authentication and account management operations.</summary>
public interface IAuthService
{
    Task<Result<AuthResult>> RegisterAsync(RegisterCommand command);
    Task<Result<AuthResult>> LoginAsync(LoginCommand command);
    Task<Result<AuthResult>> RefreshTokenAsync(RefreshTokenCommand command);
    Task<Result> VerifyEmailAsync(VerifyEmailCommand command);
    Task<Result> VerifyPhoneAsync(VerifyPhoneCommand command);
    Task GenerateAndSendVoiceOtpAsync(string phone);
    Task<Result> ForgotPasswordAsync(ForgotPasswordCommand command);
    Task<Result> ResetPasswordAsync(ResetPasswordCommand command);

    /// <summary>
    /// Revokes all active tokens for the current user (blacklists current JWT + deletes refresh tokens).
    /// Used for "log out from all devices" or admin-initiated token revocation.
    /// </summary>
    Task<Result> LogoutAllAsync(Guid userId, string currentJti, DateTime currentJwtExpiresAt);
}

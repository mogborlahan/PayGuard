namespace PayGuard.Identity.Application;

public record RegisterCommand(
    string Email,
    string Phone,
    string Password,
    string FirstName,
    string LastName);

public record LoginCommand(
    string Email,
    string Password);

public record RefreshTokenCommand(
    string RefreshToken);

public record VerifyEmailCommand(
    string Email,
    string Otp);

public record VerifyPhoneCommand(
    string Phone,
    string Otp);

public record ForgotPasswordCommand(
    string Email);

public record ResetPasswordCommand(
    string Email,
    string ResetCode,
    string NewPassword);

public record AuthResult(
    string AccessToken,
    string RefreshToken,
    DateTime ExpiresAt,
    Guid UserId,
    string Email,
    string FirstName,
    string LastName,
    IReadOnlyList<string> Roles);

public record UserProfileResult(
    Guid Id,
    string Email,
    string FirstName,
    string LastName,
    bool EmailVerified,
    bool PhoneVerified,
    string KYCStatus,
    decimal TrustScore,
    DateTime CreatedAt);

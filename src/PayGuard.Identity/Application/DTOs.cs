namespace PayGuard.Identity.Application;

// ── Registration (NIN-only initial step) ───────────────────────
public record RegisterCommand(
    string Nin,
    string? DeviceId = null,
    bool ConsentToNinVerification = false,
    string? ContractVersion = null,
    string? IpAddress = null,
    string? UserAgent = null);

/// <summary>
/// Result of NIN-only registration. Contains the registration token for subsequent
/// steps plus the verified identity data (masked name + blurred photo) returned to
/// the client so the user can confirm the NIN they entered belongs to them.
/// </summary>
public record RegisterResult(
    string RegistrationToken,
    string? FirstName = null,
    string? LastName = null,
    string? PhotoUrl = null);

/// <summary>Sets the email on a pending registration, sends OTP.</summary>
public record SetEmailCommand(
    string RegistrationToken,
    string Email);

/// <summary>Sets the phone number on a pending registration, sends voice OTP.</summary>
public record SetPhoneCommand(
    string RegistrationToken,
    string Phone);

/// <summary>Finalizes registration: username + password on email-verified + phone-verified user.</summary>
public record SetupCredentialsCommand(
    string RegistrationToken,
    string Username,
    string Password,
    string? DeviceId = null);

// ── Login (username OR email) ───────────────────────────────────
public record LoginCommand(
    string Login,
    string Password,
    string? DeviceId = null,
    string? DeviceFingerprintHash = null);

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
    IReadOnlyList<string> Roles,
    string? Username = null,
    string? ActiveRole = null);

public record UserProfileResult(
    Guid Id,
    string Email,
    string FirstName,
    string LastName,
    bool EmailVerified,
    bool PhoneVerified,
    string KYCStatus,
    decimal TrustScore,
    DateTime CreatedAt,
    string? Username = null,
    string? DeviceId = null,
    string? EscrowId = null,
    IReadOnlyList<string>? Roles = null,
    bool NinVerified = false,
    bool BvnVerified = false,
    bool FaceMatched = false,
    string? NinVerificationRef = null,
    string? BvnVerificationRef = null,
    string? FaceMatchRef = null,
    string? BankName = null,
    string? BankAccountNumber = null,
    string? BankAccountName = null,
    string? BuyerEscrowId = null,
    string? PhoneNumber = null);

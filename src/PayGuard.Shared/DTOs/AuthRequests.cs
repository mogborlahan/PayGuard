using System.ComponentModel.DataAnnotations;

namespace PayGuard.Shared.DTOs;

public record RegisterRequest(
    [Required, StringLength(11, MinimumLength = 11, ErrorMessage = "NIN must be exactly 11 digits"), RegularExpression(@"^\d{11}$", ErrorMessage = "NIN must be exactly 11 digits")]
    string Nin,
    // Bounded because it is persisted verbatim: the mobile client generates
    // "d_<base36>_<base36>", but nothing stopped a caller posting arbitrary bytes (a script tag was
    // accepted and stored). Every sibling field is constrained; this one was not.
    [StringLength(128, MinimumLength = 1, ErrorMessage = "DeviceId must be 1-128 characters"), RegularExpression(@"^[A-Za-z0-9_.:-]+$", ErrorMessage = "DeviceId may contain only letters, digits and . _ : -")]
    string? DeviceId = null,
    [Required(ErrorMessage = "You must consent to NIN verification to create an account")]
    bool ConsentToNinVerification = false,
    [Required(ErrorMessage = "You must accept the Acceptance and Usage Contract")]
    string? ContractVersion = null);

public record SetEmailRequest(
    [Required] string RegistrationToken,
    [Required, EmailAddress, StringLength(256)] string Email);

public record SetupCredentialsRequest(
    [Required] string RegistrationToken,
    // 12, not 8: IdentityOptions sets Password.RequiredLength = 12
    // (src/PayGuard.Identity/DependencyInjection.cs). A lower bound here let a client accept a
    // password the server then rejected, and the user saw the mismatch as a failed signup.
    [Required, StringLength(128, MinimumLength = 12, ErrorMessage = "Password must be at least 12 characters"), RegularExpression(@"^(?=.*[A-Z])(?=.*[a-z])(?=.*\d)(?=.*[^\da-zA-Z]).*$", ErrorMessage = "Password must contain at least one uppercase letter, one lowercase letter, one digit, and one special character")]
    string Password,
    [Required, StringLength(20, MinimumLength = 3), RegularExpression(@"^[a-z0-9_-]{3,20}$", ErrorMessage = "Username must be 3-20 characters (letters, digits, underscore, hyphen)")]
    string Username,
    // Same bound as RegisterRequest.DeviceId — persisted as the account's bound device.
    [StringLength(128, MinimumLength = 1, ErrorMessage = "DeviceId must be 1-128 characters"), RegularExpression(@"^[A-Za-z0-9_.:-]+$", ErrorMessage = "DeviceId may contain only letters, digits and . _ : -")]
    string? DeviceId = null);

public record LoginRequest(
    [Required] string Login,
    [Required] string Password,
    string? DeviceId = null);

public record RefreshTokenRequest(
    [Required] string RefreshToken);

public record VerifyEmailRequest(
    [Required, EmailAddress] string Email,
    [Required, StringLength(6, MinimumLength = 6), RegularExpression(@"^\d{6}$", ErrorMessage = "OTP must be a 6-digit code")] string Otp);

public record VerifyPhoneRequest(
    [Required, RegularExpression(@"^\+?[\d\s\-()]{7,20}$", ErrorMessage = "A valid phone number is required")] string Phone,
    [Required, StringLength(6, MinimumLength = 6), RegularExpression(@"^\d{6}$", ErrorMessage = "OTP must be a 6-digit code")] string Otp);

public record ForgotPasswordRequest(
    [Required, EmailAddress] string Email);

public record ResetPasswordRequest(
    [Required, EmailAddress] string Email,
    [Required] string ResetCode,
    // Matches IdentityOptions.Password.RequiredLength = 12 — see SetupCredentialsRequest.
    [Required, StringLength(128, MinimumLength = 12, ErrorMessage = "Password must be at least 12 characters"), RegularExpression(@"^(?=.*[A-Z])(?=.*[a-z])(?=.*\d)(?=.*[^\da-zA-Z]).*$", ErrorMessage = "Password must contain at least one uppercase letter, one lowercase letter, one digit, and one special character")]
    string NewPassword);

public record SetPhoneRequest(
    [Required] string RegistrationToken,
    [Required, RegularExpression(@"^\+?[\d\s\-()]{7,20}$", ErrorMessage = "A valid phone number is required (7-20 digits)")] string Phone);

public record SendVoiceOtpRequest(
    [Required, RegularExpression(@"^\+?[\d\s\-()]{7,20}$", ErrorMessage = "A valid phone number is required (7-20 digits)")] string Phone);

public record VerifyStepUpRequest(
    [Required, StringLength(6, MinimumLength = 6), RegularExpression(@"^\d{6}$", ErrorMessage = "OTP must be a 6-digit code")] string Otp);

public record ChangePasswordRequest(
    [Required] string CurrentPassword,
    // Matches IdentityOptions.Password.RequiredLength = 12 — see SetupCredentialsRequest.
    [Required, StringLength(128, MinimumLength = 12, ErrorMessage = "Password must be at least 12 characters"), RegularExpression(@"^(?=.{12}$)(?=.{0,999}*[A-Z])(?=.{0,999}*[a-z])(?=.{0,999}*[0-9])(?=.{0,999}*[^A-Za-z0-9]).*$", ErrorMessage = "Password must be at least 12 characters with uppercase, lowercase, digit, and special character")] string NewPassword);

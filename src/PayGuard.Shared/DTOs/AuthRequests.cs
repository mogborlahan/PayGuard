using System.ComponentModel.DataAnnotations;

namespace PayGuard.Shared.DTOs;

public record RegisterRequest(
    [Required, EmailAddress, StringLength(256)] string Email,
    [Required, RegularExpression(@"^\+?[\d\s\-()]{7,20}$", ErrorMessage = "A valid phone number is required (7-20 digits)")] string Phone,
    [Required, StringLength(128, MinimumLength = 8), RegularExpression(@"^(?=.*[A-Z])(?=.*[a-z])(?=.*\d)(?=.*[^\da-zA-Z]).*$", ErrorMessage = "Password must contain at least one uppercase letter, one lowercase letter, one digit, and one special character")]
    string Password,
    [Required, StringLength(100)] string FirstName,
    [Required, StringLength(100)] string LastName);

public record LoginRequest(
    [Required, EmailAddress] string Email,
    [Required] string Password);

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
    [Required, StringLength(128, MinimumLength = 8), RegularExpression(@"^(?=.*[A-Z])(?=.*[a-z])(?=.*\d)(?=.*[^\da-zA-Z]).*$", ErrorMessage = "Password must contain at least one uppercase letter, one lowercase letter, one digit, and one special character")]
    string NewPassword);

public record SendVoiceOtpRequest(
    [Required, RegularExpression(@"^\+?[\d\s\-()]{7,20}$", ErrorMessage = "A valid phone number is required (7-20 digits)")] string Phone);

public record VerifyStepUpRequest(
    [Required, StringLength(6, MinimumLength = 6), RegularExpression(@"^\d{6}$", ErrorMessage = "OTP must be a 6-digit code")] string Otp);

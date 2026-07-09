using System.ComponentModel.DataAnnotations;
using PayGuard.Web.Validation;

namespace PayGuard.Web.DTOs;

public record InitializePaymentRequest(
    [NotEmptyGuid] Guid TransactionId,
    [Range(0.01, 50_000_000, ErrorMessage = "Payment amount must be between 0.01 and 50,000,000")] decimal Amount,
    [Required, StringLength(3, MinimumLength = 3), RegularExpression(@"^[A-Za-z]{3}$", ErrorMessage = "Currency must be a 3-letter ISO code (e.g., NGN, USD)")] string Currency,
    [Required, EmailAddress] string Email,
    [Url(ErrorMessage = "Callback URL must be a valid absolute URL")] string? CallbackUrl);

public record VerifyPaymentRequest(
    [Required, StringLength(200)] string Reference);

public record AssignVirtualAccountRequest(
    [Required, EmailAddress] string Email,
    [Required, StringLength(100)] string FirstName,
    [Required, StringLength(100)] string LastName,
    [RegularExpression(@"^\+?[\d\s\-()]{7,20}$", ErrorMessage = "A valid phone number is required (7-20 digits)")] string? Phone);

// ── Payment Links ────────────────────────────────────────────────────────

public record CreatePaymentLinkRequest(
    [Required, StringLength(200)] string Description,
    [Range(1, 999999)] int Quantity,
    [Range(0.01, 100_000_000)] decimal UnitPrice,
    [StringLength(3, MinimumLength = 3)] string? Currency,
    DateTime? ExpiresAt);

public record ExtendPaymentLinkRequest(
    [Range(1, 365)] int? ExtensionDays);

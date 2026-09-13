using System.ComponentModel.DataAnnotations;
using PayGuard.Shared.Validation;

namespace PayGuard.Shared.DTOs;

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

public record CreatePaymentLinkRequest(
    [Required, StringLength(200)] string Description,
    [Required, StringLength(2000, MinimumLength = 10, ErrorMessage = "Detailed description must be at least 10 characters")] string DetailedDescription,
    [Required, RegularExpression("^(Electronics|Fashion|Services|Vehicles|RealEstate|Collectibles|Art|Food|Health|Sports|Books|Music|Toys|Home|Office|Other)$", ErrorMessage = "Invalid category")] string Category,
    [Range(1, 999999)] int Quantity,
    [Range(0.01, 100_000_000)] decimal UnitPrice,
    [StringLength(3, MinimumLength = 3)] string? Currency,
    DateTime? ExpiresAt,
    [Range(1, 720)] int InspectionWindowHours = 48,
    IReadOnlyList<string>? ImageUrls = null,
    [Range(0, 10_000_000)] decimal DeliveryFee = 0)
{
    /// <summary>
    /// Explicit link type — "Directed" (default, intended buyer required) or
    /// "Open" (first verified buyer to accept claims it). Spec §5.3 requires the
    /// classification to be explicit, never implicit.
    /// </summary>
    public string LinkType { get; init; } = "Directed";

    /// <summary>
    /// The intended buyer's public escrow identity (9-character format with checksum).
    /// REQUIRED for Directed links; must be omitted for Open links.
    /// </summary>
    [StringLength(9, MinimumLength = 9)]
    public string? BuyerPublicId { get; init; }

    /// <summary>
    /// Reputation sponsorship (spec §17/§18, roadmap D-3/D-4): optional sponsor's
    /// PUBLIC Escrow ID. When present the server resolves the sponsor and validates
    /// the §18 delegation chain (CreateEscrowLink scope) BEFORE the link is created;
    /// a failed check blocks creation (§33). The link is stamped with the delegation
    /// so a later revocation invalidates un-redeemed sponsored links (D-4).
    /// </summary>
    [StringLength(9, MinimumLength = 9)]
    public string? SponsorPublicId { get; init; }
}

public record ExtendPaymentLinkRequest(
    [Range(1, 365)] int? ExtensionDays);

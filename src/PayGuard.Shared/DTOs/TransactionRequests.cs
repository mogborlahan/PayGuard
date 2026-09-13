using System.ComponentModel.DataAnnotations;
using PayGuard.Shared.Validation;

namespace PayGuard.Shared.DTOs;

public record CreateTransactionRequest(
    [NotEmptyGuid] Guid SellerId,
    [Range(0.01, 50_000_000, ErrorMessage = "Transaction amount must be between 0.01 and 50,000,000")] decimal Amount,
    [Required, StringLength(3, MinimumLength = 3), RegularExpression(@"^[A-Za-z]{3}$", ErrorMessage = "Currency must be a 3-letter ISO code (e.g., NGN, USD)")] string Currency,
    [Required, StringLength(1000)] string Description,
    [Range(1, 90, ErrorMessage = "Timeline must be between 1 and 90 days")] int TimelineDays,
    // Reputation sponsorship (EscrowID_Hardening §17/§18): the optional sponsor's PUBLIC
    // Escrow ID. When present the server resolves the sponsor and validates the §18
    // delegation chain BEFORE any sponsorship attaches (§25 pattern — the client never
    // submits an internal user ID for authorization decisions). Null = no sponsorship.
    string? SponsorPublicId = null);

public record ReleaseFundsRequest(
    [Required, StringLength(200)] string SettlementRef);

public record CancelTransactionRequest(
    [Required, StringLength(1000)] string Reason);

public record ReassignBuyerRequest(
    [NotEmptyGuid] Guid NewBuyerId,
    [Required, StringLength(500)] string Reason);

using System.ComponentModel.DataAnnotations;
using PayGuard.Shared.Validation;

namespace PayGuard.Shared.DTOs;

public record TransferRequest(
    [NotEmptyGuid] Guid ToUserId,
    [Range(0.01, 10_000_000, ErrorMessage = "Transfer amount must be between 0.01 and 10,000,000")] decimal Amount,
    [Required, StringLength(3, MinimumLength = 3), RegularExpression(@"^[A-Za-z]{3}$", ErrorMessage = "Currency must be a 3-letter ISO code (e.g., NGN, USD)")] string Currency,
    [StringLength(500)] string? Description);

public record WithdrawRequest(
    [Range(0.01, 10_000_000, ErrorMessage = "Withdrawal amount must be between 0.01 and 10,000,000")] decimal Amount,
    [Required, StringLength(3, MinimumLength = 3), RegularExpression(@"^[A-Za-z]{3}$", ErrorMessage = "Currency must be a 3-letter ISO code (e.g., NGN, USD)")] string Currency,
    [StringLength(500)] string? Description);

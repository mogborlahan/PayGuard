using Microsoft.AspNetCore.Identity;
using PayGuard.Shared.Enums;

namespace PayGuard.Identity.Domain;

public class ApplicationUser : IdentityUser<Guid>
{
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public KYCStatus KYCStatus { get; set; } = KYCStatus.NotSubmitted;
    public decimal TrustScore { get; set; } = 0;
    public bool EmailVerified { get; set; }
    public bool PhoneVerified { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? LastLoginAt { get; set; }
}

using Microsoft.AspNetCore.Identity;
using PayGuard.Identity.Domain;
using PayGuard.Shared.Abstractions;
using PayGuard.Shared.Enums;

namespace PayGuard.Identity.Infrastructure;

/// <summary>
/// Checks a user's KYC verification status using the Identity UserManager.
/// Implements IKycStatusCheck to decouple the Escrow module from Identity.
/// </summary>
public class KycStatusCheck : IKycStatusCheck
{
    private readonly UserManager<ApplicationUser> _userManager;

    public KycStatusCheck(UserManager<ApplicationUser> userManager)
    {
        _userManager = userManager;
    }

    public async Task<bool> IsIdentityVerifiedAsync(Guid userId)
    {
        var user = await _userManager.FindByIdAsync(userId.ToString());
        return user is not null && user.KYCStatus == KYCStatus.Verified;
    }

    public async Task<bool> HasEscrowIdAsync(Guid userId)
    {
        var user = await _userManager.FindByIdAsync(userId.ToString());
        // Check both EscrowId (seller) and BuyerEscrowId (buyer) — a user may
        // have either or both assigned. Both are generated at KYC completion.
        return user is not null &&
               (!string.IsNullOrEmpty(user.EscrowId) || !string.IsNullOrEmpty(user.BuyerEscrowId));
    }

    public async Task<bool> IsKybVerifiedAsync(Guid userId)
    {
        var user = await _userManager.FindByIdAsync(userId.ToString());
        return user is not null && user.KybVerified;
    }
}

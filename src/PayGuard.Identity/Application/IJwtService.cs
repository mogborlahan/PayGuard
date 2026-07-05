using System.Security.Claims;
using PayGuard.Identity.Domain;

namespace PayGuard.Identity.Application;

public interface IJwtService
{
    Task<(string accessToken, DateTime expiresAt)> GenerateAccessTokenAsync(ApplicationUser user, string role);
    string GenerateRefreshToken();
    ClaimsPrincipal? ValidateToken(string token);
}

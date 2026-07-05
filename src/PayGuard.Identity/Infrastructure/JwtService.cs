using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;
using PayGuard.Identity.Application;
using PayGuard.Identity.Domain;
using PayGuard.Shared.Constants;

namespace PayGuard.Identity.Infrastructure;

public class JwtService : IJwtService
{
    private readonly IConfiguration _configuration;

    public JwtService(IConfiguration configuration)
    {
        _configuration = configuration;
    }

    public Task<(string accessToken, DateTime expiresAt)> GenerateAccessTokenAsync(ApplicationUser user, string role)
    {
        var secret = _configuration["Jwt:Secret"]!;
        var issuer = _configuration["Jwt:Issuer"]!;
        var audience = _configuration["Jwt:Audience"]!;
        var expiryMinutes = int.Parse(_configuration["Jwt:ExpiryMinutes"] ?? "60");

        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secret));
        var credentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);

        var jti = Guid.NewGuid().ToString("N");

        // Role-based scopes: map user roles to fine-grained action permissions
        var scopes = GetScopesForRole(role);
        var scopeString = string.Join(" ", scopes);

        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
            new(JwtRegisteredClaimNames.Email, user.Email!),
            new(JwtRegisteredClaimNames.Name, $"{user.FirstName} {user.LastName}"),
            new(JwtRegisteredClaimNames.Jti, jti),
            new("phone", user.PhoneNumber ?? ""),
            new("kyc_status", ((int)user.KYCStatus).ToString()),
            new("scope", scopeString),
            new(ClaimTypes.Role, role)
        };

        var expiresAt = DateTime.UtcNow.AddMinutes(expiryMinutes);

        var token = new JwtSecurityToken(
            issuer: issuer,
            audience: audience,
            claims: claims,
            expires: expiresAt,
            signingCredentials: credentials);

        return Task.FromResult((new JwtSecurityTokenHandler().WriteToken(token), expiresAt));
    }

    private static IReadOnlySet<string> GetScopesForRole(string role) => role switch
    {
        "Admin" => new HashSet<string>
        {
            Scopes.EscrowCreate,
            Scopes.EscrowFund,
            Scopes.EscrowStartDelivery,
            Scopes.EscrowConfirmDelivery,
            Scopes.EscrowRelease,
            Scopes.EscrowCancel,
            Scopes.EscrowDispute,
            Scopes.EscrowRefund,
            Scopes.EscrowAutoRelease,
            Scopes.WalletTransfer
        },
        "Seller" => new HashSet<string>
        {
            Scopes.EscrowCreate,
            Scopes.EscrowStartDelivery,
            Scopes.EscrowRelease
        },
        "Buyer" => new HashSet<string>
        {
            Scopes.EscrowCreate,
            Scopes.EscrowFund,
            Scopes.EscrowConfirmDelivery,
            Scopes.EscrowCancel,
            Scopes.EscrowDispute
        },
        _ => new HashSet<string> { Scopes.EscrowCreate }
    };

    public string GenerateRefreshToken()
    {
        var bytes = new byte[64];
        using var rng = RandomNumberGenerator.Create();
        rng.GetBytes(bytes);
        return Convert.ToBase64String(bytes);
    }

    public ClaimsPrincipal? ValidateToken(string token)
    {
        var secret = _configuration["Jwt:Secret"]!;
        var issuer = _configuration["Jwt:Issuer"]!;
        var audience = _configuration["Jwt:Audience"]!;

        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secret));

        var handler = new JwtSecurityTokenHandler();
        try
        {
            var principal = handler.ValidateToken(token, new TokenValidationParameters
            {
                ValidateIssuer = true,
                ValidateAudience = true,
                ValidateLifetime = false,
                ValidateIssuerSigningKey = true,
                ValidIssuer = issuer,
                ValidAudience = audience,
                IssuerSigningKey = key
            }, out _);

            return principal;
        }
        catch
        {
            return null;
        }
    }
}

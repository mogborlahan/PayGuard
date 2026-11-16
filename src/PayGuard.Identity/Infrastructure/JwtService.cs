using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;
using PayGuard.Identity.Application;
using PayGuard.Identity.Domain;


namespace PayGuard.Identity.Infrastructure;

public class JwtService
{
    private readonly IConfiguration _configuration;

    public JwtService(IConfiguration configuration)
    {
        _configuration = configuration;
    }

    /// <summary>
    /// Generates a JWT access token for the given user with the specified active role.
    /// The active role determines which scopes and UI are available (Buyer or Seller mode).
    /// The token always includes all the user's assigned roles; the active_role claim
    /// indicates which role the user is currently acting as.
    /// </summary>
    public virtual Task<(string accessToken, DateTime expiresAt)> GenerateAccessTokenAsync(ApplicationUser user, string activeRole)
    {
        var secret = _configuration["Jwt:Secret"]!;
        var issuer = _configuration["Jwt:Issuer"]!;
        var audience = _configuration["Jwt:Audience"]!;
        var expiryMinutes = int.Parse(_configuration["Jwt:ExpiryMinutes"] ?? "60");

        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secret));
        var credentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);

        var jti = Guid.NewGuid().ToString("N");

        // Role-based scopes: map the active role to fine-grained action permissions
        var scopes = GetScopesForRole(activeRole);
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
            new(ClaimTypes.Role, activeRole),
            new("active_role", activeRole),
            // Signals that the user's password must be rotated before admin actions
            // are permitted (enforced by AdminApi's MustChangePasswordFilter).
            new("must_change_password", user.MustChangePassword ? "1" : "0")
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
        "SuperAdmin" or "Admin" => new HashSet<string>
        {
            "escrow:create",
            "escrow:fund",
            "escrow:start-delivery",
            "escrow:confirm-delivery",
            "escrow:release",
            "escrow:cancel",
            "escrow:dispute",
            "escrow:refund",
            "escrow:auto-release",
            "wallet:transfer",
            "wallet:withdraw",
            "virtual-account:assign",
            "virtual-account:manage"
        },
        "SupportAgent" => new HashSet<string>
        {
            "escrow:create",
            "escrow:fund",
            "escrow:start-delivery",
            "escrow:confirm-delivery",
            "escrow:release",
            "escrow:cancel",
            "escrow:dispute",
            "escrow:refund",
            "wallet:transfer"
        },
        "FraudAnalyst" => new HashSet<string>
        {
            "escrow:create",
            "escrow:dispute"
        },
        "Viewer" => new HashSet<string>(),
        "Auditor" => new HashSet<string>(),
        // Back-office governance role with no escrow-write remit at all. Listed explicitly so it
        // never falls through to the catch-all below, which hands out escrow:create.
        "ConfigApprover" => new HashSet<string>(),
        "Seller" => new HashSet<string>
        {
            "escrow:create",
            "escrow:start-delivery",
            "escrow:release"
        },
        "Buyer" => new HashSet<string>
        {
            "escrow:create",
            "escrow:fund",
            "escrow:confirm-delivery",
            "escrow:cancel",
            "escrow:dispute",
            "escrow:release",
            // Buyers pay into escrow via Paystack dedicated virtual accounts (BaaS bank transfer).
            "virtual-account:assign"
        },
        _ => new HashSet<string> { "escrow:create" }
    };

    public virtual string GenerateRefreshToken()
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

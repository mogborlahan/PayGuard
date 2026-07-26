using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace PayGuard.AdminApi.Tests;

public class TestAuthHandler : AuthenticationHandler<TestAuthHandlerOptions>
{
    public const string SchemeName = "TestScheme";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    public TestAuthHandler(
        IOptionsMonitor<TestAuthHandlerOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder)
        : base(options, logger, encoder)
    {
    }

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var authHeader = Request.Headers.Authorization.ToString();

        if (string.IsNullOrEmpty(authHeader) || !authHeader.StartsWith(SchemeName, StringComparison.OrdinalIgnoreCase))
            return Task.FromResult(AuthenticateResult.NoResult());

        try
        {
            var payload = authHeader[SchemeName.Length..].Trim();
            var json = Encoding.UTF8.GetString(Convert.FromBase64String(payload));
            var data = JsonSerializer.Deserialize<TestAuthClaims>(json, JsonOptions);

            if (data is null)
                return Task.FromResult(AuthenticateResult.Fail("Invalid test auth claims"));

            var claims = new List<Claim>
            {
                new(ClaimTypes.NameIdentifier, data.UserId.ToString()),
                new(ClaimTypes.Name, data.Role?.ToLowerInvariant() ?? "test-user"),
                new(ClaimTypes.Role, data.Role ?? "Admin"),
            };

            if (data.Claims is not null)
            {
                foreach (var c in data.Claims)
                    claims.Add(new Claim(c.Type, c.Value));
            }

            var identity = new ClaimsIdentity(claims, SchemeName);
            var principal = new ClaimsPrincipal(identity);
            var ticket = new AuthenticationTicket(principal, SchemeName);

            return Task.FromResult(AuthenticateResult.Success(ticket));
        }
        catch (Exception ex)
        {
            return Task.FromResult(AuthenticateResult.Fail($"Test auth failed: {ex.Message}"));
        }
    }
}

public class TestAuthHandlerOptions : AuthenticationSchemeOptions { }

public class TestAuthClaims
{
    public Guid UserId { get; set; }
    public string? Role { get; set; }
    public List<TestAuthClaim>? Claims { get; set; }
}

public class TestAuthClaim
{
    public string Type { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
}

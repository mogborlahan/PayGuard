using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace PayGuard.Web.Tests;

/// <summary>
/// Test authentication handler that authenticates requests based on a JSON payload
/// in the Authorization header.
/// 
/// Format: "TestScheme &lt;base64-encoded JSON&gt;"
/// JSON schema: { "userId": "guid", "role": "string", "claims": [{ "type": "...", "value": "..." }] }
/// 
/// If no Authorization header is present or the scheme doesn't match, the request
/// is treated as unauthenticated (allowing [AllowAnonymous] endpoints to work).
/// </summary>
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
        // Check for Authorization header with TestScheme or Bearer
        var authHeader = Request.Headers.Authorization.ToString();
        string? payload = null;

        if (!string.IsNullOrEmpty(authHeader))
        {
            if (authHeader.StartsWith(SchemeName, StringComparison.OrdinalIgnoreCase))
            {
                // Extract the base64-encoded JSON payload from the Authorization header
                payload = authHeader[SchemeName.Length..].Trim();
            }
            else if (authHeader.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            {
                // SignalR's negotiate/transport requests send the access token as a
                // standard Bearer header (mirrors how JwtBearer receives it).
                payload = authHeader["Bearer ".Length..].Trim();
            }
        }

        if (string.IsNullOrEmpty(payload) && Request.Query.TryGetValue("access_token", out var queryToken))
        {
            // Fallback: SignalR also passes the token via the access_token query
            // parameter for WebSocket/SSE transports.
            payload = queryToken.ToString();
        }

        if (string.IsNullOrEmpty(payload))
        {
            // No test auth token — let other schemes handle it, or return no result
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        try
        {
            // Decode the base64-encoded JSON payload
            var json = Encoding.UTF8.GetString(Convert.FromBase64String(payload));
            var data = JsonSerializer.Deserialize<TestAuthClaims>(json, JsonOptions);

            if (data is null)
                return Task.FromResult(AuthenticateResult.Fail("Invalid test auth claims"));

            var claims = new List<Claim>
            {
                new(ClaimTypes.NameIdentifier, data.UserId.ToString()),
                new(ClaimTypes.Name, data.Role?.ToLowerInvariant() ?? "test-user"),
                new(ClaimTypes.Role, data.Role ?? "Buyer"),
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

/// <summary>JSON model for test authentication claims.</summary>
public class TestAuthClaims
{
    public Guid UserId { get; set; }
    public string? Role { get; set; }
    public List<TestAuthClaim>? Claims { get; set; }
}

/// <summary>A single claim for test authentication.</summary>
public class TestAuthClaim
{
    public string Type { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
}

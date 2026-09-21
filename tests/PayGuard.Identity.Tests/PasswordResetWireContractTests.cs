using System.Text.Json;
using PayGuard.Shared.DTOs;

namespace PayGuard.Identity.Tests;

/// <summary>
/// Guards the password-reset WIRE contract the clients rely on.
/// The web and mobile apps POST to /auth/reset-password with the exact body
/// <c>{ email, resetCode, newPassword }</c> (camelCase). If ResetPasswordRequest
/// ever renames a property (the old <c>code</c>-vs-<c>resetCode</c> bug that made
/// mobile reset silently fail), these tests fail loudly — the mobile client is
/// TypeScript and cannot be covered by C# compiler checks.
/// </summary>
public class PasswordResetWireContractTests
{
    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);

    [Fact]
    public void ResetPasswordRequest_SerializesToExactWireShape()
    {
        var dto = new ResetPasswordRequest("user@example.com", "CfDJ8-abc123-reset-token", "NewPass1234!ab");

        var json = JsonSerializer.Serialize(dto, WebJson);

        Assert.Contains("\"email\":", json);
        Assert.Contains("\"resetCode\":", json);
        Assert.Contains("\"newPassword\":", json);
        // The legacy key that silently 400'd mobile reset must never come back.
        Assert.DoesNotContain("\"code\":", json);
    }

    [Fact]
    public void ResetPasswordRequest_BindsCamelCaseWireBody()
    {
        // Round-trip: what the clients send must deserialize into the DTO.
        const string body = """{"email":"user@example.com","resetCode":"CfDJ8-token","newPassword":"NewPass1234!ab"}""";

        var dto = JsonSerializer.Deserialize<ResetPasswordRequest>(body, WebJson);

        Assert.NotNull(dto);
        Assert.Equal("user@example.com", dto!.Email);
        Assert.Equal("CfDJ8-token", dto.ResetCode);
        Assert.Equal("NewPass1234!ab", dto.NewPassword);
    }

    [Fact]
    public void ForgotPasswordRequest_SerializesToEmailOnly()
    {
        var dto = new ForgotPasswordRequest("user@example.com");

        var json = JsonSerializer.Serialize(dto, WebJson);

        Assert.Equal("""{"email":"user@example.com"}""", json);
    }
}

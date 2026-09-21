using System.Text.Json;
using PayGuard.Shared.DTOs;

namespace PayGuard.Identity.Tests;

/// <summary>
/// Guards the REGISTRATION wire contract the mobile and web clients rely on.
/// The TypeScript clients POST camelCase bodies to /auth/register, /auth/set-email,
/// /auth/verify-email, /auth/set-phone, /auth/verify-phone and /auth/setup-credentials.
/// If any request DTO renames a property, the clients fail silently with 400s —
/// these tests fail loudly instead. (The historical precedent: the reset DTO's
/// <c>code</c>-vs-<c>resetCode</c> rename silently broke mobile reset.)
/// </summary>
public class RegistrationWireContractTests
{
    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);

    // ── register ────────────────────────────────────────────────────────

    [Fact]
    public void RegisterRequest_SerializesToExactWireShape()
    {
        var dto = new RegisterRequest("91234567891", "device-1", true, "v1.0");

        var json = JsonSerializer.Serialize(dto, WebJson);

        Assert.Contains("\"nin\":\"91234567891\"", json);
        Assert.Contains("\"deviceId\":\"device-1\"", json);
        Assert.Contains("\"consentToNinVerification\":true", json);
        Assert.Contains("\"contractVersion\":\"v1.0\"", json);
    }

    [Fact]
    public void RegisterRequest_BindsCamelCaseWireBody()
    {
        // Exactly what the mobile client sends (RegisterStep1Request).
        const string body = """{"nin":"91234567891","deviceId":"device-1","consentToNinVerification":true,"contractVersion":"v1.0"}""";

        var dto = JsonSerializer.Deserialize<RegisterRequest>(body, WebJson);

        Assert.NotNull(dto);
        Assert.Equal("91234567891", dto!.Nin);
        Assert.Equal("device-1", dto.DeviceId);
        Assert.True(dto.ConsentToNinVerification);
        Assert.Equal("v1.0", dto.ContractVersion);
    }

    // ── set-email ───────────────────────────────────────────────────────

    [Fact]
    public void SetEmailRequest_SerializesToRegistrationTokenAndEmail()
    {
        var dto = new SetEmailRequest("tok-abc", "user@example.com");

        var json = JsonSerializer.Serialize(dto, WebJson);

        Assert.Contains("\"registrationToken\":\"tok-abc\"", json);
        Assert.Contains("\"email\":\"user@example.com\"", json);
    }

    [Fact]
    public void SetEmailRequest_BindsCamelCaseWireBody()
    {
        const string body = """{"registrationToken":"tok-abc","email":"user@example.com"}""";

        var dto = JsonSerializer.Deserialize<SetEmailRequest>(body, WebJson);

        Assert.NotNull(dto);
        Assert.Equal("tok-abc", dto!.RegistrationToken);
        Assert.Equal("user@example.com", dto.Email);
    }

    // ── verify-email ────────────────────────────────────────────────────

    [Fact]
    public void VerifyEmailRequest_SerializesToEmailAndOtp()
    {
        var dto = new VerifyEmailRequest("user@example.com", "123456");

        var json = JsonSerializer.Serialize(dto, WebJson);

        Assert.Contains("\"email\":\"user@example.com\"", json);
        Assert.Contains("\"otp\":\"123456\"", json);
    }

    [Fact]
    public void VerifyEmailRequest_BindsCamelCaseWireBody()
    {
        const string body = """{"email":"user@example.com","otp":"123456"}""";

        var dto = JsonSerializer.Deserialize<VerifyEmailRequest>(body, WebJson);

        Assert.NotNull(dto);
        Assert.Equal("user@example.com", dto!.Email);
        Assert.Equal("123456", dto.Otp);
    }

    // ── set-phone ───────────────────────────────────────────────────────

    [Fact]
    public void SetPhoneRequest_SerializesToRegistrationTokenAndPhone()
    {
        var dto = new SetPhoneRequest("tok-abc", "+2348012345678");

        var json = JsonSerializer.Serialize(dto, WebJson);

        Assert.Contains("\"registrationToken\":\"tok-abc\"", json);
        Assert.Contains("\"phone\":", json);
        // The `+` is escaped (\u002B) by the default JSON encoder; the wire
        // contract is the key + a round-trip, not the raw encoding.
        var rt = JsonSerializer.Deserialize<SetPhoneRequest>(json, WebJson);
        Assert.Equal("+2348012345678", rt!.Phone);
    }

    [Fact]
    public void SetPhoneRequest_BindsCamelCaseWireBody()
    {
        const string body = """{"registrationToken":"tok-abc","phone":"+2348012345678"}""";

        var dto = JsonSerializer.Deserialize<SetPhoneRequest>(body, WebJson);

        Assert.NotNull(dto);
        Assert.Equal("tok-abc", dto!.RegistrationToken);
        Assert.Equal("+2348012345678", dto.Phone);
    }

    // ── verify-phone ────────────────────────────────────────────────────

    [Fact]
    public void VerifyPhoneRequest_SerializesToPhoneAndOtp()
    {
        var dto = new VerifyPhoneRequest("+2348012345678", "123456");

        var json = JsonSerializer.Serialize(dto, WebJson);

        Assert.Contains("\"phone\":", json);
        Assert.Contains("\"otp\":\"123456\"", json);
        var rt = JsonSerializer.Deserialize<VerifyPhoneRequest>(json, WebJson);
        Assert.Equal("+2348012345678", rt!.Phone);
    }

    [Fact]
    public void VerifyPhoneRequest_BindsCamelCaseWireBody()
    {
        const string body = """{"phone":"+2348012345678","otp":"123456"}""";

        var dto = JsonSerializer.Deserialize<VerifyPhoneRequest>(body, WebJson);

        Assert.NotNull(dto);
        Assert.Equal("+2348012345678", dto!.Phone);
        Assert.Equal("123456", dto.Otp);
    }

    // ── setup-credentials ───────────────────────────────────────────────

    [Fact]
    public void SetupCredentialsRequest_SerializesAllThreeWireKeys()
    {
        var dto = new SetupCredentialsRequest("tok-abc", "NewPass1234!ab", "johndoe");

        var json = JsonSerializer.Serialize(dto, WebJson);

        Assert.Contains("\"registrationToken\":\"tok-abc\"", json);
        Assert.Contains("\"password\":\"NewPass1234!ab\"", json);
        Assert.Contains("\"username\":\"johndoe\"", json);
    }

    [Fact]
    public void SetupCredentialsRequest_BindsCamelCaseWireBody()
    {
        // The mobile client sends username BEFORE password; JSON binding is by
        // name so declaration order on the C# record must never leak into the contract.
        const string body = """{"registrationToken":"tok-abc","username":"johndoe","password":"NewPass1234!ab"}""";

        var dto = JsonSerializer.Deserialize<SetupCredentialsRequest>(body, WebJson);

        Assert.NotNull(dto);
        Assert.Equal("tok-abc", dto!.RegistrationToken);
        Assert.Equal("johndoe", dto.Username);
        Assert.Equal("NewPass1234!ab", dto.Password);
    }
}

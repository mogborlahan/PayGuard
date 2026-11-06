using System.ComponentModel.DataAnnotations;
using System.Reflection;
using PayGuard.Shared.DTOs;

namespace PayGuard.Shared.Tests;

/// <summary>
/// The request DTOs are the first gate a client hits and they must agree with the policy behind
/// them. They did not: every password field allowed 8 characters while Identity requires 12, so
/// an 8-character password passed client-side validation and came back as a server error after
/// the user had typed it twice. DeviceId had no constraint at all, so markup was persisted.
///
/// Note on how these are asserted: the DTOs are records, so the data-annotation attributes sit on
/// the <em>constructor parameters</em> rather than the generated properties — which is why
/// <c>Validator.TryValidateObject</c> (a property walker) sees none of them here, and why these
/// tests read the parameters directly. ASP.NET Core binds these types through their constructor
/// and validates those attributes; the live API does report them, e.g. a NIN-less registration
/// answers {"Nin":["The Nin field is required."],"ContractVersion":["You must accept the
/// Acceptance and Usage Contract"]}.
/// </summary>
public class AuthRequestValidationTests
{
    private static ParameterInfo Parameter(Type type, string name)
    {
        var parameter = type.GetConstructors().Single().GetParameters().FirstOrDefault(p => p.Name == name);
        Assert.NotNull(parameter);
        return parameter!;
    }

    private static T Attribute<T>(Type type, string parameterName) where T : Attribute
    {
        var attribute = Parameter(type, parameterName).GetCustomAttribute<T>();
        Assert.NotNull(attribute);
        return attribute!;
    }

    // ── Password policy ─────────────────────────────────────────────────────

    [Theory]
    [InlineData(typeof(SetupCredentialsRequest), "Password")]
    [InlineData(typeof(ResetPasswordRequest), "NewPassword")]
    [InlineData(typeof(ChangePasswordRequest), "NewPassword")]
    public void PasswordFields_RequireTwelveCharacters(Type type, string parameterName)
    {
        var length = Attribute<StringLengthAttribute>(type, parameterName);

        Assert.Equal(12, length.MinimumLength);
        Assert.Equal(128, length.MaximumLength);
    }

    [Theory]
    [InlineData("Test@123")]     // 8 — the old, too-short minimum
    [InlineData("Test@1234")]    // 9 — meets complexity, still under the policy length
    [InlineData("short")]
    public void SetupCredentials_RejectsPasswordUnderThePolicyLength(string password)
    {
        var length = Attribute<StringLengthAttribute>(typeof(SetupCredentialsRequest), "Password");

        Assert.False(length.IsValid(password), $"'{password}' should not validate");
    }

    [Fact]
    public void SetupCredentials_AcceptsAPasswordAtThePolicyLength()
    {
        var length = Attribute<StringLengthAttribute>(typeof(SetupCredentialsRequest), "Password");
        var complexity = Attribute<RegularExpressionAttribute>(typeof(SetupCredentialsRequest), "Password");

        Assert.True(length.IsValid("PayGuard2024!"));
        Assert.True(complexity.IsValid("PayGuard2024!"));
    }

    [Fact]
    public void SetupCredentials_RejectsAPasswordWithNoSpecialCharacter()
    {
        var complexity = Attribute<RegularExpressionAttribute>(typeof(SetupCredentialsRequest), "Password");

        Assert.False(complexity.IsValid("TestPassword12"));
    }

    // ── DeviceId: the one free-text value the registration step persists ─────

    [Theory]
    [InlineData("<script>alert(1)</script>")]
    [InlineData("d_abc'; DROP TABLE users; --")]
    [InlineData("device id with spaces")]
    [InlineData("")]
    public void DeviceId_IsRejectedWhenMalformed(string deviceId)
    {
        var charset = Attribute<RegularExpressionAttribute>(typeof(RegisterRequest), "DeviceId");
        var length = Attribute<StringLengthAttribute>(typeof(RegisterRequest), "DeviceId");

        Assert.False(charset.IsValid(deviceId) && length.IsValid(deviceId), $"'{deviceId}' should not validate");
    }

    [Theory]
    [InlineData("d_lx8f2k_a9b3c1d2")]           // the mobile client's format
    [InlineData("dev_ms6lfuo9_fctsvc")]         // historical / CI formats
    [InlineData("qa-mobile-e2e-device")]
    [InlineData("smoke-device-1790017689")]
    public void DeviceId_AcceptsRealDeviceIdFormats(string deviceId)
    {
        var charset = Attribute<RegularExpressionAttribute>(typeof(RegisterRequest), "DeviceId");
        var length = Attribute<StringLengthAttribute>(typeof(RegisterRequest), "DeviceId");

        Assert.True(charset.IsValid(deviceId), $"'{deviceId}' should pass the charset rule");
        Assert.True(length.IsValid(deviceId), $"'{deviceId}' should pass the length rule");
    }

    [Fact]
    public void DeviceId_StaysOptional()
    {
        // The web client sends none; null must not trip either rule.
        var charset = Attribute<RegularExpressionAttribute>(typeof(RegisterRequest), "DeviceId");
        var length = Attribute<StringLengthAttribute>(typeof(RegisterRequest), "DeviceId");

        Assert.True(charset.IsValid(null));
        Assert.True(length.IsValid(null));
    }

    // ── Consent and the contract version ────────────────────────────────────

    [Fact]
    public void ContractVersion_IsRequired()
    {
        var required = Attribute<RequiredAttribute>(typeof(RegisterRequest), "ContractVersion");

        Assert.False(required.IsValid(null));
        Assert.True(required.IsValid("v1.0"));
    }

    [Fact]
    public void Nin_MustBeElevenDigits()
    {
        var pattern = Attribute<RegularExpressionAttribute>(typeof(RegisterRequest), "Nin");

        Assert.True(pattern.IsValid("12345678921"));
        Assert.False(pattern.IsValid("1234567892"));
        Assert.False(pattern.IsValid("1234567892a"));
    }
}

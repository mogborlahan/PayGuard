using System.ComponentModel.DataAnnotations;
using PayGuard.Shared.Validation;

namespace PayGuard.Web.Tests;

public class NotEmptyGuidAttributeTests
{
    private static ValidationResult? Validate(object? value, string? displayName = null)
    {
        var attribute = new NotEmptyGuidAttribute();
        var context = new ValidationContext(new object()) { DisplayName = displayName ?? "TestProperty" };
        return attribute.GetValidationResult(value, context);
    }

    // ── Guid.Empty ───────────────────────────────────────────────────────

    [Fact]
    public void IsValid_WhenValueIsGuidEmpty_ReturnsError()
    {
        var result = Validate(Guid.Empty);
        Assert.NotNull(result);
        Assert.NotEmpty(result!.ErrorMessage!);
    }

    // ── Valid Guids ──────────────────────────────────────────────────────

    [Fact]
    public void IsValid_WhenValueIsNewGuid_ReturnsSuccess()
    {
        var result = Validate(Guid.NewGuid());
        Assert.Equal(ValidationResult.Success, result);
    }

    [Fact]
    public void IsValid_WhenValueIsNonEmptyGuid_ReturnsSuccess()
    {
        var result = Validate(new Guid("12345678-1234-1234-1234-123456789abc"));
        Assert.Equal(ValidationResult.Success, result);
    }

    // ── Null / Non-Guid ──────────────────────────────────────────────────

    [Fact]
    public void IsValid_WhenValueIsNull_ReturnsSuccess()
    {
        var result = Validate(null);
        Assert.Equal(ValidationResult.Success, result);
    }

    [Fact]
    public void IsValid_WhenValueIsNonGuidType_ReturnsSuccess()
    {
        var result = Validate("not-a-guid");
        Assert.Equal(ValidationResult.Success, result);
    }

    // ── Error Message ────────────────────────────────────────────────────

    [Fact]
    public void IsValid_UsesDefaultErrorMessage()
    {
        var result = Validate(Guid.Empty, "UserId");
        Assert.NotNull(result);
        Assert.Contains("UserId", result!.ErrorMessage, StringComparison.Ordinal);
        Assert.Contains("must not be empty", result.ErrorMessage, StringComparison.Ordinal);
    }

    [Fact]
    public void IsValid_UsesCustomErrorMessage_WhenSet()
    {
        var attribute = new NotEmptyGuidAttribute { ErrorMessage = "Custom error: {0}" };
        var context = new ValidationContext(new object()) { DisplayName = "Foo" };
        var result = attribute.GetValidationResult(Guid.Empty, context);

        Assert.NotNull(result);
        Assert.Equal("Custom error: Foo", result!.ErrorMessage);
    }

    // ── Multiple Calls ───────────────────────────────────────────────────

    [Fact]
    public void IsValid_CanBeCalledRepeatedly()
    {
        var attr = new NotEmptyGuidAttribute();

        Assert.Equal(ValidationResult.Success, attr.GetValidationResult(Guid.NewGuid(), new ValidationContext(new object())));
        Assert.NotNull(attr.GetValidationResult(Guid.Empty, new ValidationContext(new object())));
        Assert.Equal(ValidationResult.Success, attr.GetValidationResult(Guid.NewGuid(), new ValidationContext(new object())));
    }
}

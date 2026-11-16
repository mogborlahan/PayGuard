using PayGuard.Shared.DTOs;

namespace PayGuard.Shared.Tests;

public class ErrorResponseFormattingTests
{
    [Fact]
    public void RawMessage_IsFormattedWithClearReasonAndGuidanceWithoutRoboticLabels()
    {
        var formatted = new ErrorResponse("Transaction not found", 404).AsUserFacing();

        Assert.DoesNotContain("What happened:", formatted.Error);
        Assert.DoesNotContain("Why it happened:", formatted.Error);
        Assert.DoesNotContain("Action:", formatted.Error);
        Assert.Contains("Transaction not found.", formatted.Error);
        Assert.Contains("try again", formatted.Error, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(404, formatted.StatusCode);
    }

    [Fact]
    public void LegacyWhatWhyActionMessage_IsNormalizedIntoNaturalProse()
    {
        const string message = "What happened: Sign-in failed\nWhy it happened: Wrong password\nAction: Try again";

        var formatted = new ErrorResponse(message, 401).AsUserFacing();

        Assert.Equal("Wrong password. Try again.", formatted.Error);
    }

    [Fact]
    public void MessageAlreadyContainingGuidance_IsNotDuplicated()
    {
        const string message = "Registration is temporarily unavailable. Please try again later.";

        var formatted = new ErrorResponse(message, 400).AsUserFacing();

        Assert.Equal(message, formatted.Error);
    }

    [Theory]
    [InlineData(401)]
    [InlineData(403)]
    [InlineData(404)]
    [InlineData(409)]
    [InlineData(429)]
    [InlineData(500)]
    public void EachStatusCode_GetsAnActionableMessage(int statusCode)
    {
        var formatted = new ErrorResponse("original reason", statusCode).AsUserFacing();

        Assert.Contains("original reason.", formatted.Error);
        Assert.DoesNotContain("What happened:", formatted.Error);
        Assert.True(formatted.Error.Length > "original reason.".Length);
    }
}

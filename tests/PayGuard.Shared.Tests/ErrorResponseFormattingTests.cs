using PayGuard.Shared.DTOs;

namespace PayGuard.Shared.Tests;

public class ErrorResponseFormattingTests
{
    [Fact]
    public void RawMessage_IsWrappedWithWhatWhyAction()
    {
        var formatted = new ErrorResponse("Transaction not found", 404).AsUserFacing();

        Assert.StartsWith(ErrorResponse.UserFacingPrefix, formatted.Error);
        Assert.Contains("Why it happened: Transaction not found", formatted.Error);
        Assert.Contains("Action:", formatted.Error);
        Assert.Equal(404, formatted.StatusCode);
    }

    [Fact]
    public void AlreadyFormattedMessage_IsLeftUnchanged()
    {
        const string message = "What happened: Sign-in failed\nWhy it happened: Wrong password\nAction: Try again";

        var formatted = new ErrorResponse(message, 401).AsUserFacing();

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

        Assert.Contains("Why it happened: original reason", formatted.Error);
        Assert.Contains("Action:", formatted.Error);
    }
}

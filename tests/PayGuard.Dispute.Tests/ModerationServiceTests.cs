using PayGuard.Dispute.Infrastructure;

namespace PayGuard.Dispute.Tests;

/// <summary>
/// Tests for ModerationService (§8): auto-detects off-platform contact and
/// flags dispute messages for compliance review.
/// </summary>
public class ModerationServiceTests
{
    private readonly ModerationService _service = new();

    // ── Clean messages (no flags) ─────────────────────────────────────

    [Theory]
    [InlineData("The item arrived damaged")]
    [InlineData("I would like a refund please")]
    [InlineData("Can you send me a replacement?")]
    [InlineData("Thanks for your help!")]
    public void Moderate_CleanMessage_ReturnsNotFlagged(string message)
    {
        var result = _service.Moderate(message);
        Assert.False(result.Flagged);
        Assert.Null(result.Reason);
    }

    [Fact]
    public void Moderate_EmptyMessage_ReturnsNotFlagged()
    {
        var result = _service.Moderate("");
        Assert.False(result.Flagged);
    }

    [Fact]
    public void Moderate_NullMessage_ReturnsNotFlagged()
    {
        var result = _service.Moderate(null!);
        Assert.False(result.Flagged);
    }

    // ── Phone number detection ────────────────────────────────────────

    [Theory]
    [InlineData("My number is +234 801 234 5678")]
    [InlineData("Call me at (800) 555-1234")]
    [InlineData("Text me at 555-123-4567")]
    public void Moderate_PhoneNumber_FlagsOffPlatformContact(string message)
    {
        var result = _service.Moderate(message);
        Assert.True(result.Flagged);
        Assert.Contains("PHONE", result.Reason);
    }

    // ── Email detection ───────────────────────────────────────────────

    [Theory]
    [InlineData("Email me at user@example.com")]
    [InlineData("Send details to john.doe@company.co.uk")]
    public void Moderate_EmailAddress_FlagsOffPlatformContact(string message)
    {
        var result = _service.Moderate(message);
        Assert.True(result.Flagged);
        Assert.Contains("EMAIL", result.Reason);
    }

    // ── URL detection ─────────────────────────────────────────────────

    [Theory]
    [InlineData("Check https://example.com for details")]
    [InlineData("Visit www.mysite.com for more info")]
    public void Moderate_Url_FlagsOffPlatformContact(string message)
    {
        var result = _service.Moderate(message);
        Assert.True(result.Flagged);
        Assert.Contains("URL", result.Reason);
    }

    // ── Phrase detection ──────────────────────────────────────────────

    [Theory]
    [InlineData("Call me when you can")]
    [InlineData("WhatsApp me the tracking number")]
    [InlineData("DM me your address")]
    [InlineData("My number is 08012345678")]
    public void Moderate_OffPlatformPhrase_FlagsOffPlatformContact(string message)
    {
        var result = _service.Moderate(message);
        Assert.True(result.Flagged);
        Assert.Contains("POSSIBLE_OFF_PLATFORM_CONTACT", result.Reason);
    }

    // ── Multiple flags ────────────────────────────────────────────────

    [Fact]
    public void Moderate_MultipleOffPlatformIndicators_FlagsAll()
    {
        var result = _service.Moderate("Call me at +234 801 234 5678 or email user@test.com");
        Assert.True(result.Flagged);
        Assert.Contains("PHONE", result.Reason);
        Assert.Contains("EMAIL", result.Reason);
    }

    // ── Case insensitivity ────────────────────────────────────────────

    [Fact]
    public void Moderate_CaseInsensitive_FlagsPhrase()
    {
        var result = _service.Moderate("CALL ME when you get a chance");
        Assert.True(result.Flagged);
        Assert.Contains("PHRASE", result.Reason);
    }
}

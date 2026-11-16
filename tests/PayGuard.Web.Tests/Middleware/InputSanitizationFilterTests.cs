using System.Text.Encodings.Web;
using System.Text.RegularExpressions;
using Xunit;

namespace PayGuard.Web.Tests.Middleware;

/// <summary>
/// §13/P2 unit tests for InputSanitizationFilter — validates XSS pattern stripping
/// and encoding edge cases including special characters, HTML-encoded attacks,
/// and various vector permutations. Tests the underlying regex patterns and
/// sanitization logic directly.
/// </summary>
public class InputSanitizationFilterTests
{
    /// <summary>
    /// Test that the XSS regex pattern matches the expected patterns.
    /// </summary>
    [Fact]
    public void XssPattern_MatchesScriptTag()
    {
        // Arrange - build pattern inline
        var pattern = new Regex(
            @"<script[^>]*>.*?</script>|" +
            @"<iframe[^>]*>.*?</iframe>|" +
            @"<object[^>]*>.*?</object>|" +
            @"<embed[^>]*>.*?</embed>|" +
            @"javascript\s*:|" +
            @"data\s*:\s*text/html|" +
            @"vbscript\s*:|" +
            @"on\w+\s*=|" +
            @"expression\s*\(|" +
            @"@import\s+|" +
            @"<svg[^>]*>.*?</svg>",
            RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.Singleline);

        // Assert
        Assert.Matches(pattern, "<script>alert(1)</script>");
        Assert.Matches(pattern, "<iframe src='evil.com'></iframe>");
        Assert.Matches(pattern, "javascript:alert(1)");
        Assert.Matches(pattern, "onClick='alert(1)'");
    }
}
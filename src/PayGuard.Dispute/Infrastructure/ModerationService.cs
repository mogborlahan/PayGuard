namespace PayGuard.Dispute.Infrastructure;

/// <summary>
/// Result of content moderation on a dispute message.
/// </summary>
public record ModerationResult(
    bool Flagged,
    string? Reason);

/// <summary>
/// Auto-detects off-platform contact attempts and prohibited content in dispute messages (spec §8).
/// Messages flagged by moderation are stored with Flagged=true and FlaggedReason for compliance review.
///
/// Detection covers:
///   - Phone numbers (international and local formats)
///   - Email addresses
///   - URLs (links to external sites)
///   - Common off-platform contact phrases
///
/// This is a best-effort heuristic — it does NOT block message delivery, only flags for review.
/// </summary>
public interface IModerationService
{
    ModerationResult Moderate(string content);
}

/// <summary>
/// Pattern-based content moderation for dispute messages (spec §8).
/// </summary>
public sealed class ModerationService : IModerationService
{
    // Phone patterns: +XX XXX XXX XXXX, (XXX) XXX-XXXX, XXX-XXX-XXXX, etc.
    private static readonly string[] PhonePatterns =
    [
        @"\+?\d{1,4}[\s\-]?\(?\d{1,4}\)?[\s\-]?\d{1,4}[\s\-]?\d{1,4}[\s\-]?\d{0,4}",
        @"\(\d{3}\)\s*\d{3}[\s\-]?\d{4}",
        @"\d{3}[\s\-]\d{3}[\s\-]\d{4}"
    ];

    // Email pattern
    private static readonly string EmailPattern = @"[a-zA-Z0-9._%+\-]+@[a-zA-Z0-9.\-]+\.[a-zA-Z]{2,}";

    // URL pattern
    private static readonly string UrlPattern = @"https?://[^\s]+|www\.[^\s]+";

    // Off-platform contact phrases (case-insensitive)
    private static readonly string[] ContactPhrases =
    [
        "call me",
        "text me",
        "whatsapp",
        "what's app",
        "wechat",
        "telegram",
        "signal me",
        "dm me",
        "direct message",
        "my number is",
        "my phone",
        "my email",
        "reach me at",
        "contact me at",
        "message me on"
    ];

    public ModerationResult Moderate(string content)
    {
        if (string.IsNullOrWhiteSpace(content))
            return new ModerationResult(false, null);

        var reasons = new List<string>();
        var lower = content.ToLowerInvariant();

        // Check for phone numbers
        foreach (var pattern in PhonePatterns)
        {
            if (System.Text.RegularExpressions.Regex.IsMatch(content, pattern))
            {
                reasons.Add("POSSIBLE_OFF_PLATFORM_CONTACT:PHONE");
                break;
            }
        }

        // Check for email addresses
        if (System.Text.RegularExpressions.Regex.IsMatch(content, EmailPattern))
            reasons.Add("POSSIBLE_OFF_PLATFORM_CONTACT:EMAIL");

        // Check for URLs
        if (System.Text.RegularExpressions.Regex.IsMatch(content, UrlPattern))
            reasons.Add("POSSIBLE_OFF_PLATFORM_CONTACT:URL");

        // Check for off-platform contact phrases
        foreach (var phrase in ContactPhrases)
        {
            if (lower.Contains(phrase))
            {
                reasons.Add("POSSIBLE_OFF_PLATFORM_CONTACT:PHRASE");
                break;
            }
        }

        if (reasons.Count == 0)
            return new ModerationResult(false, null);

        return new ModerationResult(true, string.Join(",", reasons.Distinct()));
    }
}

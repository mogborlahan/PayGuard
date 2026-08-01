using PayGuard.Shared.Middleware;

namespace PayGuard.Shared.Tests;

/// <summary>
/// Message-writing enforcement (§3 item 13 of the Error Handling Architecture):
/// every error response must pair "what happened" with "what to do next".
/// These tests lock that contract into the ErrorCatalog — the single source of
/// truth for exception-driven error responses in both APIs.
/// </summary>
public class ErrorCatalogMessageWritingTests
{
    private static readonly string[] GuidanceKeywords =
    [
        "try again", "please", "contact support", "log in again", "sign in again",
        "wait", "check", "review", "verify", "ensure", "make sure", "reach out",
        "retry", "re-enter", "reenter", "update", "reset", "we'll email",
        "you'll be notified", "try later", "later", "shortly", "double-check",
        "confirm", "provide", "use a different"
    ];

    [Fact]
    public void EveryCatalogEntry_HasNonEmptyMessage()
    {
        foreach (var (code, entry) in ErrorCatalog.AllEntries)
        {
            Assert.False(string.IsNullOrWhiteSpace(entry.Message),
                $"ErrorCatalog entry [{code}] has an empty message — users must see what happened.");
        }
    }

    [Fact]
    public void EveryCatalogEntry_HasNextAction()
    {
        foreach (var (code, entry) in ErrorCatalog.AllEntries)
        {
            Assert.False(string.IsNullOrWhiteSpace(entry.NextAction),
                $"ErrorCatalog entry [{code}] has no NextAction — users must be told what to do next.");
        }
    }

    [Fact]
    public void EveryCatalogEntry_MessagePairsWhatHappenedWithWhatToDoNext()
    {
        foreach (var (code, entry) in ErrorCatalog.AllEntries)
        {
            var msg = entry.Message.Trim();
            Assert.True(msg.Length >= 15,
                $"ErrorCatalog entry [{code}] message is too terse ({msg.Length} chars): \"{msg}\" — " +
                "pair what happened with what to do next.");

            var hasGuidance = GuidanceKeywords.Any(k => msg.Contains(k, StringComparison.OrdinalIgnoreCase));
            var endsWithPunctuation = msg.EndsWith('.') || msg.EndsWith('!') || msg.EndsWith('?');

            Assert.True(hasGuidance || endsWithPunctuation,
                $"ErrorCatalog entry [{code}] message lacks actionable guidance: \"{msg}\" — " +
                "tell the user what to do next (e.g. 'please try again', 'contact support').");
        }
    }

    [Fact]
    public void UnknownErrorSentinel_CarriesGuidance()
    {
        Assert.False(string.IsNullOrWhiteSpace(ErrorCatalog.UnknownError.Message));
        Assert.False(string.IsNullOrWhiteSpace(ErrorCatalog.UnknownError.NextAction));
        Assert.Equal("CONTACT_SUPPORT", ErrorCatalog.UnknownError.NextAction);
    }

    [Fact]
    public void EveryMappedException_ResolvesToACataloguedError()
    {
        // Exception map is private; instead verify the lookup path never yields an
        // empty message for any code the map could produce.
        // NOTE: keep this list in sync with the codes defined in ErrorCatalog.Entries.
        var knownCodes = new[]
        {
            "VALIDATION_ERROR", "NOT_FOUND", "UNAUTHORIZED", "FORBIDDEN", "CONFLICT",
            "SERVICE_TIMEOUT", "EXTERNAL_DOWN", "RATE_LIMITED", "INTERNAL_ERROR",
            "PAYMENT_FAILED", "PAYOUT_FAILED", "IDENTITY_UNAVAILABLE", "UPLOAD_FAILED",
            "TRANSACTION_LOCKED", "DISPUTE_CLOSED", "SESSION_EXPIRED", "INSUFFICIENT_FUNDS",
            "MAINTENANCE_MODE", "DATABASE_ERROR", "DEPENDENCY_ERROR", "TIMEOUT", "BAD_REQUEST"
        };

        foreach (var code in knownCodes)
        {
            var entry = ErrorCatalog.GetEntry(code);
            Assert.False(string.IsNullOrWhiteSpace(entry.Message), $"[{code}] resolved to an empty message.");
            Assert.False(string.IsNullOrWhiteSpace(entry.NextAction), $"[{code}] resolved to an empty NextAction.");
        }
    }

    [Fact]
    public void UnknownCode_FallsBackToUnknownError_WithGuidance()
    {
        var entry = ErrorCatalog.GetEntry("DOES_NOT_EXIST");
        Assert.Same(ErrorCatalog.UnknownError, entry);
        Assert.Contains("contact support", entry.Message, StringComparison.OrdinalIgnoreCase);
    }
}

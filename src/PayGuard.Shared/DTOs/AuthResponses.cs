namespace PayGuard.Shared.DTOs;

public record AuthResponse(
    string AccessToken,
    string RefreshToken,
    DateTime ExpiresAt,
    Guid UserId,
    string Email,
    string FirstName,
    string LastName,
    IReadOnlyList<string> Roles,
    string? Username = null,
    string? DeviceId = null,
    bool MustChangePassword = false)
{
    /// <summary>The user's active role ("Buyer" or "Seller") from the JWT active_role claim.</summary>
    public string ActiveRole { get; init; } = Roles.FirstOrDefault() ?? "Buyer";
};

public record ErrorResponse(string Error, int StatusCode)
{
    private static readonly string[] GuidanceHints =
    [
        "try again", "please", "contact support", "sign in", "log in",
        "wait", "check", "review", "verify", "refresh", "correct", "enter", "retry"
    ];

    public ErrorResponse AsUserFacing()
    {
        var trimmed = StripLegacyLabels(Error).Trim();
        if (string.IsNullOrEmpty(trimmed))
            trimmed = DefaultSummary(StatusCode);

        var hasGuidance = GuidanceHints.Any(h =>
            trimmed.Contains(h, StringComparison.OrdinalIgnoreCase));

        if (hasGuidance)
            return this with { Error = EnsureSentence(trimmed) };

        var action = StatusCode switch
        {
            400 => "Please check the details and try again.",
            401 => "Please sign in again and retry.",
            403 => "Sign in with an account that has access, or contact support.",
            404 => "Please check the details and try again.",
            409 => "Refresh and review the latest state, then try again.",
            422 => "Please correct the highlighted fields and try again.",
            429 => "Please wait a moment and try again.",
            >= 500 => "Please try again shortly, or contact support if the issue persists.",
            _ => "Please review the details and try again.",
        };

        return this with
        {
            Error = $"{EnsureSentence(trimmed)} {action}"
        };
    }

    private static string DefaultSummary(int statusCode) => statusCode switch
    {
        401 => "Your sign-in could not be verified.",
        403 => "You don't have permission to perform this action.",
        404 => "The requested item could not be found.",
        409 => "That action conflicts with the current state.",
        422 => "Some of the submitted details are invalid.",
        429 => "Too many requests were sent.",
        >= 500 => "Something went wrong on our side.",
        _ => "The request could not be completed.",
    };

    private static string EnsureSentence(string text) =>
        text.EndsWith('.') || text.EndsWith('!') || text.EndsWith('?') ? text : $"{text}.";

    private static string StripLegacyLabels(string raw)
    {
        if (!raw.Contains("What happened:", StringComparison.OrdinalIgnoreCase))
            return raw;

        var lines = raw.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        string? what = null, why = null, action = null;
        foreach (var line in lines)
        {
            if (line.StartsWith("What happened:", StringComparison.OrdinalIgnoreCase))
                what = line["What happened:".Length..].Trim();
            else if (line.StartsWith("Why it happened:", StringComparison.OrdinalIgnoreCase))
                why = line["Why it happened:".Length..].Trim();
            else if (line.StartsWith("Action:", StringComparison.OrdinalIgnoreCase))
                action = line["Action:".Length..].Trim();
        }

        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(why))
            parts.Add(EnsureSentence(why));
        else if (!string.IsNullOrWhiteSpace(what))
            parts.Add(EnsureSentence(what));

        if (!string.IsNullOrWhiteSpace(action))
            parts.Add(EnsureSentence(action));

        return parts.Count > 0 ? string.Join(" ", parts) : raw;
    }
}

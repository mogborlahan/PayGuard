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
    public const string UserFacingPrefix = "What happened:";

    public ErrorResponse AsUserFacing()
    {
        if (Error.StartsWith(UserFacingPrefix, StringComparison.OrdinalIgnoreCase))
            return this;

        var (what, action) = StatusCode switch
        {
            400 => ("The request could not be completed.", "Check the details and try again."),
            401 => ("Your sign-in could not be verified.", "Sign in again and retry."),
            403 => ("You don't have permission to do that.", "Sign in with an account that has access, or contact support."),
            404 => ("The requested item could not be found.", "Check the details and try again."),
            409 => ("That action conflicts with the current state.", "Refresh the page, review the latest state, and try again."),
            422 => ("Some of the details are invalid.", "Correct the highlighted fields and try again."),
            429 => ("Too many requests were sent.", "Wait a moment and try again."),
            >= 500 => ("Something went wrong on our side.", "Try again shortly; contact support if it keeps happening."),
            _ => ("The request could not be completed.", "Review the details and try again."),
        };

        return this with
        {
            Error = $"What happened: {what}\nWhy it happened: {Error.Trim()}\nAction: {action}"
        };
    }
}

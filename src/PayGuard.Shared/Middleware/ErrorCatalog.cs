namespace PayGuard.Shared.Middleware;

/// <summary>
/// Central error message catalog.
/// Every error code the application can emit has a corresponding catalog entry.
/// This ensures consistent tone, pairs "what happened" with "what to do next",
/// and makes future translation possible.
/// Follows the PayGuard Error Handling Architecture spec (§4).
/// </summary>
public static class ErrorCatalog
{
    /// <summary>
    /// Gets the error entry for a given error code.
    /// </summary>
    public static ErrorCatalogEntry GetEntry(string errorCode) =>
        Entries.TryGetValue(errorCode, out var entry) ? entry : UnknownError;

    /// <summary>
    /// Gets the error entry for a given exception type name.
    /// </summary>
    public static ErrorCatalogEntry GetEntryForException(string exceptionTypeName) =>
        ExceptionMap.TryGetValue(exceptionTypeName, out var code) ? GetEntry(code) : UnknownError;

    /// <summary>
    /// Gets the error code for a given exception type name.
    /// Returns the configured error code, or "INTERNAL_ERROR" as fallback.
    /// </summary>
    public static string GetCodeForException(string exceptionTypeName) =>
        ExceptionMap.TryGetValue(exceptionTypeName, out var code) ? code : "INTERNAL_ERROR";

    /// <summary>
    /// Reference sentinel used to detect the UnknownError sentinel entry.
    /// Made public so middleware in other assemblies can compare against it.
    /// </summary>
    public static readonly ErrorCatalogEntry UnknownError = new(
        "Something unexpected happened. If this persists, please contact support.",
        false, "CONTACT_SUPPORT");

    /// <summary>
    /// All known error codes mapped to their catalog entries.
    /// Exposed for the message-writing enforcement test/lint, which asserts every
    /// entry pairs "what happened" with "what to do next".
    /// </summary>
    public static IReadOnlyDictionary<string, ErrorCatalogEntry> AllEntries => Entries;

    private static readonly Dictionary<string, ErrorCatalogEntry> Entries = new()
    {
        ["VALIDATION_ERROR"] = new("One or more fields are invalid.", false, "REVIEW_INPUT"),
        ["NOT_FOUND"] = new("The requested resource was not found.", false, "CONTACT_SUPPORT"),
        ["UNAUTHORIZED"] = new("You are not authorized to perform this action.", false, "NONE"),
        ["FORBIDDEN"] = new("You don't have permission to access this resource.", false, "NONE"),
        ["CONFLICT"] = new("This action conflicts with the current state of the resource.", false, "REVIEW_INPUT"),
        ["SERVICE_TIMEOUT"] = new("The request timed out. Please try again.", true, "RETRY"),
        ["EXTERNAL_DOWN"] = new("An external service is temporarily unavailable. Please try again later.", true, "RETRY"),
        ["RATE_LIMITED"] = new("Too many requests. Please wait before trying again.", true, "RETRY"),
        ["INTERNAL_ERROR"] = new("An unexpected error occurred. Our team has been notified.", false, "CONTACT_SUPPORT"),
        ["PAYMENT_FAILED"] = new("The payment could not be processed. Please check your payment method and try again.", false, "RETRY"),
        ["PAYOUT_FAILED"] = new("Your release is being processed and may take longer than usual. You'll be notified the moment it completes.", false, "NONE"),
        ["IDENTITY_UNAVAILABLE"] = new("Identity verification is temporarily unavailable. We'll email you the moment it's back.", true, "NONE"),
        ["UPLOAD_FAILED"] = new("Your upload didn't go through. Please try again. Your session has not been affected.", true, "RETRY"),
        ["TRANSACTION_LOCKED"] = new("This transaction is reserved for a different account.", false, "CONTACT_SUPPORT"),
        ["DISPUTE_CLOSED"] = new("This dispute has already been resolved or dismissed.", false, "NONE"),
        ["SESSION_EXPIRED"] = new("Your session has expired. Please log in again.", false, "RETRY"),
        ["INSUFFICIENT_FUNDS"] = new("Insufficient funds to complete this transaction.", false, "REVIEW_INPUT"),
        ["MAINTENANCE_MODE"] = new("The platform is undergoing maintenance. Please try again shortly.", true, "NONE"),
        ["DATABASE_ERROR"] = new("A database error occurred. The system may be temporarily unavailable. Please try again.", true, "RETRY"),
        ["DEPENDENCY_ERROR"] = new("An external service failed to respond. Please try again.", true, "RETRY"),
        ["TIMEOUT"] = new("The operation timed out. Please try again.", true, "RETRY"),
        ["BAD_REQUEST"] = new("The request was malformed or contains invalid data.", false, "REVIEW_INPUT"),
    };

    private static readonly Dictionary<string, string> ExceptionMap = new()
    {
        // ── Validation / Argument errors ─────────────────────────────
        ["ArgumentException"] = "VALIDATION_ERROR",
        ["ArgumentNullException"] = "VALIDATION_ERROR",
        ["ArgumentOutOfRangeException"] = "VALIDATION_ERROR",
        ["FormatException"] = "BAD_REQUEST",
        ["InvalidDataException"] = "BAD_REQUEST",
        ["InvalidCastException"] = "BAD_REQUEST",

        // ── Not Found ────────────────────────────────────────────────
        ["KeyNotFoundException"] = "NOT_FOUND",

        // ── Auth / Security ──────────────────────────────────────────
        ["UnauthorizedAccessException"] = "UNAUTHORIZED",
        ["SecurityException"] = "UNAUTHORIZED",

        // ── State / Conflict ─────────────────────────────────────────
        ["InvalidOperationException"] = "CONFLICT",
        ["ObjectDisposedException"] = "CONFLICT",
        ["NullReferenceException"] = "INTERNAL_ERROR",

        // ── Timeouts ─────────────────────────────────────────────────
        ["TimeoutException"] = "SERVICE_TIMEOUT",
        ["TaskCanceledException"] = "TIMEOUT",
        ["OperationCanceledException"] = "TIMEOUT",

        // ── External Services ────────────────────────────────────────
        ["HttpRequestException"] = "EXTERNAL_DOWN",
        ["WebException"] = "EXTERNAL_DOWN",
        ["SocketException"] = "DEPENDENCY_ERROR",

        // ── Database ─────────────────────────────────────────────────
        ["DbUpdateException"] = "DATABASE_ERROR",
        ["DbUpdateConcurrencyException"] = "DATABASE_ERROR",
        ["PostgresException"] = "DATABASE_ERROR",
        ["NpgsqlException"] = "DATABASE_ERROR",
        ["SqlException"] = "DATABASE_ERROR",

        // ── I/O ──────────────────────────────────────────────────────
        ["IOException"] = "DEPENDENCY_ERROR",
        ["EndOfStreamException"] = "DEPENDENCY_ERROR",
    };
}

/// <summary>
/// A single entry in the error catalog.
/// </summary>
/// <param name="Message">User-facing message describing what happened and what to do.</param>
/// <param name="Retryable">Whether the user can safely retry the operation.</param>
/// <param name="NextAction">Recommended next action for the user or UI.</param>
public record ErrorCatalogEntry(string Message, bool Retryable, string NextAction)
{
    public string NextAction { get; init; } = NextAction ?? "CONTACT_SUPPORT";
}

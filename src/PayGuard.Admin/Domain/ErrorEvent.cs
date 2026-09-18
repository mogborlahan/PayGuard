using PayGuard.Shared.Abstractions;

namespace PayGuard.Admin.Domain;

/// <summary>
/// Severity level of an error event.
/// </summary>
public enum ErrorSeverity
{
    Info = 0,
    Warning = 1,
    Error = 2,
    Critical = 3
}

/// <summary>
/// Source system that generated the error event.
/// </summary>
public enum ErrorSource
{
    AdminApi = 0,
    WebApi = 1,
    Mobile = 2,
    BackgroundService = 3,
    FSharpEngine = 4
}

/// <summary>
/// Functional category of the error event for dashboard grouping and trend analysis.
/// </summary>
public enum ErrorCategory
{
    Authentication = 0,
    Authorization = 1,
    Payment = 2,
    Escrow = 3,
    KYC = 4,
    Dispute = 5,
    Notification = 6,
    Database = 7,
    ExternalService = 8,
    AdapterProvider = 9,
    Telephony = 10,
    Session = 11,
    Configuration = 12,
    Validation = 13,
    Internal = 14,
    Unknown = 99
}

/// <summary>
/// Represents a system error event for monitoring, trend analysis, and debugging.
/// Per §5: every unhandled exception and critical system error is recorded here
/// for the degraded dependencies dashboard and error trend analysis.
/// </summary>
public class ErrorEvent : BaseEntity
{
    /// <summary>The source system that generated this error.</summary>
    public ErrorSource Source { get; private set; }

    /// <summary>Functional category for dashboard grouping.</summary>
    public ErrorCategory Category { get; private set; }

    /// <summary>Severity level.</summary>
    public ErrorSeverity Severity { get; private set; }

    /// <summary>Human-readable error message.</summary>
    public string Message { get; private set; }

    /// <summary>The .NET exception type (e.g., InvalidOperationException).</summary>
    public string? ExceptionType { get; private set; }

    /// <summary>Full stack trace for debugging.</summary>
    public string? StackTrace { get; private set; }

    /// <summary>Correlation ID to trace related requests.</summary>
    public string? CorrelationId { get; private set; }

    /// <summary>The affected user ID, if applicable.</summary>
    public Guid? UserId { get; private set; }

    /// <summary>HTTP status code if applicable.</summary>
    public int? HttpStatusCode { get; private set; }

    /// <summary>Additional metadata as JSON.</summary>
    public string? Metadata { get; private set; }

    /// <summary>Whether this error has been acknowledged/resolved by an admin.</summary>
    public bool IsResolved { get; private set; }

    /// <summary>Who resolved this error event.</summary>
    public Guid? ResolvedBy { get; private set; }

    /// <summary>When this error was resolved.</summary>
    public DateTime? ResolvedAt { get; private set; }

    /// <summary>
    /// When the underlying fix actually landed (code deployed, config changed, incident
    /// cleared) — distinct from <see cref="ResolvedAt"/>, which is when an admin recorded
    /// the resolution. FixedAt − CreatedAt is the true time-to-fix; ResolvedAt may lag by
    /// days (e.g. batch triage of a stale backlog). Defaults to the resolution moment when
    /// the resolver does not supply one.
    /// </summary>
    public DateTime? FixedAt { get; private set; }

    private ErrorEvent()
    {
        Message = string.Empty;
    }

    public ErrorEvent(
        ErrorSource source,
        ErrorCategory category,
        ErrorSeverity severity,
        string message,
        string? exceptionType = null,
        string? stackTrace = null,
        string? correlationId = null,
        Guid? userId = null,
        int? httpStatusCode = null,
        string? metadata = null)
    {
        Source = source;
        Category = category;
        Severity = severity;
        Message = message;
        ExceptionType = exceptionType;
        StackTrace = stackTrace;
        CorrelationId = correlationId;
        UserId = userId;
        HttpStatusCode = httpStatusCode;
        Metadata = metadata;
        IsResolved = false;
    }

    /// <summary>
    /// Marks this error event as resolved/fixed by an admin (the confirmer of the fix).
    /// <paramref name="fixedAt"/> records when the fix actually landed; defaults to now
    /// when the resolver doesn't supply the real fix date (backfill scenarios do).
    /// </summary>
    public void Resolve(Guid resolvedBy, DateTime? fixedAt = null)
    {
        IsResolved = true;
        ResolvedBy = resolvedBy;
        ResolvedAt = DateTime.UtcNow;
        FixedAt = fixedAt ?? ResolvedAt;
        UpdatedAt = DateTime.UtcNow;
    }

    /// <summary>
    /// Reopens a fixed error event (status back to Open).
    /// </summary>
    public void Reopen()
    {
        IsResolved = false;
        ResolvedBy = null;
        ResolvedAt = null;
        FixedAt = null;
        UpdatedAt = DateTime.UtcNow;
    }
}

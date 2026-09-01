using PayGuard.Admin.Domain;

namespace PayGuard.Admin.Infrastructure.Logging;

/// <summary>
/// A captured error-event candidate extracted from the application's logging pipeline.
/// The Serilog <see cref="ErrorEventSink"/> produces these; the persisted worker consumes them.
/// </summary>
public sealed record ErrorLogEntry(
    ErrorSource Source,
    ErrorSeverity Severity,
    ErrorCategory Category,
    string Message,
    string? ExceptionType,
    string? StackTrace,
    string? CorrelationId,
    string? CategoryName)
{
    /// <summary>UTC instant the event was produced.</summary>
    public DateTime CreatedAt { get; init; } = DateTime.UtcNow;
}
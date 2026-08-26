using PayGuard.Admin.Domain;

namespace PayGuard.Admin.Application;

/// <summary>
/// Result returned when listing error events.
/// </summary>
public record ErrorEventResult(
    Guid Id,
    string Source,
    string Category,
    string Severity,
    string Message,
    string? ExceptionType,
    string? CorrelationId,
    Guid? UserId,
    int? HttpStatusCode,
    bool IsResolved,
    DateTime CreatedAt,
    DateTime? ResolvedAt,
    Guid? ResolvedBy);

/// <summary>
/// Full detail for a single error event, including the stack trace (list view omits it
/// to keep the table payload small). Returned by GET /api/v1/admin/error-events/{id}.
/// </summary>
public record ErrorEventDetailResult(
    Guid Id,
    string Source,
    string Category,
    string Severity,
    string Message,
    string? ExceptionType,
    string? StackTrace,
    string? CorrelationId,
    Guid? UserId,
    int? HttpStatusCode,
    bool IsResolved,
    DateTime CreatedAt,
    DateTime? ResolvedAt,
    Guid? ResolvedBy);

/// <summary>
/// Trend data point for the error events dashboard chart.
/// </summary>
public record ErrorTrendPoint(
    DateTime Date,
    int TotalCount,
    int CriticalCount,
    int ErrorCount,
    int WarningCount);

/// <summary>
/// Category breakdown for error trends.
/// </summary>
public record ErrorCategoryBreakdown(
    string Category,
    int Count,
    int CriticalCount);

/// <summary>
/// Full error trends result with both time-series and category breakdown.
/// </summary>
public record ErrorTrendsResult(
    IReadOnlyList<ErrorTrendPoint> DailyTrends,
    IReadOnlyList<ErrorCategoryBreakdown> CategoryBreakdown,
    int TotalErrors,
    int UnresolvedCount);

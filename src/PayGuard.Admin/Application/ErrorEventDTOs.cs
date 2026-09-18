using PayGuard.Admin.Domain;

namespace PayGuard.Admin.Application;

/// <summary>
/// Paginated error-event listing: the current page's items plus the total number of
/// events matching the filters (across all pages) so the UI can paginate correctly.
/// </summary>
public record ErrorEventListResult(
    IReadOnlyList<ErrorEventResult> Items,
    int TotalCount);

/// <summary>
/// Result returned when listing error events.
/// <para><see cref="FixedAt"/> is when the fix actually landed (or the resolution moment
/// when not supplied); <c>FixedAt − CreatedAt</c> is the true time-to-fix, while
/// <c>ResolvedAt</c> may lag (batch triage of a backlog).</para>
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
    Guid? ResolvedBy,
    string Status,
    string? ResolutionNote,
    DateTime? FixedAt = null);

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
    Guid? ResolvedBy,
    string Status,
    string? ResolutionNote,
    DateTime? FixedAt = null);

/// <summary>
/// Trend data point for the error events dashboard chart.
/// Severity counts plus a per-source breakdown (Mobile vs Web vs Admin, everything
/// else grouped as Other) so the chart can be viewed either by severity or by source.
/// </summary>
public record ErrorTrendPoint(
    DateTime Date,
    int TotalCount,
    int CriticalCount,
    int ErrorCount,
    int WarningCount,
    int MobileCount,
    int WebCount,
    int AdminCount,
    int OtherCount);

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
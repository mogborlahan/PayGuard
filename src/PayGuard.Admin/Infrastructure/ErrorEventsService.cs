using Microsoft.Extensions.Logging;
using PayGuard.Admin.Application;
using PayGuard.Admin.Domain;
using PayGuard.Shared.Extensions;

namespace PayGuard.Admin.Infrastructure;

/// <summary>
/// Service for recording and querying system error events.
/// Per §5: all unhandled exceptions and critical system errors are recorded
/// for monitoring, trend analysis, and the degraded dependencies dashboard.
/// <para>
/// The admin Error Events section reads from the immutable immudb error store
/// (<see cref="ImmuDbErrorEventStore"/>) and falls back to the PostgreSQL
/// error_events mirror when immudb is unreachable. Writes always go to both
/// stores (PostgreSQL first, then best-effort append to immudb).
/// </para>
/// </summary>
public class ErrorEventsService
{
    private readonly AdminRepository _repository;
    private readonly ImmuDbErrorEventStore _immudb;
    private readonly ILogger<ErrorEventsService> _logger;

    public ErrorEventsService(
        AdminRepository repository,
        ImmuDbErrorEventStore immudb,
        ILogger<ErrorEventsService> logger)
    {
        _repository = repository;
        _immudb = immudb;
        _logger = logger;
    }

    /// <summary>
    /// Records a new error event from any source (AdminApi, WebApi, Mobile, BackgroundService).
    /// Persisted to PostgreSQL and appended to the immutable immudb store.
    /// </summary>
    public async Task<Result<Guid>> LogErrorAsync(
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
        var errorEvent = new ErrorEvent(
            source, category, severity, message,
            exceptionType, stackTrace, correlationId,
            userId, httpStatusCode, metadata);

        await _repository.AddErrorEventAsync(errorEvent);
        await _immudb.AppendAsync(errorEvent);

        if (severity >= ErrorSeverity.Critical)
        {
            _logger.LogCritical(
                "Critical error event logged: {Message} | Source={Source}, Category={Category}, CorrelationId={CorrelationId}",
                message, source, category, correlationId);
        }

        return Result.Success(errorEvent.Id);
    }

    /// <summary>
    /// Records a pre-constructed ErrorEvent (used by external code that creates the entity directly).
    /// Persisted to PostgreSQL and appended to the immutable immudb store.
    /// </summary>
    public async Task<Result<Guid>> LogErrorEventAsync(ErrorEvent errorEvent)
    {
        await _repository.AddErrorEventAsync(errorEvent);
        await _immudb.AppendAsync(errorEvent);
        return Result.Success(errorEvent.Id);
    }

    /// <summary>
    /// Returns paginated error events with optional filtering.
    /// Reads from the immutable immudb store; falls back to PostgreSQL when immudb is unavailable.
    /// TotalCount is the number of events matching the filters (all pages), not the page size.
    /// </summary>
    public async Task<Result<ErrorEventListResult>> GetErrorEventsAsync(
        int page = 1,
        int pageSize = 50,
        string? severity = null,
        string? source = null,
        string? category = null,
        bool? unresolvedOnly = null,
        DateTime? fromDate = null,
        DateTime? toDate = null,
        string? status = null)
    {
        ErrorSeverity? minSeverity = null;
        if (!string.IsNullOrWhiteSpace(severity) && Enum.TryParse<ErrorSeverity>(severity, true, out var parsedSev))
            minSeverity = parsedSev;

        ErrorSource? sourceFilter = null;
        if (!string.IsNullOrWhiteSpace(source) && Enum.TryParse<ErrorSource>(source, true, out var parsedSrc))
            sourceFilter = parsedSrc;

        ErrorCategory? categoryFilter = null;
        if (!string.IsNullOrWhiteSpace(category) && Enum.TryParse<ErrorCategory>(category, true, out var parsedCat))
            categoryFilter = parsedCat;

        // status=Open → events whose current (latest) status is Open;
        // status=Fixed → events whose fix has been confirmed (latest status Fixed).
        bool? fixedOnly = null;
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (status.Trim().Equals(ErrorEventStatus.Fixed, StringComparison.OrdinalIgnoreCase))
                fixedOnly = true;
            else if (status.Trim().Equals(ErrorEventStatus.Open, StringComparison.OrdinalIgnoreCase))
                fixedOnly = false;
        }

        var safePageSize = Math.Clamp(pageSize, 1, 200);
        var skip = (Math.Max(page, 1) - 1) * safePageSize;

        // Primary read path: the immutable store.
        if (_immudb.IsAvailable)
        {
            var immudbResult = await _immudb.QueryAsync(
                skip, safePageSize, minSeverity, sourceFilter, categoryFilter,
                unresolvedOnly, fromDate, toDate, fixedOnly);
            if (immudbResult is not null)
            {
                var statuses = await _immudb.GetStatusChangesAsync(
                    immudbResult.Items.Select(r => r.EventId).ToList());
                return Result.Success(new ErrorEventListResult(
                    immudbResult.Items.Select(e => MapImmuDbEvent(e, statuses)).ToList(),
                    immudbResult.TotalCount));
            }
        }

        // Fallback: PostgreSQL mirror.
        var events = await _repository.GetErrorEventsAsync(
            skip, safePageSize,
            minSeverity, sourceFilter, categoryFilter,
            unresolvedOnly, fromDate, toDate, fixedOnly);
        var totalCount = await _repository.GetErrorEventTotalCountAsync(
            minSeverity, sourceFilter, categoryFilter,
            unresolvedOnly, fromDate, toDate, fixedOnly);

        return Result.Success(new ErrorEventListResult(
            events.Select(MapEvent).ToList(),
            totalCount));
    }

    /// <summary>
    /// Gets the count of error events.
    /// Reads from the immutable immudb store; falls back to PostgreSQL when immudb is unavailable.
    /// </summary>
    public async Task<int> GetErrorEventCountAsync(bool? unresolvedOnly = null, ErrorSeverity? minSeverity = null)
    {
        var count = await _immudb.CountAsync(unresolvedOnly, minSeverity);
        if (count.HasValue)
            return count.Value;
        return await _repository.GetErrorEventCountAsync(unresolvedOnly, minSeverity);
    }

    /// <summary>
    /// Appends a status change to an error event (e.g. Open → Fixed).
    /// "Fixed" is only written when an admin confirms the fix — the caller is the
    /// authenticated admin and is recorded as the confirmer. Mirrored to both stores
    /// (immudb appends the immutable status-change record; PostgreSQL updates its
    /// resolved fields for the fallback read path and the sidebar counts).
    /// </summary>
    public async Task<Result<ErrorEventResult>> SetErrorStatusAsync(
        Guid errorId,
        string status,
        Guid changedBy,
        string? note = null,
        DateTime? fixedAt = null)
    {
        var errorEvent = await _repository.GetErrorEventByIdAsync(errorId);
        if (errorEvent is null)
            return Result.Failure<ErrorEventResult>($"Error event {errorId} not found.");

        var normalized = NormalizeStatus(status);
        if (normalized is null)
            return Result.Failure<ErrorEventResult>($"Invalid status '{status}'. Supported: Open, Fixed.");

        // PostgreSQL mirror: keep IsResolved in sync with the immutable status.
        // fixedAt records when the fix actually landed (defaults to the resolution
        // moment) so time-to-fix stays accurate for batch-triaged backlogs.
        if (normalized == ErrorEventStatus.Fixed)
            errorEvent.Resolve(changedBy, fixedAt);
        else
            errorEvent.Reopen();
        await _repository.UpdateErrorEventAsync(errorEvent);

        // Immutable append: the confirmed-fix record (admin id + note + timestamp).
        // The real fix date rides along so immutable reads report true time-to-fix.
        await _immudb.AppendStatusChangeAsync(errorId, normalized, changedBy, note, fixedAt);

        return Result.Success(MapEvent(errorEvent));
    }

    /// <summary>
    /// Marks an error event as resolved/fixed (legacy endpoint). Equivalent to
    /// SetErrorStatusAsync(id, "Fixed", resolvedBy, fixedAt).
    /// </summary>
    public async Task<Result<ErrorEventResult>> ResolveErrorAsync(Guid errorId, Guid resolvedBy, DateTime? fixedAt = null)
        => await SetErrorStatusAsync(errorId, ErrorEventStatus.Fixed, resolvedBy, fixedAt: fixedAt);

    /// <summary>
    /// Per-triage-group time-to-fix analytics for the dashboard widget.
    /// Groups every event using <see cref="ErrorEventTriageClassifier"/> (the durable
    /// subset of docs/operations/ERROR_EVENTS_TRIAGE.md's predicates) and averages
    /// (FixedAt − CreatedAt) over resolved events; open events are surfaced as the
    /// live backlog per group. Reads the PostgreSQL mirror (authoritative FixedAt).
    /// </summary>
    public async Task<IReadOnlyList<ErrorEventTriageClassifier.TimeToFixGroup>> GetTimeToFixByGroupAsync()
    {
        var events = await _repository.GetAllErrorEventsForTriageAsync();
        return ErrorEventTriageClassifier.Summarize(events);
    }

    /// <summary>
    /// Gets the full detail for a single error event (including the stack trace).
    /// Reads from the immutable immudb store; falls back to PostgreSQL when immudb is unavailable.
    /// </summary>
    public async Task<Result<ErrorEventDetailResult>> GetErrorEventDetailAsync(Guid id)
    {
        if (_immudb.IsAvailable)
        {
            var row = await _immudb.GetByIdAsync(id);
            if (row is not null)
            {
                var statuses = await _immudb.GetStatusChangesAsync(new[] { id });
                return Result.Success(MapImmuDbEventDetail(row, statuses));
            }
        }

        var errorEvent = await _repository.GetErrorEventByIdAsync(id);
        if (errorEvent is null)
            return Result.Failure<ErrorEventDetailResult>($"Error event {id} not found.");        return Result.Success(new ErrorEventDetailResult(
            errorEvent.Id,
            errorEvent.Source.ToString(),
            errorEvent.Category.ToString(),
            errorEvent.Severity.ToString(),
            errorEvent.Message,
            errorEvent.ExceptionType,
            errorEvent.StackTrace,
            errorEvent.CorrelationId,
            errorEvent.UserId,
            errorEvent.HttpStatusCode,
            errorEvent.IsResolved,
            errorEvent.CreatedAt,
            errorEvent.ResolvedAt,
            errorEvent.ResolvedBy,

            StatusOf(errorEvent),
            null,
            errorEvent.FixedAt));
    }

    /// <summary>
    /// Gets error trends for the specified number of days.
    /// Returns daily counts broken down by severity, plus category breakdown.
    /// Reads from the immutable immudb store; falls back to PostgreSQL when immudb is unavailable.
    /// </summary>
    public async Task<ErrorTrendsResult> GetErrorTrendsAsync(int days = 30)
    {
        days = Math.Clamp(days, 1, 365);
        var from = DateTime.UtcNow.AddDays(-days);

        var rawRows = _immudb.IsAvailable
            ? await _immudb.GetForTrendsAsync(from)
            : null;

        if (rawRows is not null)
        {
            var statuses = await _immudb.GetStatusChangesAsync(rawRows.Select(r => r.EventId).ToList());
            var evts = rawRows.Select(r => new ErrorTrendEvent(
                r.CreatedAt,
                ParseSeverity(r.Severity),
                ParseCategory(r.Category),
                statuses.TryGetValue(r.EventId, out var s) && s.Status == ErrorEventStatus.Fixed,
                ParseSource(r.Source)))
                .ToList();
            return BuildTrends(evts, days);
        }

        var events = await _repository.GetErrorEventsForTrendsAsync(days);
        var trendEvents = events.Select(e => new ErrorTrendEvent(
            e.CreatedAt, e.Severity, e.Category, e.IsResolved, e.Source)).ToList();
        return BuildTrends(trendEvents, days);
    }

    private static ErrorTrendsResult BuildTrends(List<ErrorTrendEvent> events, int days)
    {
        // Daily trends
        var dailyGroups = events
            .GroupBy(e => e.CreatedAt.Date)
            .OrderBy(g => g.Key)
            .Select(g => new ErrorTrendPoint(
                g.Key,
                g.Count(),
                g.Count(e => e.Severity == ErrorSeverity.Critical),
                g.Count(e => e.Severity == ErrorSeverity.Error),
                g.Count(e => e.Severity == ErrorSeverity.Warning),
                g.Count(e => e.Source == ErrorSource.Mobile),
                g.Count(e => e.Source == ErrorSource.WebApi),
                g.Count(e => e.Source == ErrorSource.AdminApi),
                g.Count(e => e.Source is not (ErrorSource.Mobile or ErrorSource.WebApi or ErrorSource.AdminApi))))
            .ToList();

        // Category breakdown
        var categoryGroups = events
            .GroupBy(e => e.Category)
            .Select(g => new ErrorCategoryBreakdown(
                g.Key.ToString(),
                g.Count(),
                g.Count(e => e.Severity == ErrorSeverity.Critical)))
            .OrderByDescending(c => c.Count)
            .ToList();

        return new ErrorTrendsResult(
            dailyGroups,
            categoryGroups,
            events.Count,
            events.Count(e => !e.IsResolved));
    }

    private static ErrorSeverity ParseSeverity(string value)
        => Enum.TryParse<ErrorSeverity>(value, true, out var severity) ? severity : ErrorSeverity.Error;

    private static ErrorCategory ParseCategory(string value)
        => Enum.TryParse<ErrorCategory>(value, true, out var category) ? category : ErrorCategory.Unknown;

    private static ErrorSource? ParseSource(string value)
        => Enum.TryParse<ErrorSource>(value, true, out var source) ? source : null;

    private static string? NormalizeStatus(string? status)
        => status?.Trim().Equals(ErrorEventStatus.Fixed, StringComparison.OrdinalIgnoreCase) == true
            ? ErrorEventStatus.Fixed
            : status?.Trim().Equals(ErrorEventStatus.Open, StringComparison.OrdinalIgnoreCase) == true
                ? ErrorEventStatus.Open
                : null;

    private static string StatusOf(ErrorEvent e) => e.IsResolved ? ErrorEventStatus.Fixed : ErrorEventStatus.Open;

    private static ErrorEventResult MapEvent(ErrorEvent e) => new(
        e.Id, e.Source.ToString(), e.Category.ToString(), e.Severity.ToString(),
        e.Message, e.ExceptionType, e.CorrelationId, e.UserId,
        e.HttpStatusCode, e.IsResolved, e.CreatedAt, e.ResolvedAt, e.ResolvedBy,
        StatusOf(e), null, e.FixedAt);

    private static ErrorEventResult MapImmuDbEvent(ImmuDbErrorEventRow row, IReadOnlyDictionary<Guid, ImmuDbStatusChange> statuses)
    {
        var isFixed = statuses.TryGetValue(row.EventId, out var sc) && sc.Status == ErrorEventStatus.Fixed;
        var change = isFixed ? statuses[row.EventId] : null;
        return new ErrorEventResult(
            row.EventId, row.Source, row.Category, row.Severity,
            row.Message, row.ExceptionType, row.CorrelationId, row.UserId,
            row.HttpStatusCode, isFixed, row.CreatedAt,
            change?.ChangedAt, change?.ChangedBy,
            isFixed ? ErrorEventStatus.Fixed : ErrorEventStatus.Open,
            change?.Note,
            // Prefer the recorded fix date; fall back to the change moment for rows
            // written before fixed_at existed (they are indistinguishable then).
            change?.FixedAt ?? change?.ChangedAt); // immudb status row doubles as the fix moment
    }

    private static ErrorEventDetailResult MapImmuDbEventDetail(ImmuDbErrorEventRow row, IReadOnlyDictionary<Guid, ImmuDbStatusChange> statuses)
    {
        var isFixed = statuses.TryGetValue(row.EventId, out var sc) && sc.Status == ErrorEventStatus.Fixed;
        var change = isFixed ? statuses[row.EventId] : null;
        return new ErrorEventDetailResult(
            row.EventId, row.Source, row.Category, row.Severity,
            row.Message, row.ExceptionType, row.StackTrace, row.CorrelationId,
            row.UserId, row.HttpStatusCode, isFixed, row.CreatedAt,
            change?.ChangedAt, change?.ChangedBy,
            isFixed ? ErrorEventStatus.Fixed : ErrorEventStatus.Open,
            change?.Note,
            // Prefer the recorded fix date; fall back to the change moment for rows
            // written before fixed_at existed (they are indistinguishable then).
            change?.FixedAt ?? change?.ChangedAt); // immudb status row doubles as the fix moment
    }

    private sealed record ErrorTrendEvent(
        DateTime CreatedAt,
        ErrorSeverity Severity,
        ErrorCategory Category,
        bool IsResolved,
        ErrorSource? Source);
}

/// <summary>Statuses an error event can take in the immutable store.</summary>
public static class ErrorEventStatus
{
    public const string Open = "Open";
    public const string Fixed = "Fixed";
}
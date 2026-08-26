using Microsoft.Extensions.Logging;
using PayGuard.Admin.Application;
using PayGuard.Admin.Domain;
using PayGuard.Shared.Extensions;

namespace PayGuard.Admin.Infrastructure;

/// <summary>
/// Service for recording and querying system error events.
/// Per §5: all unhandled exceptions and critical system errors are recorded
/// for monitoring, trend analysis, and the degraded dependencies dashboard.
/// </summary>
public class ErrorEventsService
{
    private readonly AdminRepository _repository;
    private readonly ILogger<ErrorEventsService> _logger;

    public ErrorEventsService(
        AdminRepository repository,
        ILogger<ErrorEventsService> logger)
    {
        _repository = repository;
        _logger = logger;
    }

    /// <summary>
    /// Records a new error event from any source (AdminApi, WebApi, Mobile, BackgroundService).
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
    /// </summary>
    public async Task<Result<Guid>> LogErrorEventAsync(ErrorEvent errorEvent)
    {
        await _repository.AddErrorEventAsync(errorEvent);
        return Result.Success(errorEvent.Id);
    }

    /// <summary>
    /// Returns paginated error events with optional filtering.
    /// </summary>
    public async Task<Result<IReadOnlyList<ErrorEventResult>>> GetErrorEventsAsync(
        int page = 1,
        int pageSize = 50,
        string? severity = null,
        string? source = null,
        string? category = null,
        bool? unresolvedOnly = null,
        DateTime? fromDate = null,
        DateTime? toDate = null)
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

        var skip = (Math.Max(page, 1) - 1) * Math.Clamp(pageSize, 1, 200);
        var events = await _repository.GetErrorEventsAsync(
            skip, Math.Clamp(pageSize, 1, 200),
            minSeverity, sourceFilter, categoryFilter,
            unresolvedOnly, fromDate, toDate);

        return Result.Success<IReadOnlyList<ErrorEventResult>>(
            events.Select(MapEvent).ToList());
    }

    /// <summary>
    /// Gets the count of error events.
    /// </summary>
    public async Task<int> GetErrorEventCountAsync(bool? unresolvedOnly = null, ErrorSeverity? minSeverity = null)
    {
        return await _repository.GetErrorEventCountAsync(unresolvedOnly, minSeverity);
    }

    /// <summary>
    /// Marks an error event as resolved.
    /// </summary>
    public async Task<Result<ErrorEventResult>> ResolveErrorAsync(Guid errorId, Guid resolvedBy)
    {
        var errorEvent = await _repository.GetErrorEventByIdAsync(errorId);
        if (errorEvent is null)
            return Result.Failure<ErrorEventResult>($"Error event {errorId} not found.");

        errorEvent.Resolve(resolvedBy);
        await _repository.UpdateErrorEventAsync(errorEvent);

        return Result.Success(MapEvent(errorEvent));
    }

    /// <summary>
    /// Gets the full detail for a single error event (including the stack trace).
    /// </summary>
    public async Task<Result<ErrorEventDetailResult>> GetErrorEventDetailAsync(Guid id)
    {
        var errorEvent = await _repository.GetErrorEventByIdAsync(id);
        if (errorEvent is null)
            return Result.Failure<ErrorEventDetailResult>($"Error event {id} not found.");

        return Result.Success(new ErrorEventDetailResult(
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
            errorEvent.ResolvedBy));
    }

    /// <summary>
    /// Gets error trends for the specified number of days.
    /// Returns daily counts broken down by severity, plus category breakdown.
    /// </summary>
    public async Task<ErrorTrendsResult> GetErrorTrendsAsync(int days = 30)
    {
        days = Math.Clamp(days, 1, 365);
        var events = await _repository.GetErrorEventsForTrendsAsync(days);

        // Daily trends
        var dailyGroups = events
            .GroupBy(e => e.CreatedAt.Date)
            .OrderBy(g => g.Key)
            .Select(g => new ErrorTrendPoint(
                g.Key,
                g.Count(),
                g.Count(e => e.Severity == ErrorSeverity.Critical),
                g.Count(e => e.Severity == ErrorSeverity.Error),
                g.Count(e => e.Severity == ErrorSeverity.Warning)))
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

    private static ErrorEventResult MapEvent(ErrorEvent e) => new(
        e.Id, e.Source.ToString(), e.Category.ToString(), e.Severity.ToString(),
        e.Message, e.ExceptionType, e.CorrelationId, e.UserId,
        e.HttpStatusCode, e.IsResolved, e.CreatedAt, e.ResolvedAt, e.ResolvedBy);
}

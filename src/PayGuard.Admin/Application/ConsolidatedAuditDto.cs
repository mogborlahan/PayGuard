namespace PayGuard.Admin.Application;

/// <summary>
/// A single event from across all append-only audit/event sources.
/// </summary>
public record ConsolidatedAuditEvent(
    string Source,
    string EventType,
    string? ActorId,
    string? ActorName,
    string? EntityId,
    string Details,
    DateTime Timestamp);

/// <summary>
/// Paged result for the consolidated audit view.
/// </summary>
public record ConsolidatedAuditResult(
    int Page,
    int PageSize,
    int TotalCount,
    IReadOnlyList<ConsolidatedAuditEvent> Items);

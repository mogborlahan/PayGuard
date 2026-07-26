namespace PayGuard.Admin.Application;

/// <summary>
/// Health status of a single external dependency (adapter provider or infrastructure service).
/// </summary>
public record DependencyHealthResult(
    string Name,
    string Category,
    bool IsHealthy,
    bool IsFallbackActive,
    DateTime? LastKnownGoodAt,
    long LatencyMs,
    string? ErrorMessage,
    string? ActiveProvider,
    int AvailableCount,
    int TotalCount);

/// <summary>
/// Result for the degraded dependencies dashboard view.
/// </summary>
public record DegradedDependenciesResult(
    IReadOnlyList<DependencyHealthResult> Dependencies,
    int DegradedCount,
    int TotalCount,
    bool HasDegradedDependencies);

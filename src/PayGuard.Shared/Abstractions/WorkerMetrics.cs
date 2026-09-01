namespace PayGuard.Shared.Abstractions;

/// <summary>Process-local delivery counters exposed for worker diagnostics.</summary>
public sealed class WorkerMetrics
{
    private long _processed;
    private long _delivered;
    private long _failed;
    private DateTime? _lastSuccessfulDeliveryUtc;

    public long Processed => Interlocked.Read(ref _processed);
    public long Delivered => Interlocked.Read(ref _delivered);
    public long Failed => Interlocked.Read(ref _failed);
    public DateTime? LastSuccessfulDeliveryUtc => _lastSuccessfulDeliveryUtc;

    public void RecordProcessed() => Interlocked.Increment(ref _processed);

    public void RecordDelivered()
    {
        Interlocked.Increment(ref _delivered);
        _lastSuccessfulDeliveryUtc = DateTime.UtcNow;
    }

    public void RecordFailed() => Interlocked.Increment(ref _failed);
}

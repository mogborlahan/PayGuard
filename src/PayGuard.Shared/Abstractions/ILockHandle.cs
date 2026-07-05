namespace PayGuard.Shared.Abstractions;

/// <summary>
/// Represents a distributed lock handle that is automatically released when disposed.
/// </summary>
public interface ILockHandle : IAsyncDisposable
{
    /// <summary>
    /// Whether the lock was successfully acquired.
    /// </summary>
    bool Acquired { get; }
}

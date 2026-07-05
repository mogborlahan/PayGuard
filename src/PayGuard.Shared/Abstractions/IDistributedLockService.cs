namespace PayGuard.Shared.Abstractions;

/// <summary>
/// Distributed lock service for preventing race conditions across multiple instances.
/// Uses Redis SETNX under the hood for atomic lock acquisition.
/// </summary>
public interface IDistributedLockService
{
    /// <summary>
    /// Acquires a distributed lock for the specified resource key.
    /// The lock is automatically released when the returned handle is disposed,
    /// or when the expiry period elapses (whichever comes first).
    /// </summary>
    /// <param name="resource">The resource to lock (e.g., "escrow:txn:{id}" or "wallet:user:{id}").</param>
    /// <param name="expiry">Maximum time to hold the lock. Should be short (e.g., 10 seconds).</param>
    /// <param name="cancellationToken">Optional cancellation token.</param>
    /// <returns>A lock handle. Check <see cref="ILockHandle.Acquired"/> to see if the lock was obtained.</returns>
    Task<ILockHandle> AcquireLockAsync(string resource, TimeSpan expiry, CancellationToken cancellationToken = default);
}

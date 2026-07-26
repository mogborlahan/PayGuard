using System.Collections.Concurrent;

namespace PayGuard.Shared.Abstractions;

/// <summary>
/// Thread-safe in-memory tracker for active SignalR/WebSocket connections per user.
/// Maps user ID (Guid) to a set of connection IDs.
/// Used to force-close live connections when sessions are revoked.
/// 
/// This is a singleton shared across all hub instances within the same process.
/// For multi-instance deployments, use Redis Pub/Sub to broadcast revocation events.
/// </summary>
public class UserConnectionTracker
{
    private readonly ConcurrentDictionary<Guid, HashSet<string>> _connections = new();
    private static readonly object Lock = new();

    /// <summary>
    /// Adds a connection ID for the given user. Called from hub's OnConnectedAsync.
    /// </summary>
    public void AddConnection(Guid userId, string connectionId)
    {
        lock (Lock)
        {
            var set = _connections.GetOrAdd(userId, _ => new HashSet<string>(StringComparer.OrdinalIgnoreCase));
            set.Add(connectionId);
        }
    }

    /// <summary>
    /// Removes a connection ID for the given user. Called from hub's OnDisconnectedAsync.
    /// </summary>
    public void RemoveConnection(Guid userId, string connectionId)
    {
        lock (Lock)
        {
            if (_connections.TryGetValue(userId, out var set))
            {
                set.Remove(connectionId);
                if (set.Count == 0)
                    _connections.TryRemove(userId, out _);
            }
        }
    }

    /// <summary>
    /// Returns all active connection IDs for the given user.
    /// Returns an empty set if the user has no active connections.
    /// </summary>
    public IReadOnlySet<string> GetUserConnections(Guid userId)
    {
        lock (Lock)
        {
            if (_connections.TryGetValue(userId, out var set))
                return new HashSet<string>(set, StringComparer.OrdinalIgnoreCase);
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }
    }

    /// <summary>
    /// Returns all tracked user IDs with at least one active connection.
    /// </summary>
    public IReadOnlyList<Guid> GetAllTrackedUsers()
    {
        lock (Lock)
        {
            return _connections.Keys.ToList();
        }
    }

    /// <summary>
    /// Removes all connections for a user. Called on logout-all or mass revocation.
    /// Returns the removed connection IDs for force-close by the caller.
    /// </summary>
    public IReadOnlySet<string> ClearUserConnections(Guid userId)
    {
        lock (Lock)
        {
            if (_connections.TryRemove(userId, out var set))
                return new HashSet<string>(set, StringComparer.OrdinalIgnoreCase);
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }
    }
}

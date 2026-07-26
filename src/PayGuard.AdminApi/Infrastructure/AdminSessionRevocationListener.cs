using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using PayGuard.AdminApi.Hubs;
using PayGuard.Shared.Abstractions;
using StackExchange.Redis;

namespace PayGuard.AdminApi.Infrastructure;

/// <summary>
/// Background service that subscribes to Redis pub/sub <c>session:revoked</c> events.
/// When a session is revoked (e.g., concurrent login, admin action, token reuse detected),
/// this service force-disconnects all active SignalR connections for that user via
/// <see cref="IHubContext{T}"/>.
///
/// This is the "actual force-close" complement to <see cref="UserConnectionTracker.ClearUserConnections"/>,
/// which only clears the in-memory dictionary. This service uses IHubContext to send a
/// ForceDisconnect message to the actual WebSocket connections.
///
/// Channel: "session:revoked"
/// Payload: userId (Guid as string)
/// </summary>
public sealed class AdminSessionRevocationListener : BackgroundService
{
    private readonly IConnectionMultiplexer _redis;
    private readonly IHubContext<AdminHub> _hubContext;
    private readonly UserConnectionTracker _connectionTracker;
    private readonly ILogger<AdminSessionRevocationListener> _logger;
    private static readonly RedisChannel Channel = new("session:revoked", RedisChannel.PatternMode.Literal);

    private volatile bool _resubscribed;
    private ISubscriber? _subscriber;

    public AdminSessionRevocationListener(
        IConnectionMultiplexer redis,
        IHubContext<AdminHub> hubContext,
        UserConnectionTracker connectionTracker,
        ILogger<AdminSessionRevocationListener> logger)
    {
        _redis = redis;
        _hubContext = hubContext;
        _connectionTracker = connectionTracker;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Admin session revocation listener starting, subscribing to channel: {Channel}", Channel);

        _redis.ConnectionRestored += (sender, args) =>
        {
            _resubscribed = false;
            _logger.LogInformation("Redis connection restored, will resubscribe to {Channel}", Channel);
        };

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (!_resubscribed || _subscriber is null)
                {
                    _subscriber = _redis.GetSubscriber();
                    await _subscriber.SubscribeAsync(Channel, (channel, value) =>
                    {
                        try
                        {
                            // Parse JSON payload: { userId: string, connectionIds: string[], revokedAt: DateTime }
                            using var doc = System.Text.Json.JsonDocument.Parse((string)value!);
                            var root = doc.RootElement;

                            var userIdStr = root.GetProperty("userId").GetString();
                            if (string.IsNullOrEmpty(userIdStr) || !Guid.TryParse(userIdStr, out var userId))
                            {
                                _logger.LogWarning("Received session revocation message with invalid userId");
                                return;
                            }

                            // Parse embedded connection IDs (deterministic — no race with UserConnectionTracker)
                            var connectionIds = new List<string>();
                            if (root.TryGetProperty("connectionIds", out var connArray))
                            {
                                foreach (var conn in connArray.EnumerateArray())
                                {
                                    var id = conn.GetString();
                                    if (!string.IsNullOrEmpty(id))
                                        connectionIds.Add(id);
                                }
                            }

                            if (connectionIds.Count == 0)
                            {
                                _logger.LogDebug("No active SignalR connections to force-close for user {UserId}", userId);
                                return;
                            }

                            // Force-disconnect each connection via IHubContext using embedded connection IDs
                            _logger.LogInformation(
                                "Force-disconnecting {Count} SignalR connection(s) for revoked user {UserId}",
                                connectionIds.Count, userId);

                            foreach (var connectionId in connectionIds)
                            {
                                _hubContext.Clients
                                    .Client(connectionId)
                                    .SendAsync("ForceDisconnect", "Your session has been revoked. Please log in again.", stoppingToken);
                            }

                            // Clear the in-memory tracker after force-close
                            _connectionTracker.ClearUserConnections(userId);
                        }
                        catch (System.Text.Json.JsonException ex)
                        {
                            _logger.LogWarning(ex, "Failed to parse session revocation JSON: {Value}", value);
                        }
                        catch (Exception ex)
                        {
                            _logger.LogWarning(ex, "Error processing session revocation event");
                        }
                    });
                    _resubscribed = true;
                }

                await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                _logger.LogWarning(ex, "Session revocation listener subscription error, will retry in 30s");
                _resubscribed = false;
                await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);
            }
        }

        _logger.LogInformation("Admin session revocation listener stopped");
    }
}

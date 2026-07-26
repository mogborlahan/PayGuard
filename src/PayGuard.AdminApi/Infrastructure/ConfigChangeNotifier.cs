using System.Text.Json;
using StackExchange.Redis;

namespace PayGuard.AdminApi.Infrastructure;

/// <summary>
/// Publishes configuration change events to a Redis pub/sub channel.
/// Running instances subscribe to receive near-instant invalidation
/// without requiring a restart.
///
/// Channel: "config:changed"
/// Payload: JSON-serialized <see cref="ConfigChangeMessage"/>
/// </summary>
public class ConfigChangeNotifier
{
    private readonly ISubscriber _subscriber;
    private static readonly RedisChannel Channel = new("config:changed", RedisChannel.PatternMode.Literal);
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public ConfigChangeNotifier(IConnectionMultiplexer redis)
    {
        _subscriber = redis.GetSubscriber();
    }

    /// <summary>
    /// Publishes a configuration change event to all subscribing instances.
    /// </summary>
    public async Task NotifyChangeAsync(string key, string value, Guid changedBy, CancellationToken ct = default)
    {
        var message = new ConfigChangeMessage(key, value, changedBy, DateTime.UtcNow);
        var json = JsonSerializer.Serialize(message, JsonOptions);
        await _subscriber.PublishAsync(Channel, json, CommandFlags.FireAndForget);
    }
}

/// <summary>
/// Payload for config change pub/sub events.
/// </summary>
public record ConfigChangeMessage(
    string Key,
    string Value,
    Guid ChangedBy,
    DateTime Timestamp);

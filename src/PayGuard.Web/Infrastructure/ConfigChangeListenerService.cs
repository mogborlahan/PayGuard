using System.Text.Json;
using StackExchange.Redis;

namespace PayGuard.Web.Infrastructure;

/// <summary>
/// Background service that subscribes to Redis pub/sub config change events
/// for the User API. When a SuperAdmin changes a config key via the AdminApi,
/// this service receives the event and logs it.
///
/// Registered as a singleton hosted service in Program.cs.
/// </summary>
public sealed class ConfigChangeListenerService : BackgroundService
{
    private readonly IConnectionMultiplexer _redis;
    private readonly ILogger<ConfigChangeListenerService> _logger;
    private static readonly RedisChannel Channel = new("config:changed", RedisChannel.PatternMode.Literal);
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    public ConfigChangeListenerService(
        IConnectionMultiplexer redis,
        ILogger<ConfigChangeListenerService> logger)
    {
        _redis = redis;
        _logger = logger;
    }

    private volatile bool _resubscribed;
    private ISubscriber? _subscriber;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("User API config change listener starting, subscribing to channel: {Channel}", Channel);

        // Handle Redis reconnection to resubscribe after failover
        _redis.ConnectionRestored += (sender, args) =>
        {
            _resubscribed = false;
            _logger.LogInformation("Redis connection restored, will resubscribe to {Channel}", Channel);
        };

        // Subscribe (and resubscribe on reconnect)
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
                            var message = JsonSerializer.Deserialize<ConfigChangeMessage>((string)value!, JsonOptions);
                            if (message is null)
                            {
                                _logger.LogWarning("Received malformed config change message: {Value}", value);
                                return;
                            }

                            _logger.LogInformation(
                                "Config change received: Key={Key}, Value={Value}, ChangedBy={ChangedBy}, Timestamp={Timestamp}",
                                message.Key, message.Value, message.ChangedBy, message.Timestamp);
                        }
                        catch (JsonException ex)
                        {
                            _logger.LogWarning(ex, "Failed to deserialize config change message: {Value}", value);
                        }
                    });
                    _resubscribed = true;
                }

                // Keep running until stopped or connection lost
                await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                _logger.LogWarning(ex, "User API config change listener subscription error, will retry in 30s");
                _resubscribed = false;
                await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);
            }
        }

        _logger.LogInformation("User API config change listener stopped");
    }
}

/// <summary>
/// Payload for config change pub/sub events.
/// Duplicated here because PayGuard.Web doesn't reference PayGuard.AdminApi.
/// </summary>
public record ConfigChangeMessage(
    string Key,
    string Value,
    Guid ChangedBy,
    DateTime Timestamp);

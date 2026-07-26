using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PayGuard.Notifications.Application;
using PayGuard.Notifications.Infrastructure;
using PayGuard.Shared.Abstractions;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace PayGuard.Escrow.Infrastructure;

/// <summary>
/// Background service that subscribes to the payguard.events topic exchange
/// and dispatches in-app notifications based on transaction lifecycle events.
///
/// Automatically reconnects if the RabbitMQ connection drops — uses an
/// outer reconnection loop with exponential backoff and monitors
/// channel shutdown events to detect connection loss.
/// </summary>
public class TransactionEventConsumer : BackgroundService
{
    private readonly IConnection _connection;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<TransactionEventConsumer> _logger;

    private const string ExchangeName = "payguard.events";
    private const string QueueName = "payguard.notifications";
    private const string RoutingKey = "transaction.#";

    // Reconnection backoff (default 5s — overridable for testing)
    private readonly TimeSpan _minRetryDelay;
    private static readonly TimeSpan MaxRetryDelay = TimeSpan.FromSeconds(60);
    private const double RetryBackoffMultiplier = 2.0;

    public TransactionEventConsumer(
        IConnection connection,
        IServiceScopeFactory scopeFactory,
        ILogger<TransactionEventConsumer> logger,
        TimeSpan? minRetryDelay = null)
    {
        _connection = connection;
        _scopeFactory = scopeFactory;
        _logger = logger;
        _minRetryDelay = minRetryDelay ?? TimeSpan.FromSeconds(5);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Transaction event consumer starting...");

        var retryDelay = _minRetryDelay;

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunConsumerLoopAsync(stoppingToken);
                retryDelay = _minRetryDelay;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                _logger.LogInformation("Transaction event consumer stopped");
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex,
                    "Consumer connection lost. Reconnecting in {Delay} seconds...",
                    retryDelay.TotalSeconds);
            }

            if (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await Task.Delay(retryDelay, stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }

                retryDelay = TimeSpan.FromSeconds(
                    Math.Min(retryDelay.TotalSeconds * RetryBackoffMultiplier, MaxRetryDelay.TotalSeconds));
            }
        }
    }

    private async Task RunConsumerLoopAsync(CancellationToken stoppingToken)
    {
        _logger.LogDebug("Setting up RabbitMQ consumer channel...");

        IChannel? channel = null;

        try
        {
            channel = await _connection.CreateChannelAsync(null, stoppingToken);

            await SetupChannelAsync(channel, stoppingToken);

            // Monitor channel shutdown for reconnection
            var channelClosedTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            channel.ChannelShutdownAsync += (_, args) =>
            {
                if (args.Exception is not null)
                {
                    _logger.LogWarning(args.Exception,
                        "Channel shut down due to connection error: {ReplyText}", args.ReplyText);
                }
                else
                {
                    _logger.LogInformation("Channel shut down gracefully: {ReplyText}", args.ReplyText);
                }

                channelClosedTcs.TrySetResult();
                return Task.CompletedTask;
            };

            await Task.WhenAny(
                channelClosedTcs.Task,
                Task.Delay(Timeout.Infinite, stoppingToken));
        }
        finally
        {
            if (channel is { IsOpen: true })
            {
                try { await channel.CloseAsync(); }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Failed to close transaction consumer channel gracefully");
                }
            }
            channel?.Dispose();
        }
    }

    /// <summary>Declares exchange, queue, binds, and starts consuming. Previously behind IChannelSetup.</summary>
    private async Task SetupChannelAsync(IChannel channel, CancellationToken cancellationToken)
    {
        await channel.ExchangeDeclareAsync(
            exchange: ExchangeName,
            type: ExchangeType.Topic,
            durable: true,
            autoDelete: false,
            cancellationToken: cancellationToken);

        var queueDeclareOk = await channel.QueueDeclareAsync(
            queue: QueueName,
            durable: true,
            exclusive: false,
            autoDelete: false,
            cancellationToken: cancellationToken);

        await channel.QueueBindAsync(
            queue: queueDeclareOk.QueueName,
            exchange: ExchangeName,
            routingKey: RoutingKey,
            cancellationToken: cancellationToken);

        var consumer = new AsyncEventingBasicConsumer(channel);
        consumer.ReceivedAsync += (sender, args) => HandleMessageAsync(channel, args, cancellationToken);

        await channel.BasicConsumeAsync(
            queue: queueDeclareOk.QueueName,
            autoAck: false,
            consumer: consumer,
            cancellationToken: cancellationToken);
    }

    private async Task HandleMessageAsync(
        IChannel channel,
        BasicDeliverEventArgs args,
        CancellationToken cancellationToken)
    {
        var routingKey = args.RoutingKey;
        var body = Encoding.UTF8.GetString(args.Body.Span);

        try
        {
            _logger.LogDebug("Received event with routing key {RoutingKey}: {Body}", routingKey, body);

            var message = JsonSerializer.Deserialize<TransactionEventMessage>(body);
            if (message is null)
            {
                _logger.LogWarning("Received null or unparseable event on {RoutingKey}", routingKey);
                await AckAsync(channel, args);
                return;
            }

            using var scope = _scopeFactory.CreateScope();
            var notificationService = scope.ServiceProvider.GetRequiredService<NotificationService>();

            await DispatchNotificationsAsync(notificationService, message, routingKey);

            await AckAsync(channel, args);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error processing event on routing key {RoutingKey}", routingKey);
            await NackAsync(channel, args);
        }
    }

    private static async Task DispatchNotificationsAsync(
        NotificationService notificationService,
        TransactionEventMessage message,
        string routingKey)
    {
        switch (message.EventType)
        {
            case "created":
                await NotifyAsync(notificationService, message, "transaction.created",
                    "Transaction Created",
                    $"Your transaction {message.Reference} has been created. Please fund it to proceed.");
                break;

            case "funded":
                await NotifyAsync(notificationService, message, "transaction.funded",
                    "Transaction Funded",
                    $"Transaction {message.Reference} has been funded successfully.");
                break;

            case "in_progress":
                await NotifyAsync(notificationService, message, "transaction.in_progress",
                    "Delivery Started",
                    $"Seller has started delivery for transaction {message.Reference}.");
                break;

            case "delivered":
                await NotifyAsync(notificationService, message, "transaction.delivered",
                    "Item Delivered",
                    $"Transaction {message.Reference} has been marked as delivered. Please confirm receipt.");
                break;

            case "released":
                await NotifyAsync(notificationService, message, "transaction.released",
                    "Funds Released",
                    $"Funds for transaction {message.Reference} have been released.");
                break;

            case "cancelled":
                await NotifyAsync(notificationService, message, "transaction.cancelled",
                    "Transaction Cancelled",
                    $"Transaction {message.Reference} has been cancelled.");
                break;

            case "refunded":
                await NotifyAsync(notificationService, message, "transaction.refunded",
                    "Transaction Refunded",
                    $"Transaction {message.Reference} has been refunded.");
                break;

            case "disputed":
                await NotifyAsync(notificationService, message, "transaction.disputed",
                    "Transaction Disputed",
                    $"Transaction {message.Reference} has been disputed. An admin will review shortly.");
                break;

            default:
                break;
        }
    }

    private static async Task NotifyAsync(
        NotificationService notificationService,
        TransactionEventMessage message,
        string eventType,
        string subject,
        string body)
    {
        if (message.ActorId != Guid.Empty)
        {
            await notificationService.SendAsync(new SendNotificationCommand(
                message.ActorId, eventType, "in-app", message.ActorId.ToString(), subject, body));
        }
    }

    private async Task AckAsync(IChannel channel, BasicDeliverEventArgs args)
    {
        try
        {
            if (channel is { IsOpen: true })
                await channel.BasicAckAsync(args.DeliveryTag, multiple: false);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to ACK transaction message {DeliveryTag}", args.DeliveryTag);
        }
    }

    private async Task NackAsync(IChannel channel, BasicDeliverEventArgs args)
    {
        try
        {
            if (channel is { IsOpen: true })
                await channel.BasicNackAsync(args.DeliveryTag, multiple: false, requeue: true);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to NACK transaction message {DeliveryTag}", args.DeliveryTag);
        }
    }
}

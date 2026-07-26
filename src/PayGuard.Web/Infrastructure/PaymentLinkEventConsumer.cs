using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PayGuard.Notifications.Application;
using PayGuard.Notifications.Infrastructure;
using PayGuard.Shared.Events;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace PayGuard.Web.Infrastructure;

/// <summary>
/// Background service that subscribes to the payguard.events topic exchange
/// for payment-link lifecycle events (payment-link.created, payment-link.paid,
/// payment-link.viewed, payment-link.expired) and dispatches in-app notifications.
///
/// Uses the same reconnection pattern as TransactionEventConsumer.
/// </summary>
public class PaymentLinkEventConsumer : BackgroundService
{
    private readonly IConnection _connection;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<PaymentLinkEventConsumer> _logger;

    private const string ExchangeName = "payguard.events";
    private const string QueueName = "payguard.payment-links";
    private const string RoutingKey = "payment-link.#";

    private readonly TimeSpan _minRetryDelay;
    private static readonly TimeSpan MaxRetryDelay = TimeSpan.FromSeconds(60);
    private const double RetryBackoffMultiplier = 2.0;

    public PaymentLinkEventConsumer(
        IConnection connection,
        IServiceScopeFactory scopeFactory,
        ILogger<PaymentLinkEventConsumer> logger,
        TimeSpan? minRetryDelay = null)
    {
        _connection = connection;
        _scopeFactory = scopeFactory;
        _logger = logger;
        _minRetryDelay = minRetryDelay ?? TimeSpan.FromSeconds(5);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Payment link event consumer starting...");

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
                _logger.LogInformation("Payment link event consumer stopped");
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
        _logger.LogDebug("Setting up payment link consumer channel...");

        IChannel? channel = null;

        try
        {
            channel = await _connection.CreateChannelAsync(null, stoppingToken);

            await SetupChannelAsync(channel, stoppingToken);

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
                    _logger.LogWarning(ex, "Failed to close payment link consumer channel gracefully");
                }
            }
            channel?.Dispose();
        }
    }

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
            _logger.LogDebug("Received payment link event on {RoutingKey}: {Body}", routingKey, body);

            var message = JsonSerializer.Deserialize<PaymentLinkEventMessage>(body);
            if (message is null)
            {
                _logger.LogWarning("Received null or unparseable payment link event on {RoutingKey}", routingKey);
                await AckAsync(channel, args);
                return;
            }

            _logger.LogInformation(
                "Payment link event: {EventType} — Link={LinkId}, Seller={SellerId}, Amount={Amount}, Currency={Currency}",
                message.EventType, message.LinkId, message.SellerUserId, message.Amount, message.Currency);

            using var scope = _scopeFactory.CreateScope();
            var notificationService = scope.ServiceProvider.GetRequiredService<NotificationService>();

            await DispatchNotificationsAsync(notificationService, message);

            await AckAsync(channel, args);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error processing payment link event on routing key {RoutingKey}", routingKey);
            await NackAsync(channel, args);
        }
    }

    private static async Task DispatchNotificationsAsync(
        NotificationService notificationService,
        PaymentLinkEventMessage message)
    {
        string subject, body;
        Guid? targetUserId = null;

        switch (message.EventType)
        {
            case "payment-link.created":
                subject = "Payment Link Created";
                body = $"Your payment link of {message.Amount:N2} {message.Currency} has been created. Share it with your buyer.";
                targetUserId = message.SellerUserId;
                break;

            case "payment-link.viewed":
                // Views are informational — no notification needed
                return;

            case "payment-link.paid":
                subject = "Payment Received";
                body = $"Your payment link of {message.Amount:N2} {message.Currency} has been paid.";
                targetUserId = message.SellerUserId;
                break;

            case "payment-link.expired":
                subject = "Payment Link Expired";
                body = $"Your payment link of {message.Amount:N2} {message.Currency} has expired.";
                targetUserId = message.SellerUserId;
                break;

            default:
                return;
        }

        if (targetUserId.HasValue && targetUserId.Value != Guid.Empty)
        {
            await notificationService.SendAsync(new SendNotificationCommand(
                targetUserId.Value, message.EventType, "in-app",
                targetUserId.Value.ToString(), subject, body));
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
            _logger.LogWarning(ex, "Failed to ACK payment link message {DeliveryTag}", args.DeliveryTag);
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
            _logger.LogWarning(ex, "Failed to NACK payment link message {DeliveryTag}", args.DeliveryTag);
        }
    }
}

using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PayGuard.Payments.Infrastructure;
using PayGuard.Shared.Abstractions;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace PayGuard.Web.Infrastructure;

/// <summary>
/// Background service that subscribes to the <c>transaction.cancelled</c> event on the
/// payguard.events topic exchange and cancels the linked payment link for that transaction.
///
/// Why this exists: the lazy guard in PaymentLinksController (IsLinkedTransactionCancelled)
/// already protects the link's redeem/pay endpoints, but a cancelled transaction should also
/// actively flip the link to Cancelled so the seller's "my links" view stops showing it as
/// payable. Controller-driven cancels call PaymentLinkService.CancelLinkByTransactionAsync
/// directly; this consumer covers background auto-cancels (TransactionAutoCancelService),
/// which bypass the controller and publish transaction.cancelled instead.
///
/// Uses the same reconnection pattern as PaymentLinkEventConsumer.
/// </summary>
public class TransactionCancelledLinkConsumer : BackgroundService
{
    private readonly IConnection _connection;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<TransactionCancelledLinkConsumer> _logger;

    private const string ExchangeName = "payguard.events";
    private const string QueueName = "payguard.transaction-cancelled-links";
    private const string RoutingKey = "transaction.cancelled";

    private readonly TimeSpan _minRetryDelay;
    private static readonly TimeSpan MaxRetryDelay = TimeSpan.FromSeconds(60);
    private const double RetryBackoffMultiplier = 2.0;

    public TransactionCancelledLinkConsumer(
        IConnection connection,
        IServiceScopeFactory scopeFactory,
        ILogger<TransactionCancelledLinkConsumer> logger,
        TimeSpan? minRetryDelay = null)
    {
        _connection = connection;
        _scopeFactory = scopeFactory;
        _logger = logger;
        _minRetryDelay = minRetryDelay ?? TimeSpan.FromSeconds(5);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Transaction-cancelled link consumer starting...");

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
                _logger.LogInformation("Transaction-cancelled link consumer stopped");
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
        _logger.LogDebug("Setting up transaction-cancelled link consumer channel...");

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
                    _logger.LogWarning(ex, "Failed to close transaction-cancelled link consumer channel gracefully");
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
            _logger.LogDebug("Received event on {RoutingKey}: {Body}", routingKey, body);

            var message = JsonSerializer.Deserialize<TransactionEventMessage>(body);
            if (message is null)
            {
                _logger.LogWarning("Received null or unparseable event on {RoutingKey}", routingKey);
                await AckAsync(channel, args);
                return;
            }

            await ProcessMessageCoreAsync(message);
            await AckAsync(channel, args);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error processing event on routing key {RoutingKey}", routingKey);
            await NackAsync(channel, args);
        }
    }

    /// <summary>
    /// Pure message-handling core, separated from the RabbitMQ plumbing so it is unit-testable.
    /// Cancels the linked payment link for a cancelled transaction.
    ///
    /// Only <c>transaction.cancelled</c> needs handling here. A <c>transaction.refunded</c>
    /// event (a FUNDED transaction being cancelled) needs no bookkeeping: a funded escrow's
    /// payment link is already Paid (PaidAt set — the link is no longer actionable), and
    /// <see cref="PaymentLinkService.CancelLinkByTransactionAsync"/> is a documented no-op for
    /// paid links. Transactions funded outside a payment link have no link to begin with.
    /// </summary>
    internal async Task ProcessMessageCoreAsync(TransactionEventMessage message)
    {
        _logger.LogInformation(
            "Transaction cancelled: {Reference} ({TransactionId}) — cancelling linked payment link if any",
            message.Reference, message.TransactionId);

        using var scope = _scopeFactory.CreateScope();
        var paymentLinkService = scope.ServiceProvider.GetRequiredService<PaymentLinkService>();

        // Idempotent: no-op when the transaction has no link, the link is already
        // cancelled/expired, or it has been paid. Never throws on a failed cancel —
        // the lazy link guard still blocks access to the link regardless.
        var result = await paymentLinkService.CancelLinkByTransactionAsync(
            message.TransactionId,
            reason: "Linked escrow transaction was cancelled");

        if (result.IsFailure)
        {
            _logger.LogWarning(
                "Failed to cancel linked payment link for transaction {Reference} ({TransactionId}): {Error}",
                message.Reference, message.TransactionId, result.Error);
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
            _logger.LogWarning(ex, "Failed to ACK message {DeliveryTag}", args.DeliveryTag);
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
            _logger.LogWarning(ex, "Failed to NACK message {DeliveryTag}", args.DeliveryTag);
        }
    }
}

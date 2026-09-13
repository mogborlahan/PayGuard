using System.Reflection;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using PayGuard.Payments.Application;
using PayGuard.Payments.Infrastructure;
using PayGuard.Shared.Abstractions;
using PayGuard.Shared.Extensions;
using PayGuard.Web.Infrastructure;
using RabbitMQ.Client;
using Xunit;

namespace PayGuard.Web.Tests;

/// <summary>
/// Unit tests for <see cref="TransactionCancelledLinkConsumer"/>. The RabbitMQ plumbing is
/// mocked away; the tests drive the extracted <c>ProcessMessageCoreAsync</c> handler (invoked
/// via reflection, matching the pattern used in the Escrow test project) and verify the
/// consumer's contract: a transaction.cancelled event must cancel the linked payment link,
/// and a service failure must be logged, not rethrown (the queue ACKs either way and the lazy
/// link guard still protects the link).
/// </summary>
public class TransactionCancelledLinkConsumerTests
{
    private readonly Mock<PaymentLinkService> _linkService;

    public TransactionCancelledLinkConsumerTests()
    {
        _linkService = new Mock<PaymentLinkService>(
            Mock.Of<IPaymentLinkRepository>(),
            Mock.Of<IEventBus>(),
            Mock.Of<Microsoft.Extensions.Configuration.IConfiguration>(),
            new AdapterConfigurationProvider(_ => Task.FromResult<string?>(null)),
            Mock.Of<ILogger<PaymentLinkService>>(),
            null!); // optional PaymentLinksOptions (open-link opt-out, F-17)
    }

    private TransactionCancelledLinkConsumer CreateConsumer()
    {
        var services = new ServiceCollection();
        services.AddSingleton(_linkService.Object);
        var provider = services.BuildServiceProvider();

        return new TransactionCancelledLinkConsumer(
            Mock.Of<IConnection>(),
            provider.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<TransactionCancelledLinkConsumer>.Instance);
    }

    [Fact]
    public async Task CancelledMessage_CancelsLinkedLink_WithTransactionId()
    {
        var txnId = Guid.NewGuid();
        _linkService.Setup(s => s.CancelLinkByTransactionAsync(txnId, It.IsAny<string>()))
            .ReturnsAsync(Result.Success())
            .Verifiable();

        var consumer = CreateConsumer();

        await InvokeProcessMessageCoreAsync(consumer, new TransactionEventMessage(
            txnId, "REF-1", "cancelled", "AwaitingFunding", "Cancelled",
            1000m, "NGN", Guid.Empty, "Auto-cancelled", DateTime.UtcNow));

        _linkService.Verify(s => s.CancelLinkByTransactionAsync(txnId, It.IsAny<string>()), Times.Once);
    }

    [Fact]
    public async Task ServiceFailure_IsLoggedNotRethrown()
    {
        _linkService.Setup(s => s.CancelLinkByTransactionAsync(It.IsAny<Guid>(), It.IsAny<string>()))
            .ReturnsAsync(Result.Failure("database unavailable"));

        var consumer = CreateConsumer();

        // Must not throw — a failed link cancel must never poison the queue with a redelivery loop.
        await InvokeProcessMessageCoreAsync(consumer, new TransactionEventMessage(
            Guid.NewGuid(), "REF-2", "cancelled", "AwaitingFunding", "Cancelled",
            500m, "NGN", Guid.Empty, null, DateTime.UtcNow));

        _linkService.Verify(s => s.CancelLinkByTransactionAsync(It.IsAny<Guid>(), It.IsAny<string>()), Times.Once);
    }

    [Fact]
    public void CancelledEvent_JsonRoundTrips_WithDefaultSerializerOptions()
    {
        // RabbitMqEventBus publishes with default (PascalCase) System.Text.Json options and the
        // consumer deserializes with default options — verify a bus-produced body parses back
        // with all fields intact so the routing key and payload never disagree.
        var original = new TransactionEventMessage(
            Guid.NewGuid(), "REF-3", "cancelled", "AwaitingFunding", "Cancelled",
            2500m, "NGN", Guid.Empty, "Auto-cancelled: payment not received within timeline",
            DateTime.UtcNow);

        var body = JsonSerializer.Serialize(original);
        var parsed = JsonSerializer.Deserialize<TransactionEventMessage>(body);

        Assert.NotNull(parsed);
        Assert.Equal(original.TransactionId, parsed.TransactionId);
        Assert.Equal(original.Reference, parsed.Reference);
        Assert.Equal(original.EventType, parsed.EventType);
        Assert.Equal(original.FromStatus, parsed.FromStatus);
        Assert.Equal(original.ToStatus, parsed.ToStatus);
        Assert.Equal(original.Amount, parsed.Amount);
        Assert.Equal(original.Currency, parsed.Currency);
        Assert.Equal(original.Reason, parsed.Reason);
    }

    /// <summary>
    /// Drives the pure message handler without the RabbitMQ channel/args plumbing.
    /// </summary>
    private static Task InvokeProcessMessageCoreAsync(
        TransactionCancelledLinkConsumer consumer,
        TransactionEventMessage message)
    {
        var method = typeof(TransactionCancelledLinkConsumer).GetMethod(
            "ProcessMessageCoreAsync",
            BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.NotNull(method);

        var task = (Task)method.Invoke(consumer, new object[] { message })!;
        return task;
    }
}

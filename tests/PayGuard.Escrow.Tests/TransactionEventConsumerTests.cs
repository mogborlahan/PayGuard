using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Moq;
using PayGuard.Escrow.Infrastructure;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace PayGuard.Escrow.Tests;

public class TransactionEventConsumerTests
{
    private readonly Mock<IConnection> _connection;
    private readonly Mock<IServiceScopeFactory> _scopeFactory;
    private readonly Mock<ILogger<TransactionEventConsumer>> _logger;
    private static readonly TimeSpan TestRetryDelay = TimeSpan.FromMilliseconds(10);

    public TransactionEventConsumerTests()
    {
        _connection = new Mock<IConnection>();
        _scopeFactory = new Mock<IServiceScopeFactory>();
        _logger = new Mock<ILogger<TransactionEventConsumer>>();
    }

    /// <summary>
    /// The consumer's retry/restart work runs on a background task, so waiting a fixed
    /// interval flakes when the test host is busy (e.g. the parallel full-solution run).
    /// Polls until the condition holds instead, and fails with the observed state.
    /// </summary>
    private static async Task AssertEventuallyAsync(Func<bool> condition, string because)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (DateTime.UtcNow < deadline)
        {
            if (condition())
                return;
            await Task.Delay(10);
        }

        Assert.True(condition(), because);
    }

    private int CreateChannelAttempts =>
        _connection.Invocations.Count(i => i.Method.Name == nameof(IConnection.CreateChannelAsync));

    [Fact]
    public async Task ExecuteAsync_WhenCreateChannelFailsFirstAttempt_Retries()
    {
        var channel = new Mock<IChannel>(MockBehavior.Loose).Object;
        _connection.SetupSequence(c => c.CreateChannelAsync(
                It.IsAny<CreateChannelOptions?>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("RabbitMQ not ready"))
            .ReturnsAsync(channel);

        var consumer = new TransactionEventConsumer(
            _connection.Object, _scopeFactory.Object, _logger.Object,
            minRetryDelay: TestRetryDelay);

        await consumer.StartAsync(CancellationToken.None);

        await AssertEventuallyAsync(
            () => CreateChannelAttempts >= 2,
            $"expected the failed channel creation to be retried; attempts={CreateChannelAttempts}");

        await consumer.StopAsync(CancellationToken.None);

        _connection.Verify(c => c.CreateChannelAsync(
            It.IsAny<CreateChannelOptions?>(), It.IsAny<CancellationToken>()),
            Times.AtLeast(2));
    }

    [Fact]
    public async Task ExecuteAsync_WhenChannelShutsDown_RestartsConsumer()
    {
        var channel = new Mock<IChannel>(MockBehavior.Loose);
        channel.Setup(x => x.IsOpen).Returns(true);
        channel.Setup(x => x.Dispose());

        _connection.Setup(c => c.CreateChannelAsync(
                It.IsAny<CreateChannelOptions?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(channel.Object);

        var consumer = new TransactionEventConsumer(
            _connection.Object, _scopeFactory.Object, _logger.Object,
            minRetryDelay: TestRetryDelay);

        await consumer.StartAsync(CancellationToken.None);
        await Task.Delay(100);

        channel.Raise(x => x.ChannelShutdownAsync += null,
            channel.Object,
            new ShutdownEventArgs(ShutdownInitiator.Peer, 320, "Connection closed"));

        await AssertEventuallyAsync(
            () => CreateChannelAttempts >= 2,
            $"expected the consumer to restart after a channel shutdown; attempts={CreateChannelAttempts}");

        _connection.Verify(c => c.CreateChannelAsync(
            It.IsAny<CreateChannelOptions?>(), It.IsAny<CancellationToken>()),
            Times.AtLeast(2));

        await consumer.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task ExecuteAsync_WhenStopped_StopsGracefully()
    {
        var channel = new Mock<IChannel>(MockBehavior.Loose);
        channel.Setup(x => x.IsOpen).Returns(true);

        _connection.Setup(c => c.CreateChannelAsync(
                It.IsAny<CreateChannelOptions?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(channel.Object);

        var consumer = new TransactionEventConsumer(
            _connection.Object, _scopeFactory.Object, _logger.Object,
            minRetryDelay: TestRetryDelay);

        await consumer.StartAsync(CancellationToken.None);
        await Task.Delay(50);

        var stopTask = consumer.StopAsync(CancellationToken.None);
        var completed = await Task.WhenAny(stopTask, Task.Delay(TimeSpan.FromSeconds(2)));
        Assert.Equal(stopTask, completed);
    }
}

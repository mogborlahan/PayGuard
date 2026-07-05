using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Moq;
using PayGuard.Escrow.Abstractions;
using PayGuard.Escrow.Infrastructure;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace PayGuard.Escrow.Tests;

public class TransactionEventConsumerTests
{
    private readonly Mock<IConnection> _connection;
    private readonly Mock<IChannelSetup> _channelSetup;
    private readonly Mock<IServiceScopeFactory> _scopeFactory;
    private readonly Mock<ILogger<TransactionEventConsumer>> _logger;
    private static readonly TimeSpan TestRetryDelay = TimeSpan.FromMilliseconds(10);

    public TransactionEventConsumerTests()
    {
        _connection = new Mock<IConnection>();
        _channelSetup = new Mock<IChannelSetup>();
        _scopeFactory = new Mock<IServiceScopeFactory>();
        _logger = new Mock<ILogger<TransactionEventConsumer>>();
    }

    [Fact]
    public async Task ExecuteAsync_WhenCreateChannelFailsFirstAttempt_Retries()
    {
        var channel = new Mock<IChannel>(MockBehavior.Loose).Object;
        _connection.SetupSequence(c => c.CreateChannelAsync(
                It.IsAny<CreateChannelOptions?>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("RabbitMQ not ready"))
            .ReturnsAsync(channel);

        _channelSetup.Setup(s => s.SetupAsync(
                channel,
                It.IsAny<Func<IChannel, BasicDeliverEventArgs, Task>>(),
                It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var consumer = new TransactionEventConsumer(
            _connection.Object, _channelSetup.Object, _scopeFactory.Object, _logger.Object,
            minRetryDelay: TestRetryDelay);

        await consumer.StartAsync(CancellationToken.None);
        await Task.Delay(200);

        _connection.Verify(c => c.CreateChannelAsync(
            It.IsAny<CreateChannelOptions?>(), It.IsAny<CancellationToken>()),
            Times.AtLeast(2));

        await consumer.StopAsync(CancellationToken.None);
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

        _channelSetup.Setup(s => s.SetupAsync(
                channel.Object,
                It.IsAny<Func<IChannel, BasicDeliverEventArgs, Task>>(),
                It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var consumer = new TransactionEventConsumer(
            _connection.Object, _channelSetup.Object, _scopeFactory.Object, _logger.Object,
            minRetryDelay: TestRetryDelay);

        await consumer.StartAsync(CancellationToken.None);
        await Task.Delay(100);

        channel.Raise(x => x.ChannelShutdownAsync += null,
            channel.Object,
            new ShutdownEventArgs(ShutdownInitiator.Peer, 320, "Connection closed"));

        await Task.Delay(200);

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

        _channelSetup.Setup(s => s.SetupAsync(
                channel.Object,
                It.IsAny<Func<IChannel, BasicDeliverEventArgs, Task>>(),
                It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var consumer = new TransactionEventConsumer(
            _connection.Object, _channelSetup.Object, _scopeFactory.Object, _logger.Object,
            minRetryDelay: TestRetryDelay);

        await consumer.StartAsync(CancellationToken.None);
        await Task.Delay(50);

        var stopTask = consumer.StopAsync(CancellationToken.None);
        var completed = await Task.WhenAny(stopTask, Task.Delay(TimeSpan.FromSeconds(2)));
        Assert.Equal(stopTask, completed);
    }
}

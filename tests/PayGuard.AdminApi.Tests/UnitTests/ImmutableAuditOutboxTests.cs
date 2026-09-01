using PayGuard.Admin.Domain;

namespace PayGuard.AdminApi.Tests.UnitTests;

public sealed class ImmutableAuditOutboxTests
{
    [Fact]
    public void NewOutboxRow_IsPendingAndStartsAtZeroAttempts()
    {
        var audit = new AuditLog(Guid.NewGuid(), "POST /api/v1/test", "test", "1", "HTTP 200");
        var outbox = new ImmutableAuditOutbox(audit);

        Assert.Equal(audit.Id, outbox.AuditLogId);
        Assert.Equal(0, outbox.AttemptCount);
        Assert.Null(outbox.DeliveredAtUtc);
        Assert.True(outbox.IsPending(DateTime.UtcNow.AddSeconds(1)));
    }

    [Fact]
    public void MarkFailed_IncrementsAttemptsAndSchedulesRetry()
    {
        var audit = new AuditLog(Guid.NewGuid(), "POST", "test", "1");
        var outbox = new ImmutableAuditOutbox(audit);
        var before = DateTime.UtcNow;

        outbox.MarkFailed("immudb unavailable", before);

        Assert.Equal(1, outbox.AttemptCount);
        Assert.Equal("immudb unavailable", outbox.LastError);
        Assert.Null(outbox.DeliveredAtUtc);
        Assert.True(outbox.NextAttemptAtUtc > before);
        Assert.True(outbox.IsPending(outbox.NextAttemptAtUtc.AddSeconds(1)));
    }

    [Fact]
    public void MarkDelivered_CompletesRowAndClearsTransientFailure()
    {
        var audit = new AuditLog(Guid.NewGuid(), "POST", "test", "1");
        var outbox = new ImmutableAuditOutbox(audit);
        outbox.MarkFailed("temporary failure", DateTime.UtcNow);

        var deliveredAt = DateTime.UtcNow.AddMinutes(1);
        outbox.MarkDelivered(deliveredAt);

        Assert.Equal(deliveredAt, outbox.DeliveredAtUtc);
        Assert.Null(outbox.ClaimedAtUtc);
        Assert.Null(outbox.LastError);
        Assert.False(outbox.IsPending(DateTime.UtcNow.AddDays(1)));
    }

    [Fact]
    public void StaleClaim_CanBeReclaimedByWorker()
    {
        var audit = new AuditLog(Guid.NewGuid(), "POST", "test", "1");
        var outbox = new ImmutableAuditOutbox(audit);
        var claimedAt = DateTime.UtcNow.AddMinutes(-6);
        outbox.Claim(claimedAt);

        Assert.True(outbox.IsPending(DateTime.UtcNow));
    }
}

using PayGuard.Admin.Application;
using PayGuard.Admin.Domain;
using Xunit;

namespace PayGuard.Web.Tests.RepositoryTests;

public class ErrorEventTriageClassifierTests
{
    /// <summary>
    /// Builds an event anchored to its own (UtcNow) CreatedAt so time-to-fix
    /// arithmetic is deterministic without needing to set protected state.
    /// </summary>
    private static ErrorEvent Ev(
        string message,
        string? exceptionType = null,
        string? stackTrace = null,
        bool resolved = false,
        double fixedAfterHours = 0)
    {
        var e = new ErrorEvent(
            ErrorSource.AdminApi,
            ErrorCategory.Unknown,
            ErrorSeverity.Error,
            message,
            exceptionType: exceptionType,
            stackTrace: stackTrace);
        if (resolved)
            e.Resolve(Guid.NewGuid(), e.CreatedAt.AddHours(fixedAfterHours));
        return e;
    }

    [Fact]
    public void Summarize_ResolvedWithoutFixedAt_CountsAsFixedNotOpen()
    {
        // Events resolved before the FixedAt feature shipped have no fix date; they
        // must not be reported as open backlog nor inflate the average — they
        // contribute FixedCount only.
        var e = new ErrorEvent(
            ErrorSource.AdminApi,
            ErrorCategory.Unknown,
            ErrorSeverity.Error,
            "2201X: OFFSET must not be negative");
        e.Resolve(Guid.NewGuid());
        // Simulate a legacy row resolved before the FixedAt feature existed (the
        // domain method always stamps FixedAt; DB rows from that era have it NULL).
        typeof(ErrorEvent).GetProperty(nameof(ErrorEvent.FixedAt))!.SetValue(e, null);

        var result = ErrorEventTriageClassifier.Summarize(new[] { e });

        var group = Assert.Single(result);
        Assert.Equal("P2 negative-offset", group.Group);
        Assert.Equal(1, group.FixedCount);
        Assert.Equal(0, group.OpenCount);
        Assert.Null(group.AvgTimeToFixHours);
    }

    [Theory]
    [InlineData("Critical: AUDIT CHAIN INTEGRITY BREACH: 3,638 of 3,639 record(s) failed verification", "P1 audit-chain")]
    [InlineData("2201X: OFFSET must not be negative", "P2 negative-offset")]
    [InlineData("Failed executing DbCommand ... 28P01: password authentication failed for user \"payguard\"", "P3 db-cred-storm")]
    [InlineData("An error occurred using the connection to database 'payguard' on server 'tcp://postgres:5432'", "P3 db-cred-storm")]
    [InlineData("immudb health check exceeded 100s", "P4 immudb-stall")]
    [InlineData("Failed executing DbCommand ... 2201X: OFFSET must not be negative", "P2 negative-offset")]
    [InlineData("AddDisputeRulings ... relation \"dispute_rulings\" does not exist", "P5 migration-race")]
    [InlineData("An error occurred while iterating over the results of a query", "P6 ef-iteration")]
    [InlineData("Failed executing DbCommand ... \"UPDATE BreakGlassAccess SET Status = 1, ExpiredAt = @p0\"", "P12 break-glass-expiry")]
    [InlineData("42P01: relation \"breakglassaccess\" does not exist", "P12 break-glass-expiry")]
    [InlineData("Failed executing DbCommand ... some other failure", "P11 residual")]
    public void Classify_MapsStructuralSignaturesToGroups(string message, string expected)
    {
        Assert.Equal(expected, ErrorEventTriageClassifier.Classify(Ev(message)));
    }

    [Fact]
    public void Classify_UsesStackTraceForBreakGlassSignature()
    {
        var e = Ev(
            "Unhandled exception occurred (CorrelationId: \"b11b3ff198e84c87a8a7e6e40d23d095\")",
            stackTrace: "Npgsql.PostgresException (0x80004005): 42P01: relation \"breakglassaccess\" does not exist");

        Assert.Equal("P12 break-glass-expiry", ErrorEventTriageClassifier.Classify(e));
    }

    [Fact]
    public void KnownGroups_EndsWithP12BeforeResidual()
    {
        Assert.Equal(12, ErrorEventTriageClassifier.KnownGroups.Count);
        Assert.Equal("P12 break-glass-expiry", ErrorEventTriageClassifier.KnownGroups[^2]);
        Assert.Equal("P11 residual", ErrorEventTriageClassifier.KnownGroups[^1]);
    }

    [Theory]
    [InlineData("TypeError", "P7 mobile-typeerror")]
    [InlineData("FormatException", "P8 base64")]
    [InlineData("AlreadyClosedException", "P9 rabbitmq")]
    [InlineData("DbUpdateConcurrencyException", "P10 concurrency")]
    [InlineData("SomethingNew", "P11 residual")]
    public void Classify_ExceptionTypeFallbacks(string exceptionType, string expected)
    {
        Assert.Equal(expected, ErrorEventTriageClassifier.Classify(Ev("some message", exceptionType)));
    }

    [Fact]
    public void Classify_IsCaseInsensitiveOnMessageSignatures()
    {
        Assert.Equal("P1 audit-chain", ErrorEventTriageClassifier.Classify(Ev("audit chain integrity breach")));
        Assert.Equal("P4 immudb-stall", ErrorEventTriageClassifier.Classify(Ev("IMMUDB unavailable")));
    }

    [Fact]
    public void Summarize_AveragesFixedAtMinusCreatedAtPerGroup()
    {
        // Two P1 events fixed 96h and 120h after creation; one still open.
        var e1 = Ev("AUDIT CHAIN INTEGRITY BREACH: 9 of 4,100 failed", resolved: true, fixedAfterHours: 96);
        var e2 = Ev("AUDIT CHAIN INTEGRITY BREACH: another", resolved: true, fixedAfterHours: 120);
        var e3 = Ev("AUDIT CHAIN INTEGRITY BREACH: still open");
        // avg = (96 + 120) / 2 = 108h
        var groups = ErrorEventTriageClassifier.Summarize([e1, e2, e3]);

        var group = Assert.Single(groups);
        Assert.Equal("P1 audit-chain", group.Group);
        Assert.Equal(108, group.AvgTimeToFixHours!.Value, precision: 1);
        Assert.Equal(2, group.FixedCount);
        Assert.Equal(1, group.OpenCount);
    }

    [Fact]
    public void Summarize_OrdersGroupsByPriorityAndOmitsEmpty()
    {
        var p11 = Ev("mystery failure", exceptionType: "SomethingNew");
        var p2 = Ev("2201X: OFFSET must not be negative", resolved: true, fixedAfterHours: 10);
        var p1 = Ev("AUDIT CHAIN INTEGRITY BREACH", resolved: true, fixedAfterHours: 1);

        var groups = ErrorEventTriageClassifier.Summarize([p11, p2, p1]);

        Assert.Equal(3, groups.Count);
        Assert.Equal(["P1 audit-chain", "P2 negative-offset", "P11 residual"],
            groups.Select(g => g.Group).ToArray());
    }

    [Fact]
    public void Summarize_UnresolvedOnlyGroup_ReportsNullAverageWithOpenCount()
    {
        var open = Ev("balance of undefined", exceptionType: "TypeError");

        var groups = ErrorEventTriageClassifier.Summarize([open]);

        var group = Assert.Single(groups);
        Assert.Equal("P7 mobile-typeerror", group.Group);
        Assert.Null(group.AvgTimeToFixHours);
        Assert.Equal(0, group.FixedCount);
        Assert.Equal(1, group.OpenCount);
    }
}

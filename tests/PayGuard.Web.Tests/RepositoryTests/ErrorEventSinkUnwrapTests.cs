using System;
using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Moq;
using Npgsql;
using PayGuard.Admin.Domain;
using PayGuard.Admin.Infrastructure.Logging;
using Serilog.Core;
using Serilog.Events;
using Xunit;

namespace PayGuard.Web.Tests.RepositoryTests;

/// <summary>
/// P6 regression tests: EF Core wraps provider failures in an InvalidOperationException
/// ("An exception occurred while iterating over the results of a query…") that says
/// nothing about the actual fault. The error-event sink must surface the inner cause
/// (exception type, category, message) so triage classification matches the real
/// failure — the 130-event P6 backlog was mostly these wrappers around P2/P3 causes.
/// </summary>
public class ErrorEventSinkUnwrapTests
{
    private static (ErrorEventSink Sink, ConcurrentQueue<ErrorLogEntry> Queue) CreateSink()
    {
        var queue = new ConcurrentQueue<ErrorLogEntry>();
        var sink = new ErrorEventSink(queue, ErrorSource.WebApi);
        return (sink, queue);
    }

    private static LogEvent EmitError(ErrorEventSink sink, Exception exception, string message)
    {
        LogEvent? captured = null;
        // Capture the LogEvent through a decoy sink: the real sink needs a LogEvent,
        // which is easiest to produce by running it through the Serilog pipeline.
        var serilogLogger = new Serilog.LoggerConfiguration()
            .MinimumLevel.Is(Serilog.Events.LogEventLevel.Error)
            .WriteTo.Sink(new CaptureSink(e => captured = e))
            .WriteTo.Sink(sink)
            .CreateLogger();

        serilogLogger.Error(exception, message);
        return captured!;
    }

    private static void EmitErrorWithContext(
        ErrorEventSink sink, string sourceContext, string message)
    {
        var serilogLogger = new Serilog.LoggerConfiguration()
            .MinimumLevel.Is(Serilog.Events.LogEventLevel.Error)
            .WriteTo.Sink(sink)
            .CreateLogger()
            .ForContext("SourceContext", sourceContext);

        serilogLogger.Error(message);
    }

    [Fact]
    public void EfCommandCategory_MapsToDatabase()
    {
        Assert.Equal(
            ErrorCategory.Database,
            ErrorCategoryMapper.FromCategoryName("Microsoft.EntityFrameworkCore.Database.Command"));
    }

    [Fact]
    public void EfCommandFailureWithoutException_ClassifiesAsDatabase()
    {
        var (sink, queue) = CreateSink();

        EmitErrorWithContext(
            sink,
            "Microsoft.EntityFrameworkCore.Database.Command",
            "Failed executing DbCommand (\"1\"ms) [Parameters=[], CommandType='Text'] \"UPDATE BreakGlassAccess SET Status = 1\"");

        var entry = Assert.Single(queue);
        Assert.Equal(ErrorCategory.Database, entry.Category);
    }

    [Fact]
    public void EfCommandMessageWithoutMappedContext_ClassifiesAsDatabase()
    {
        var (sink, queue) = CreateSink();

        EmitErrorWithContext(
            sink,
            "Some.Unknown.Source",
            "Failed executing DbCommand (\"1\"ms) [Parameters=[], CommandType='Text'] \"UPDATE BreakGlassAccess SET Status = 1\"");

        var entry = Assert.Single(queue);
        Assert.Equal(ErrorCategory.Database, entry.Category);
    }

    [Fact]
    public void UnmappedMessageWithoutException_RemainsUnknown()
    {
        var (sink, queue) = CreateSink();

        EmitErrorWithContext(sink, "Some.Unknown.Source", "Something unknown happened");

        var entry = Assert.Single(queue);
        Assert.Equal(ErrorCategory.Unknown, entry.Category);
    }

    [Fact]
    public void EfQueryIterationWrapper_InnerPostgresCauseSurfaces()
    {
        var (sink, queue) = CreateSink();
        var inner = new PostgresException("2201X: OFFSET must not be negative", "2201X", "53400", "SELECT 1 OFFSET -10");
        var wrapper = new InvalidOperationException(
            "An exception occurred while iterating over the results of a query for context type 'PayGuard.Escrow.Infrastructure.EscrowDbContext'.",
            inner);

        EmitError(sink, wrapper, "query failed");

        var entry = Assert.Single(queue);
        Assert.Equal("PostgresException", entry.ExceptionType);
        Assert.Contains("OFFSET must not be negative", entry.Message);
        Assert.DoesNotContain("iterating over the results", entry.Message);
    }

    [Fact]
    public void EfQueryIterationWrapper_RecursesThroughNestedWrappers()
    {
        var (sink, queue) = CreateSink();
        var inner = new PostgresException("42703: column t.DeliveryFee does not exist", "42703", "53400", "SELECT 1");
        var middle = new InvalidOperationException(
            "An exception occurred while iterating over the results of a query for context type 'X'.", inner);
        var outer = new InvalidOperationException(
            "An exception occurred while iterating over the results of a query for context type 'X'.", middle);

        EmitError(sink, outer, "query failed");

        var entry = Assert.Single(queue);
        Assert.Equal("PostgresException", entry.ExceptionType);
        Assert.Contains("DeliveryFee", entry.Message);
    }

    [Fact]
    public void OtherInvalidOperationException_IsNotUnwrapped()
    {
        var (sink, queue) = CreateSink();
        var inner = new PostgresException("boom", "XX000", "58000", "SELECT 1");
        var ex = new InvalidOperationException("Something else went wrong", inner);

        EmitError(sink, ex, "op failed");

        var entry = Assert.Single(queue);
        // Only the specific EF wrapper is unwrapped — genuine InvalidOperationExceptions
        // must keep their own identity (they map to CONFLICT/409 semantics).
        Assert.Equal("InvalidOperationException", entry.ExceptionType);
    }

    [Fact]
    public void PlainException_PassesThroughUnchanged()
    {
        var (sink, queue) = CreateSink();
        EmitError(sink, new PostgresException("connection refused", "08001", "08000", ""), "db down");

        var entry = Assert.Single(queue);
        Assert.Equal("PostgresException", entry.ExceptionType);
        // Non-wrapper exceptions keep the rendered log message as-is; the cause rides
        // in ExceptionType/StackTrace (only the EF wrapper path rewrites the message).
        Assert.Equal("db down", entry.Message);
    }

    private sealed class CaptureSink(Action<LogEvent> onEvent) : ILogEventSink
    {
        public void Emit(LogEvent logEvent) => onEvent(logEvent);
    }
}

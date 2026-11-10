using System.Collections.Concurrent;
using PayGuard.Admin.Domain;
using Serilog.Core;
using Serilog.Events;

namespace PayGuard.Admin.Infrastructure.Logging;

/// <summary>
/// A Serilog sink that captures every logged <see cref="LogEventLevel.Error"/> and
/// <see cref="LogEventLevel.Fatal"/> event and enqueues it as an <see cref="ErrorLogEntry"/>
/// for the <see cref="ErrorEventPersistWorker"/> to write to the admin error_events table.
///
/// Wired into the host Serilog configuration via <c>WriteTo.Sink(...)</c>, so every
/// <c>ILogger.LogError(...)</c>/<c>LogCritical(...)</c> across the app is captured — including
/// errors that individual controllers/background services catch themselves (which never reach
/// the global exception middleware).
/// </summary>
public sealed class ErrorEventSink : ILogEventSink
{
    private readonly ConcurrentQueue<ErrorLogEntry> _queue;
    private readonly ErrorSource _source;

    public ErrorEventSink(ConcurrentQueue<ErrorLogEntry> queue, ErrorSource source)
    {
        _queue = queue;
        _source = source;
    }

    public void Emit(LogEvent logEvent)
    {
        if (logEvent.Level < LogEventLevel.Error)
            return;

        var message = ImmuDbErrorEventStore.NormalizeMessage(logEvent.RenderMessage());
        if (string.IsNullOrWhiteSpace(message))
            return;

        // P6: EF Core wraps provider failures in an InvalidOperationException whose
        // message ("An exception occurred while iterating over the results of a query…")
        // says nothing about the actual fault — the inner exception carries the real
        // cause (e.g. the Postgres SQLSTATE). Surface the inner cause so classification
        // and triage membership match the actual fault, not the generic wrapper
        // (the 130-event P6 backlog was mostly these wrappers around P2/P3 causes).
        var exception = UnwrapQueryIterationWrapper(logEvent.Exception);
        if (exception is not null && !ReferenceEquals(exception, logEvent.Exception))
            message = ImmuDbErrorEventStore.NormalizeMessage(exception.Message);

        var severity = logEvent.Level == LogEventLevel.Fatal ? ErrorSeverity.Critical : ErrorSeverity.Error;

        // CorrelationId is enriched from LogContext by the CorrelationIdHelper middleware / Serilog enrichment.
        string? correlationId = null;
        if (logEvent.Properties.TryGetValue("CorrelationId", out var correlationValue))
            correlationId = StripQuotes(correlationValue.ToString());

        // SourceContext is the ILogger<T> category name, a useful signal for classification.
        string? sourceContext = null;
        if (logEvent.Properties.TryGetValue("SourceContext", out var sourceValue))
            sourceContext = StripQuotes(sourceValue.ToString());

        var category = exception is not null
            ? ErrorCategoryMapper.FromException(exception)
            : ErrorCategoryMapper.FromCategoryName(sourceContext) ?? ErrorCategory.Unknown;

        if (category == ErrorCategory.Unknown
            && message.StartsWith("Failed executing DbCommand", StringComparison.OrdinalIgnoreCase))
        {
            category = ErrorCategory.Database;
        }

        var entry = new ErrorLogEntry(
            _source,
            severity,
            category,
            message,
            exception?.GetType().Name,
            exception?.ToString(),
            correlationId,
            sourceContext);

        _queue.Enqueue(entry);
    }

    private static Exception? UnwrapQueryIterationWrapper(Exception? exception)
    {
        if (exception is null)
            return null;

        if (exception is InvalidOperationException
            && exception.Message.StartsWith(
                "An exception occurred while iterating over the results of a query",
                StringComparison.OrdinalIgnoreCase)
            && exception.InnerException is not null)
        {
            return UnwrapQueryIterationWrapper(exception.InnerException);
        }

        return exception;
    }

    private static string? StripQuotes(string? value)
    {
        if (string.IsNullOrEmpty(value)) return null;
        return value.StartsWith("\"") && value.EndsWith("\"") && value.Length >= 2
            ? value[1..^1]
            : value;
    }
}
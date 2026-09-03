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

        var severity = logEvent.Level == LogEventLevel.Fatal ? ErrorSeverity.Critical : ErrorSeverity.Error;

        // CorrelationId is enriched from LogContext by the CorrelationIdHelper middleware / Serilog enrichment.
        string? correlationId = null;
        if (logEvent.Properties.TryGetValue("CorrelationId", out var correlationValue))
            correlationId = StripQuotes(correlationValue.ToString());

        // SourceContext is the ILogger<T> category name, a useful signal for classification.
        string? sourceContext = null;
        if (logEvent.Properties.TryGetValue("SourceContext", out var sourceValue))
            sourceContext = StripQuotes(sourceValue.ToString());

        var category = logEvent.Exception is not null
            ? ErrorCategoryMapper.FromException(logEvent.Exception)
            : ErrorCategoryMapper.FromCategoryName(sourceContext) ?? ErrorCategory.Unknown;

        var entry = new ErrorLogEntry(
            _source,
            severity,
            category,
            message,
            logEvent.Exception?.GetType().Name,
            logEvent.Exception?.ToString(),
            correlationId,
            sourceContext);

        _queue.Enqueue(entry);
    }

    private static string? StripQuotes(string? value)
    {
        if (string.IsNullOrEmpty(value)) return null;
        return value.StartsWith("\"") && value.EndsWith("\"") && value.Length >= 2
            ? value[1..^1]
            : value;
    }
}
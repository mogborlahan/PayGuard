using System.Text.RegularExpressions;

namespace PayGuard.Admin.Application;

/// <summary>
/// Classifies error events into the triage priority groups defined in
/// <c>docs/operations/ERROR_EVENTS_TRIAGE.md</c> and computes per-group average
/// time-to-fix from the <see cref="Domain.ErrorEvent.FixedAt"/> column.
///
/// The predicates here are the <em>durable</em> structural subset of the doc's
/// classifier SQL: the date-anchored branches in that SQL exist only to split
/// the one-time 09-07/09-14 incident backlog (P3 vs P4) and are deliberately
/// not reproduced here — this classifier must keep working for future events.
/// Keep both in sync when new groups are added to the triage doc.
/// </summary>
public static partial class ErrorEventTriageClassifier
{
    /// <summary>P1 — audit hash-chain integrity breach (Critical).</summary>
    private const string P1 = "P1 audit-chain";
    /// <summary>P2 — negative OFFSET pagination bug.</summary>
    private const string P2 = "P2 negative-offset";
    /// <summary>P3 — DB credential/availability storm + worker fallout.</summary>
    private const string P3 = "P3 db-cred-storm";
    /// <summary>P4 — immudb availability problems.</summary>
    private const string P4 = "P4 immudb-stall";
    /// <summary>P5 — migration bootstrap races.</summary>
    private const string P5 = "P5 migration-race";
    /// <summary>P6 — EF query-iteration failures.</summary>
    private const string P6 = "P6 ef-iteration";
    /// <summary>P7 — mobile TypeError crashes.</summary>
    private const string P7 = "P7 mobile-typeerror";
    /// <summary>P8 — base64 FormatException on credential input.</summary>
    private const string P8 = "P8 base64";
    /// <summary>P9 — RabbitMQ connection drops.</summary>
    private const string P9 = "P9 rabbitmq";
    /// <summary>P10 — expected optimistic-concurrency conflicts.</summary>
    private const string P10 = "P10 concurrency";
    /// <summary>P12 — break-glass expiry update failures.</summary>
    private const string P12 = "P12 break-glass-expiry";
    /// <summary>P11 — everything else.</summary>
    private const string P11 = "P11 residual";

    /// <summary>Display order matching the triage doc's priority order.</summary>
    public static readonly IReadOnlyList<string> KnownGroups =
    [
        P1, P2, P3, P4, P5, P6, P7, P8, P9, P10, P12, P11
    ];

    [GeneratedRegex(@"\b28P01\b")]
    private static partial Regex PgAuthFailed();

    /// <summary>
    /// Assigns an error event to its triage priority group. Order matters:
    /// the most specific structural signature wins (same spirit as the doc's
    /// CASE ordering, minus the incident-window branches).
    /// </summary>
    public static string Classify(Domain.ErrorEvent e)
    {
        var message = e.Message ?? string.Empty;
        var stackTrace = e.StackTrace ?? string.Empty;
        var exceptionType = e.ExceptionType ?? string.Empty;

        if (message.Contains("AUDIT CHAIN", StringComparison.OrdinalIgnoreCase))
            return P1;
        if (message.Contains("OFFSET must not", StringComparison.OrdinalIgnoreCase))
            return P2;
        if (message.Contains("dispute_rulings", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("AddDisputeRulings", StringComparison.OrdinalIgnoreCase))
            return P5;
        if (PgAuthFailed().IsMatch(message) ||
            message.Contains("using the connection to database", StringComparison.OrdinalIgnoreCase))
            return P3;
        if (message.Contains("immudb", StringComparison.OrdinalIgnoreCase))
            return P4;
        if (message.Contains("iterating over the results", StringComparison.OrdinalIgnoreCase))
            return P6;
        if (exceptionType == "TypeError")
            return P7;
        if (exceptionType == "FormatException")
            return P8;
        if (exceptionType == "AlreadyClosedException")
            return P9;
        if (exceptionType == "DbUpdateConcurrencyException")
            return P10;
        if (HasBreakGlassSignature(message) || HasBreakGlassSignature(stackTrace))
            return P12;
        return P11;
    }

    private static bool HasBreakGlassSignature(string text) =>
        text.Contains("UPDATE BreakGlassAccess", StringComparison.OrdinalIgnoreCase) ||
        text.Contains(
            "relation \"breakglassaccess\" does not exist",
            StringComparison.OrdinalIgnoreCase);

    /// <summary>One triage group's time-to-fix aggregate.</summary>
    public sealed record TimeToFixGroup(
        string Group,
        // Mean of (FixedAt − CreatedAt) over resolved events in the group; null when none.
        double? AvgTimeToFixHours,
        // Resolved events contributing to the average.
        int FixedCount,
        // Still-unresolved events in the group (the live backlog).
        int OpenCount);

    /// <summary>Aggregates events into per-group time-to-fix stats, in priority order (groups with no data omitted).</summary>
    public static IReadOnlyList<TimeToFixGroup> Summarize(IEnumerable<Domain.ErrorEvent> events)
    {
        var buckets = new Dictionary<string, (double TotalHours, int Fixed, int Open, int WithFixDate)>();
        foreach (var e in events)
        {
            var group = Classify(e);
            if (!buckets.TryGetValue(group, out var b))
                b = (0, 0, 0, 0);

            if (e.IsResolved)
            {
                // Fixed = every resolved event. The average includes only rows that
                // carry a FixedAt — events resolved before the FixedAt feature shipped
                // have no true fix date and must not skew the average, but they are
                // still fixed and must not be reported as open backlog.
                var withFixDate = e.FixedAt.HasValue ? 1 : 0;
                var hours = e.FixedAt.HasValue ? (e.FixedAt.Value - e.CreatedAt).TotalHours : 0;
                b = (b.TotalHours + hours, b.Fixed + 1, b.Open, b.WithFixDate + withFixDate);
            }
            else
                b = (b.TotalHours, b.Fixed, b.Open + 1, b.WithFixDate);

            buckets[group] = b;
        }

        return KnownGroups
            .Where(buckets.ContainsKey)
            .Select(g =>
            {
                var (total, fixedCount, open, withFixDate) = buckets[g];
                return new TimeToFixGroup(
                    g,
                    withFixDate > 0 ? total / withFixDate : null,
                    fixedCount,
                    open);
            })
            .ToList();
    }
}

using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using PayGuard.Admin.Domain;

namespace PayGuard.Admin.Infrastructure;

/// <summary>
/// Immutable, append-only store for system error events, backed by immudb.
/// <para>
/// Every error event captured anywhere in the system (Web API, Admin API, Mobile,
/// background services) is appended here as a tamper-proof row — this is the store
/// the admin "Error Events" section reads from.
/// </para>
/// <para>
/// Because immudb is append-only, the "status" of an event (Open → Fixed) is NOT a
/// mutable column: confirming a fix appends a row to <c>error_event_status_changes</c>
/// (event, status, admin who confirmed, note, timestamp). The latest status per event
/// is derived by joining that history.
/// </para>
/// <para>
/// Uses the built-in immudb REST API (served on the web port, e.g. 8080):
///   POST {base}/api/v2/authorization/session/open  → { "sessionID": "..." }
///   POST {base}/api/v2/db/sqlexec                  (header: sessionID) → DDL/DML
///   POST {base}/api/v2/db/sqlquery                 (header: sessionID) → SELECTs that return rows
/// (sqlquery is the row-returning endpoint — sqlexec only returns transaction metadata.)
/// </para>
/// <para>
/// Fails gracefully — never throws. On any failure (unreachable, bad session, parse
/// error) callers fall back to the PostgreSQL error_events mirror.
/// </para>
/// </summary>
public sealed class ImmuDbErrorEventStore : IDisposable
{
    private readonly ILogger<ImmuDbErrorEventStore> _logger;
    private readonly HttpClient _http;
    private readonly string _baseUrl;
    private readonly string _username;
    private readonly string _password;
    private readonly string _database;

    private volatile bool _initialized;
    private string? _sessionId;
    private readonly SemaphoreSlim _initGate = new(1, 1);

    public ImmuDbErrorEventStore(
        IConfiguration configuration,
        ILogger<ImmuDbErrorEventStore> logger,
        IHttpClientFactory httpClientFactory)
    {
        _logger = logger;
        _http = httpClientFactory.CreateClient("ImmuDb");

        var baseUrl = configuration.GetValue<string>("ImmuDb:BaseUrl");
        if (string.IsNullOrWhiteSpace(baseUrl))
        {
            var host = configuration.GetValue<string>("ImmuDb:ServerUrl") ?? "localhost";
            var webPort = configuration.GetValue<int?>("ImmuDb:WebPort") ?? 8080;
            baseUrl = $"http://{host}:{webPort}";
        }
        _baseUrl = baseUrl.TrimEnd('/');

        _username = configuration.GetValue<string>("ImmuDb:Username") ?? "immudb";
        _password = configuration.GetValue<string>("ImmuDb:Password") ?? "immudb_dev";
        _database = configuration.GetValue<string>("ImmuDb:Database") ?? "defaultdb";
    }

    /// <summary>True once the immudb session is open and the error_events schema exists.</summary>
    public bool IsAvailable => _initialized;

    /// <summary>Max event rows returned per page query (defensive cap).</summary>
    public const int MaxPageSize = 200;

    private const string SqlExecPath = "/api/v2/db/sqlexec";
    private const string SqlQueryPath = "/api/v2/db/sqlquery";

    // Fixed SELECT column order — the response parser maps values positionally.
    private const string EventColumns =
        "event_id, created_at, source, category, severity, message, " +
        "exception_type, stack_trace, correlation_id, user_id, http_status, metadata";

    private const string StatusColumns = "event_id, status, changed_by, note, changed_at, fixed_at";

    // ── Writes (append-only) ─────────────────────────────────────────

    /// <summary>Appends a single error event to immudb (best-effort, never throws).</summary>
    public Task AppendAsync(ErrorEvent errorEvent) =>
        AppendBatchAsync(new[] { errorEvent });

    /// <summary>
    /// Appends a batch of error events to immudb in one multi-row INSERT.
    /// Best-effort: any failure is logged at Warning and swallowed so the caller's
    /// PostgreSQL write is never rolled back because immudb is down.
    /// </summary>
    public async Task AppendBatchAsync(IReadOnlyList<ErrorEvent> events, CancellationToken cancellationToken = default)
    {
        if (events.Count == 0) return;

        try
        {
            if (!await EnsureReadyAsync(cancellationToken)) return;

            var values = string.Join(", ", events.Select(BuildEventValues));
            var sql = $"INSERT INTO error_events ({EventColumns}) VALUES {values}";

            if (await ExecSqlAsync(sql, cancellationToken)) return;

            // Session may have expired — re-authenticate once and retry.
            _logger.LogInformation("immudb error-event write rejected, re-authenticating session...");
            _initialized = false;
            _sessionId = null;
            if (await EnsureReadyAsync(cancellationToken) && await ExecSqlAsync(sql, cancellationToken))
                return;

            _logger.LogWarning("Failed to append {Count} error event(s) to immudb error_events", events.Count);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to append {Count} error event(s) to immudb error_events", events.Count);
        }
    }

    /// <summary>
    /// Appends an immutable status change (e.g. Open → Fixed) for an error event.
    /// "Fixed" may only be appended by an admin confirming the fix (changedBy is the
    /// admin id). Best-effort, never throws.
    /// </summary>
    public async Task AppendStatusChangeAsync(
        Guid eventId,
        string status,
        Guid? changedBy,
        string? note,
        DateTime? fixedAt = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            if (!await EnsureReadyAsync(cancellationToken)) return;

            var ts = FormatTimestamp(DateTime.UtcNow);
            var changedByValue = changedBy.HasValue ? $"'{changedBy}'" : "NULL";
            // fixedAt records when the fix actually landed (vs changed_at = when the
            // status was recorded) so time-to-fix survives batch-triaged backlogs.
            var fixedAtValue = fixedAt.HasValue ? $"'{FormatTimestamp(fixedAt.Value)}'" : "NULL";
            var sql = "INSERT INTO error_event_status_changes (event_id, status, changed_by, note, changed_at, fixed_at) " +
                      $"VALUES ('{eventId}', '{ImmuDbAuditService.SanitizeSqlString(status)}', " +
                      $"{changedByValue}, " +
                      $"{FormatNullableString(note)}, '{ts}', {fixedAtValue})";

            if (await ExecSqlAsync(sql, cancellationToken)) return;

            _initialized = false;
            _sessionId = null;
            if (await EnsureReadyAsync(cancellationToken) && await ExecSqlAsync(sql, cancellationToken))
                return;

            _logger.LogWarning("Failed to append status change {Status} for error event {EventId} to immudb", status, eventId);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to append status change {Status} for error event {EventId} to immudb", status, eventId);
        }
    }

    // ── Reads (query the immutable store) ────────────────────────────

    /// <summary>
    /// Queries the immutable error_events table with the same filters as the admin
    /// Error Events list. Returns null when immudb is unavailable/errored (caller
    /// falls back to the PostgreSQL mirror). TotalCount reflects all matching rows.
    /// </summary>
    public async Task<ImmuDbErrorEventQueryResult?> QueryAsync(
        int skip,
        int take,
        ErrorSeverity? minSeverity = null,
        ErrorSource? source = null,
        ErrorCategory? category = null,
        bool? unresolvedOnly = null,
        DateTime? fromDate = null,
        DateTime? toDate = null,
        bool? fixedOnly = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            if (!await EnsureReadyAsync(cancellationToken)) return null;

            take = Math.Clamp(take, 1, MaxPageSize);
            skip = Math.Max(skip, 0);

            var where = BuildWhereClause(minSeverity, source, category, unresolvedOnly, fromDate, toDate, fixedOnly);

            var items = await ExecQueryAsync(
                $"SELECT {EventColumns} FROM error_events WHERE {where} ORDER BY id DESC LIMIT {take} OFFSET {skip}",
                cancellationToken);

            var total = await ExecCountAsync(
                $"SELECT COUNT(*) FROM error_events WHERE {where}",
                cancellationToken);

            var rows = (items ?? []).Select(MapEventRow).Where(r => r is not null).Cast<ImmuDbErrorEventRow>().ToList();

            if (rows.Count == 0 && (items is null || total is null))
                return null; // query failed (distinct from "no events yet")

            return new ImmuDbErrorEventQueryResult(rows, total ?? 0);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to query immudb error_events");
            return null;
        }
    }

    /// <summary>Count of error events matching the filters. Null on immudb failure.</summary>
    public async Task<int?> CountAsync(
        bool? unresolvedOnly = null,
        ErrorSeverity? minSeverity = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            if (!await EnsureReadyAsync(cancellationToken)) return null;
            var where = BuildWhereClause(minSeverity, null, null, unresolvedOnly, null, null, null);
            return await ExecCountAsync($"SELECT COUNT(*) FROM error_events WHERE {where}", cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to count immudb error_events");
            return null;
        }
    }

    /// <summary>Full row for a single error event (including stack trace). Null when missing or immudb unavailable.</summary>
    public async Task<ImmuDbErrorEventRow?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        try
        {
            if (!await EnsureReadyAsync(cancellationToken)) return null;

            var rows = await ExecQueryAsync(
                $"SELECT {EventColumns} FROM error_events WHERE event_id = '{id}' LIMIT 1",
                cancellationToken);
            return rows is { Count: > 0 } ? MapEventRow(rows[0]) : null;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to load error event {EventId} from immudb", id);
            return null;
        }
    }

    /// <summary>
    /// Latest status change per event for the given event ids. Empty when immudb is
    /// unavailable (caller treats every event as Open, mirroring the PostgreSQL path).
    /// </summary>
    public async Task<IReadOnlyDictionary<Guid, ImmuDbStatusChange>> GetStatusChangesAsync(
        IReadOnlyCollection<Guid> eventIds,
        CancellationToken cancellationToken = default)
    {
        var result = new Dictionary<Guid, ImmuDbStatusChange>();
        if (eventIds.Count == 0) return result;

        try
        {
            if (!await EnsureReadyAsync(cancellationToken)) return result;

            // immudb's IN list is limited; chunk to stay well under any limit.
            foreach (var chunk in Chunk(eventIds.Distinct().ToList(), 150))
            {
                var ids = string.Join(", ", chunk.Select(id => $"'{id}'"));
                var rows = await ExecQueryAsync(
                    $"SELECT {StatusColumns} FROM error_event_status_changes WHERE event_id IN ({ids}) ORDER BY id ASC",
                    cancellationToken);
                if (rows is null) continue;

                foreach (var row in rows)
                {
                    var change = MapStatusChange(row);
                    if (change is null) continue;
                    // ORDER BY id ASC + overwrite → keeps the LAST change per event.
                    result[change.EventId] = change;
                }
            }

            return result;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to load immudb error-event status changes");
            return result;
        }
    }

    /// <summary>Events created within the window (for trend aggregation). Null on immudb failure.</summary>
    public async Task<IReadOnlyList<ImmuDbErrorEventRow>?> GetForTrendsAsync(
        DateTime fromDate,
        CancellationToken cancellationToken = default)
    {
        try
        {
            if (!await EnsureReadyAsync(cancellationToken)) return null;

            var rows = await ExecQueryAsync(
                $"SELECT {EventColumns} FROM error_events WHERE created_at >= '{FormatTimestamp(fromDate)}' ORDER BY id ASC LIMIT 50000",
                cancellationToken);
            return rows is null
                ? null
                : rows.Select(MapEventRow).Where(r => r is not null).Cast<ImmuDbErrorEventRow>().ToList();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to load immudb error_events for trends");
            return null;
        }
    }

    // ── SQL building ─────────────────────────────────────────────────

    private static string BuildWhereClause(
        ErrorSeverity? minSeverity,
        ErrorSource? source,
        ErrorCategory? category,
        bool? unresolvedOnly,
        DateTime? fromDate,
        DateTime? toDate,
        bool? fixedOnly = null)
    {
        var conditions = new List<string>();

        if (minSeverity.HasValue)
        {
            // Severity is stored as a string; minSeverity → IN (all severities ≥ it).
            var levels = Enum.GetValues<ErrorSeverity>()
                .Where(s => s >= minSeverity.Value)
                .Select(s => $"'{s}'");
            conditions.Add($"severity IN ({string.Join(", ", levels)})");
        }

        if (source.HasValue)
            conditions.Add($"source = '{source.Value}'");

        if (category.HasValue)
            conditions.Add($"category = '{category.Value}'");

        if (unresolvedOnly == true)
        {
            // Open = no 'Fixed' status appended yet (status history is append-only).
            conditions.Add("NOT EXISTS (SELECT 1 FROM error_event_status_changes sc " +
                           "WHERE sc.event_id = error_events.event_id AND sc.status = 'Fixed')");
        }

        if (fixedOnly == true)
        {
            // Fixed = the LATEST status change for the event is 'Fixed' (a fix was
            // confirmed and not subsequently reopened). Mirrors the derived status the
            // list rows show.
            conditions.Add("EXISTS (SELECT 1 FROM error_event_status_changes sc " +
                           "WHERE sc.event_id = error_events.event_id AND sc.status = 'Fixed' " +
                           "AND NOT EXISTS (SELECT 1 FROM error_event_status_changes sc2 " +
                           "WHERE sc2.event_id = sc.event_id AND sc2.id > sc.id))");
        }
        else if (fixedOnly == false)
        {
            conditions.Add("NOT EXISTS (SELECT 1 FROM error_event_status_changes sc " +
                           "WHERE sc.event_id = error_events.event_id AND sc.status = 'Fixed' " +
                           "AND NOT EXISTS (SELECT 1 FROM error_event_status_changes sc2 " +
                           "WHERE sc2.event_id = sc.event_id AND sc2.id > sc.id))");
        }

        if (fromDate.HasValue)
            conditions.Add($"created_at >= '{FormatTimestamp(fromDate.Value)}'");

        if (toDate.HasValue)
            conditions.Add($"created_at <= '{FormatTimestamp(toDate.Value)}'");

        return conditions.Count == 0 ? "1=1" : string.Join(" AND ", conditions);
    }

    private static string BuildEventValues(ErrorEvent e)
    {
        var message = NormalizeMessage(e.Message);
        return $"('{e.Id}', '{FormatTimestamp(e.CreatedAt)}', '{e.Source}', '{e.Category}', '{e.Severity}', " +
               $"'{ImmuDbAuditService.SanitizeSqlString(message)}', " +
               $"{FormatNullableString(e.ExceptionType)}, {FormatNullableString(e.StackTrace, 2000)}, " +
               $"{FormatNullableString(e.CorrelationId, 64)}, {FormatNullableString(e.UserId?.ToString())}, " +
               $"{e.HttpStatusCode?.ToString(CultureInfo.InvariantCulture) ?? "NULL"}, {FormatNullableString(e.Metadata, 2000)})";
    }

    /// <summary>
    /// Collapses a message to a single line and truncates it (with a trailing "…"/"...")
    /// so list cells stay compact. Full stack traces are stored separately.
    /// </summary>
    public static string NormalizeMessage(string? message, int maxLength = 512)
    {
        if (string.IsNullOrWhiteSpace(message)) return string.Empty;

        var singleLine = string.Join(' ', message.Split(
            new[] { "\r\n", "\r", "\n", "\t" },
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        singleLine = System.Text.RegularExpressions.Regex.Replace(singleLine, @"\s{2,}", " ");

        if (singleLine.Length <= maxLength) return singleLine;
        return singleLine[..Math.Max(0, maxLength - 3)] + "...";
    }

    private static string FormatNullableString(string? value, int maxLength = 512)
    {
        if (string.IsNullOrEmpty(value)) return "NULL";
        var truncated = value.Length <= maxLength ? value : value[..maxLength];
        return $"'{ImmuDbAuditService.SanitizeSqlString(truncated)}'";
    }

    private static string FormatTimestamp(DateTime utc)
        => utc.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    // ── Row mapping (positional — SELECT column order is fixed) ──────

    private static ImmuDbErrorEventRow? MapEventRow(IReadOnlyList<string?> values)
    {
        if (values.Count < 12) return null;
        if (!Guid.TryParse(values[0], out var id)) return null;

        Guid? userId = null;
        if (Guid.TryParse(values[9], out var parsedUserId)) userId = parsedUserId;

        return new ImmuDbErrorEventRow(
            id,
            ParseTimestamp(values[1]) ?? DateTime.UtcNow,
            values[2] ?? "Unknown",
            values[3] ?? "Unknown",
            values[4] ?? "Error",
            values[5] ?? string.Empty,
            values[6],
            values[7],
            values[8],
            userId,
            int.TryParse(values[10], out var status) ? status : null,
            values[11]);
    }

    private static ImmuDbStatusChange? MapStatusChange(IReadOnlyList<string?> values)
    {
        if (values.Count < 5) return null;
        if (!Guid.TryParse(values[0], out var eventId)) return null;

        Guid? changedBy = null;
        if (Guid.TryParse(values[2], out var parsedChangedBy)) changedBy = parsedChangedBy;

        // fixed_at is column 6; rows written before it existed yield NULL.
        DateTime? fixedAt = values.Count >= 6 ? ParseTimestamp(values[5]) : null;

        return new ImmuDbStatusChange(
            eventId,
            values[1] ?? "Open",
            changedBy,
            values[3],
            ParseTimestamp(values[4]) ?? DateTime.UtcNow,
            fixedAt);
    }

    private static DateTime? ParseTimestamp(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;

        // immudb round-trips TIMESTAMP columns as microseconds since the Unix epoch
        // (e.g. "1788435311000000"), even when written from a string literal.
        if (long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var epochMicros)
            && Math.Abs(epochMicros) > 100_000_000)
        {
            return DateTimeOffset.FromUnixTimeMilliseconds(epochMicros / 1000).UtcDateTime;
        }

        // Fallback: plain "yyyy-MM-dd HH:mm:ss" literals (legacy/mocked responses).
        return DateTime.TryParse(
            value,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out var parsed)
            ? parsed
            : null;
    }

    // ── REST plumbing ────────────────────────────────────────────────

    /// <summary>Runs a SELECT and returns rows as positional value lists. Null on failure.</summary>
    private async Task<List<List<string?>>?> ExecQueryAsync(string sql, CancellationToken cancellationToken)
    {
        var (ok, body) = await ExecSqlWithBodyAsync(sql, SqlQueryPath, cancellationToken);
        return ok ? ParseRows(body) : null;
    }

    /// <summary>Runs a COUNT(*) query and returns the scalar. Null on failure.</summary>
    private async Task<int?> ExecCountAsync(string sql, CancellationToken cancellationToken)
    {
        var (ok, body) = await ExecSqlWithBodyAsync(sql, SqlQueryPath, cancellationToken);
        if (!ok) return null;
        var rows = ParseRows(body);
        if (rows is null || rows.Count == 0 || rows[0].Count == 0)
            return 0;
        return int.TryParse(rows[0][0], out var count) ? count : null;
    }

    /// <summary>Posts a DDL/DML statement; returns success.</summary>
    private async Task<bool> ExecSqlAsync(string sql, CancellationToken cancellationToken)
        => (await ExecSqlWithBodyAsync(sql, SqlExecPath, cancellationToken)).Item1;

    private async Task<(bool Ok, string? Body)> ExecSqlWithBodyAsync(string sql, string endpoint, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, _baseUrl + endpoint)
        {
            Content = JsonContent.Create(new { sql })
        };
        request.Headers.TryAddWithoutValidation("sessionID", _sessionId);

        using var response = await _http.SendAsync(request, cancellationToken);
        if (response.IsSuccessStatusCode)
            return (true, await response.Content.ReadAsStringAsync(cancellationToken));

        if (response.StatusCode != System.Net.HttpStatusCode.Unauthorized)
            _logger.LogWarning("immudb SQL {Endpoint} returned {Status}", endpoint, response.StatusCode);
        return (false, null);
    }

    /// <summary>
    /// Extracts rows from an immudb SQL response. immudb's REST layer returns the
    /// SQLQueryResult protobuf as JSON — "rows" is an array of objects each with a
    /// "values" array. This parser also tolerates rows as plain arrays and a top-level
    /// "results" wrapper, and maps values positionally (we always SELECT fixed column
    /// order). Returns null when nothing parseable is found.
    /// </summary>
    internal static List<List<string?>>? ParseRows(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        // Find the first JSON array that looks like a row list.
        var rowsArray = FindRowsArray(root);
        if (!rowsArray.HasValue) return null;

        var rows = new List<List<string?>>();
        foreach (var rowElement in rowsArray.Value.EnumerateArray())
        {
            var values = ReadRowValues(rowElement);
            if (values is null) continue;
            rows.Add(values);
        }
        return rows;
    }

    private static JsonElement? FindRowsArray(JsonElement root)
    {
        // Shape A/B: { "results": [ { "rows": [...] } ] } — use first result's rows.
        if (root.ValueKind == JsonValueKind.Object)
        {
            if (root.TryGetProperty("results", out var results) && results.ValueKind == JsonValueKind.Array)
            {
                foreach (var result in results.EnumerateArray())
                {
                    if (result.ValueKind == JsonValueKind.Object && result.TryGetProperty("rows", out var r) && r.ValueKind == JsonValueKind.Array)
                        return r;
                    if (result.ValueKind == JsonValueKind.Array)
                        return result; // results[0] itself is the row array
                }
            }

            if (root.TryGetProperty("rows", out var topRows) && topRows.ValueKind == JsonValueKind.Array)
                return topRows;

            if (root.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array)
                return data;
        }

        if (root.ValueKind == JsonValueKind.Array)
            return root;

        return null;
    }

    private static List<string?>? ReadRowValues(JsonElement row)
    {
        // Shape 1: row = { "values": [...] }
        if (row.ValueKind == JsonValueKind.Object && row.TryGetProperty("values", out var values) && values.ValueKind == JsonValueKind.Array)
        {
            var list = new List<string?>();
            foreach (var v in values.EnumerateArray())
                list.Add(ConvertValue(v));
            return list;
        }

        // Shape 2: row is a plain JSON array
        if (row.ValueKind == JsonValueKind.Array)
        {
            var list = new List<string?>();
            foreach (var v in row.EnumerateArray())
                list.Add(ConvertValue(v));
            return list;
        }

        return null;
    }

    private static string? ConvertValue(JsonElement value)
    {
        if (value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            return null;
        if (value.ValueKind == JsonValueKind.String)
            return value.GetString();
        if (value.ValueKind == JsonValueKind.True)
            return "true";
        if (value.ValueKind == JsonValueKind.False)
            return "false";
        if (value.ValueKind == JsonValueKind.Number)
            return value.ToString();

        // immudb's sqlquery endpoint returns each cell as a single-key object keyed by
        // its SQL type, e.g. {"s":"Mobile"} (VARCHAR), {"n":"504"} (INTEGER),
        // {"ts":"1788435311000000"} (TIMESTAMP, microseconds since epoch),
        // {"b":true} (BOOLEAN), {"null":null}. Unwrap the inner scalar.
        if (value.ValueKind == JsonValueKind.Object)
        {
            var properties = value.EnumerateObject().ToList();
            if (properties.Count == 1)
                return properties[0].Name == "null" ? null : ConvertValue(properties[0].Value);
            return value.ToString(); // unexpected multi-key object — keep raw JSON
        }
        return value.ToString();
    }

    private async Task<bool> EnsureReadyAsync(CancellationToken cancellationToken)
    {
        if (_initialized) return true;

        await _initGate.WaitAsync(cancellationToken);
        try
        {
            if (_initialized) return true; // double-check after acquiring the gate

            // Open an immudb session (modern REST API).
            using var loginRequest = new HttpRequestMessage(
                HttpMethod.Post, $"{_baseUrl}/api/v2/authorization/session/open")
            {
                Content = JsonContent.Create(new { username = _username, password = _password, database = _database })
            };

            using var loginResponse = await _http.SendAsync(loginRequest, cancellationToken);
            if (!loginResponse.IsSuccessStatusCode)
            {
                _logger.LogWarning(
                    "immudb session open failed with status {Status} at {BaseUrl} — " +
                    "immutable error events will NOT be written until immudb is reachable",
                    loginResponse.StatusCode, _baseUrl);
                return false;
            }

            var loginResult = await loginResponse.Content.ReadFromJsonAsync<ImmuDbSessionResponse>(cancellationToken: cancellationToken);
            if (string.IsNullOrEmpty(loginResult?.SessionID))
            {
                _logger.LogWarning("immudb session open succeeded but no sessionID returned");
                return false;
            }
            _sessionId = loginResult.SessionID;

            await EnsureSchemaAsync(cancellationToken);

            _initialized = true;
            _logger.LogInformation("immudb error-event store initialized ({BaseUrl})", _baseUrl);
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to initialize immudb error-event store");
            return false;
        }
        finally
        {
            _initGate.Release();
        }
    }

    private async Task EnsureSchemaAsync(CancellationToken cancellationToken)
    {
        var createEvents = "CREATE TABLE IF NOT EXISTS error_events (" +
            "id INTEGER AUTO_INCREMENT, " +
            "event_id VARCHAR[36], " +
            "created_at TIMESTAMP, " +
            "source VARCHAR[32], " +
            "category VARCHAR[32], " +
            "severity VARCHAR[16], " +
            "message VARCHAR[512], " +
            "exception_type VARCHAR[200], " +
            "stack_trace VARCHAR[2000], " +
            "correlation_id VARCHAR[64], " +
            "user_id VARCHAR[36], " +
            "http_status INTEGER, " +
            "metadata VARCHAR[2000], " +
            "PRIMARY KEY id" +
            ")";
        var createStatuses = "CREATE TABLE IF NOT EXISTS error_event_status_changes (" +
            "id INTEGER AUTO_INCREMENT, " +
            "event_id VARCHAR[36], " +
            "status VARCHAR[16], " +
            "changed_by VARCHAR[36], " +
            "note VARCHAR[500], " +
            "changed_at TIMESTAMP, " +
            "fixed_at TIMESTAMP, " +
            "PRIMARY KEY id" +
            ")";

        if (!await ExecSqlAsync(createEvents, cancellationToken))
            _logger.LogWarning("immudb error_events table creation failed");
        if (!await ExecSqlAsync(createStatuses, cancellationToken))
            _logger.LogWarning("immudb error_event_status_changes table creation failed");
        // Deployments created before fixed_at existed: best-effort additive migration.
        if (!await ExecSqlAsync("ALTER TABLE error_event_status_changes ADD COLUMN fixed_at TIMESTAMP", cancellationToken))
            _logger.LogDebug("immudb error_event_status_changes.fixed_at already present or ALTER skipped");

        await ExecSqlAsync("CREATE INDEX IF NOT EXISTS ON error_events(event_id)", cancellationToken);
        await ExecSqlAsync("CREATE INDEX IF NOT EXISTS ON error_events(created_at)", cancellationToken);
        await ExecSqlAsync("CREATE INDEX IF NOT EXISTS ON error_events(severity)", cancellationToken);
        await ExecSqlAsync("CREATE INDEX IF NOT EXISTS ON error_events(source)", cancellationToken);
        await ExecSqlAsync("CREATE INDEX IF NOT EXISTS ON error_event_status_changes(event_id)", cancellationToken);
    }

    private static IEnumerable<List<T>> Chunk<T>(IReadOnlyList<T> source, int size)
    {
        for (var i = 0; i < source.Count; i += size)
            yield return source.Skip(i).Take(size).ToList();
    }

    private class ImmuDbSessionResponse
    {
        public string? SessionID { get; set; }
    }

    public void Dispose()
    {
        _http.Dispose();
        _initGate.Dispose();
        GC.SuppressFinalize(this);
    }
}

/// <summary>Query result from the immutable error-event store.</summary>
public sealed record ImmuDbErrorEventQueryResult(
    IReadOnlyList<ImmuDbErrorEventRow> Items,
    int TotalCount);

/// <summary>A row from the immutable error_events table.</summary>
public sealed record ImmuDbErrorEventRow(
    Guid EventId,
    DateTime CreatedAt,
    string Source,
    string Category,
    string Severity,
    string Message,
    string? ExceptionType,
    string? StackTrace,
    string? CorrelationId,
    Guid? UserId,
    int? HttpStatusCode,
    string? Metadata);

/// <summary>An append-only status change for an error event (e.g. Open → Fixed).</summary>
public sealed record ImmuDbStatusChange(
    Guid EventId,
    string Status,
    Guid? ChangedBy,
    string? Note,
    DateTime ChangedAt,
    // When the fix actually landed; null for Open rows and pre-column rows.
    DateTime? FixedAt = null);
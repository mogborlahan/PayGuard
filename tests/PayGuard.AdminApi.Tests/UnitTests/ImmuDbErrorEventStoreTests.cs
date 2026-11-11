using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using PayGuard.Admin.Domain;
using PayGuard.Admin.Infrastructure;

namespace PayGuard.AdminApi.Tests.UnitTests;

public class ImmuDbErrorEventStoreTests : IDisposable
{
    private readonly Mock<ILogger<ImmuDbErrorEventStore>> _loggerMock = new();
    private readonly IConfiguration _config;
    private readonly Mock<IHttpClientFactory> _httpClientFactoryMock = new();
    private readonly RecordingHttpHandler _handler = new();

    public ImmuDbErrorEventStoreTests()
    {
        _config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ImmuDb:BaseUrl"] = "http://localhost:8080",
                ["ImmuDb:Username"] = "immudb",
                ["ImmuDb:Password"] = "immudb_dev",
                ["ImmuDb:Database"] = "audit_db",
            })
            .Build();

        var client = new HttpClient(_handler)
        {
            BaseAddress = new Uri("http://localhost:8080")
        };
        _httpClientFactoryMock.Setup(f => f.CreateClient("ImmuDb"))
            .Returns(client);
    }

    public void Dispose() => _handler.Dispose();

    private ImmuDbErrorEventStore CreateStore() => new(
        _config, _loggerMock.Object, _httpClientFactoryMock.Object);

    /// <summary>Queues the session-open + schema-creation sequence every write/read starts with.</summary>
    private void QueueSchemaReady()
    {
        _handler.QueueJson(HttpStatusCode.OK, """{"sessionID":"session-1"}""");   // session open
        for (var i = 0; i < 8; i++)                                              // 2 CREATE TABLE + 5 CREATE INDEX + 1 ALTER (fixed_at additive migration)
            _handler.QueueJson(HttpStatusCode.OK, "{}");
    }

    private static ErrorEvent SampleEvent(string message = "Payment gateway timeout") => new(
        ErrorSource.Mobile,
        ErrorCategory.Payment,
        ErrorSeverity.Error,
        message,
        exceptionType: "HttpRequestException",
        stackTrace: "at MobileService.Call()",
        correlationId: "corr-123",
        userId: Guid.Parse("22222222-2222-2222-2222-222222222222"),
        httpStatusCode: 504,
        metadata: """{"screen":"checkout"}""");

    // ── Append ────────────────────────────────────────────────────

    [Fact]
    public async Task AppendBatchAsync_ShouldInsertMultiRowSqlWithEscapedValues()
    {
        QueueSchemaReady();
        _handler.QueueJson(HttpStatusCode.OK, "{}"); // INSERT

        var store = CreateStore();
        await store.AppendBatchAsync(new[] { SampleEvent() });

        var execBodies = _handler.SqlexecBodies;
        Assert.True(execBodies.Count >= 8, $"expected >= 8 sqlexec calls, got {execBodies.Count}");

        var insert = execBodies.Last();
        Assert.StartsWith("INSERT INTO error_events", insert);
        Assert.Contains("'Mobile'", insert);
        Assert.Contains("'Payment'", insert);
        Assert.Contains("'Payment gateway timeout'", insert);
        Assert.Contains("'HttpRequestException'", insert);
        Assert.Contains("'22222222-2222-2222-2222-222222222222'", insert);
        Assert.Contains("504", insert);
        Assert.Contains("audit_db", _handler.Bodies[0]); // session open targets the audit database
    }

    [Fact]
    public async Task AppendBatchAsync_ShouldEscapeSingleQuotesInMessage()
    {
        QueueSchemaReady();
        _handler.QueueJson(HttpStatusCode.OK, "{}"); // INSERT

        var store = CreateStore();
        await store.AppendBatchAsync(new[] { SampleEvent("O'Brien's payment failed") });

        var insert = _handler.SqlexecBodies.Last();
        Assert.Contains("O''Brien''s payment failed", insert);
    }

    [Fact]
    public async Task AppendBatchAsync_WhenImmuDbUnreachable_ShouldNotThrow()
    {
        _handler.QueueJson(HttpStatusCode.ServiceUnavailable, "unavailable");

        var store = CreateStore();
        var exception = await Record.ExceptionAsync(() =>
            store.AppendBatchAsync(new[] { SampleEvent() }));
        Assert.Null(exception);
        Assert.False(store.IsAvailable);
    }

    [Fact]
    public async Task AppendStatusChangeAsync_ShouldInsertFixedRecordWithAdminAndNote()
    {
        QueueSchemaReady();
        _handler.QueueJson(HttpStatusCode.OK, "{}"); // INSERT status change

        var store = CreateStore();
        var eventId = Guid.NewGuid();
        var adminId = Guid.NewGuid();
        await store.AppendStatusChangeAsync(eventId, "Fixed", adminId, "Root cause fixed in v1.2.3");

        var insert = _handler.SqlexecBodies.Last();
        Assert.StartsWith("INSERT INTO error_event_status_changes", insert);
        Assert.Contains("fixed_at", insert);
        Assert.Contains("'Fixed'", insert);
        Assert.Contains(adminId.ToString(), insert);
        Assert.Contains("Root cause fixed in v1.2.3", insert);
    }

    // ── Reads ─────────────────────────────────────────────────────

    [Fact]
    public async Task QueryAsync_ShouldParseRowsPositionallyAndReturnTotal()
    {
        QueueSchemaReady();
        // List SELECT response (proto JSON: rows → [{ values: [...] }])
        _handler.QueueJson(HttpStatusCode.OK, """
        {
          "columns": [
            {"name":"event_id","type":"VARCHAR","nullable":false},
            {"name":"created_at","type":"TIMESTAMP","nullable":false},
            {"name":"source","type":"VARCHAR","nullable":false},
            {"name":"category","type":"VARCHAR","nullable":false},
            {"name":"severity","type":"VARCHAR","nullable":false},
            {"name":"message","type":"VARCHAR","nullable":false},
            {"name":"exception_type","type":"VARCHAR","nullable":true},
            {"name":"stack_trace","type":"VARCHAR","nullable":true},
            {"name":"correlation_id","type":"VARCHAR","nullable":true},
            {"name":"user_id","type":"VARCHAR","nullable":true},
            {"name":"http_status","type":"INTEGER","nullable":true},
            {"name":"metadata","type":"VARCHAR","nullable":true}
          ],
          "rows": [
            {"values":["33333333-3333-3333-3333-333333333333","2026-09-03 10:00:00","Mobile","Payment","Error","Payment gateway timeout","HttpRequestException","at X()",null,null,504,null]}
          ]
        }
        """);
        // COUNT response
        _handler.QueueJson(HttpStatusCode.OK, """
        { "columns": [{"name":"c","type":"INTEGER","nullable":false}], "rows": [{"values":[1]}] }
        """);

        var store = CreateStore();
        var result = await store.QueryAsync(0, 50);

        Assert.NotNull(result);
        Assert.Equal(1, result!.TotalCount);
        var item = Assert.Single(result.Items);
        Assert.Equal(Guid.Parse("33333333-3333-3333-3333-333333333333"), item.EventId);
        Assert.Equal("Mobile", item.Source);
        Assert.Equal("Payment", item.Category);
        Assert.Equal("Payment gateway timeout", item.Message);
        Assert.Equal("HttpRequestException", item.ExceptionType);
        Assert.Equal(504, item.HttpStatusCode);
        Assert.Equal(new DateTime(2026, 9, 3, 10, 0, 0, DateTimeKind.Unspecified), item.CreatedAt);
    }

    [Fact]
    public async Task QueryAsync_WhenCountFails_ReturnsNullSoCallerFallsBackToPostgres()
    {
        QueueSchemaReady();
        _handler.QueueJson(HttpStatusCode.OK, """
        {
          "rows": [
            {"values":["66666666-6666-6666-6666-666666666666","2026-09-03 10:00:00","Mobile","Payment","Error","Payment gateway timeout",null,null,null,null,504,null]}
          ]
        }
        """);
        _handler.QueueJson(HttpStatusCode.InternalServerError, """{"error":"correlated count unsupported"}""");

        var store = CreateStore();
        var result = await store.QueryAsync(0, 50);

        Assert.Null(result);
    }

    [Fact]
    public async Task GetStatusChangesAsync_ShouldReturnLatestChangePerEvent()
    {
        QueueSchemaReady();
        _handler.QueueJson(HttpStatusCode.OK, """
        {
          "rows": [
            {"values":["44444444-4444-4444-4444-444444444444","Open","11111111-1111-1111-1111-111111111111","acknowledged","2026-09-03 11:00:00"]},
            {"values":["44444444-4444-4444-4444-444444444444","Fixed","11111111-1111-1111-1111-111111111111","confirmed in v1.2.3","2026-09-03 12:00:00"]}
          ]
        }
        """);

        var store = CreateStore();
        var eventId = Guid.Parse("44444444-4444-4444-4444-444444444444");
        var changes = await store.GetStatusChangesAsync(new[] { eventId });

        Assert.True(changes.ContainsKey(eventId));
        Assert.Equal("Fixed", changes[eventId].Status); // last change wins
        Assert.Equal("confirmed in v1.2.3", changes[eventId].Note);
    }

    // ── ParseRows (shape tolerance) ───────────────────────────────

    [Fact]
    public async Task QueryAsync_ShouldUnwrapTypedCellValuesAndEpochMicrosecondTimestamps()
    {
        // immudb's sqlquery endpoint returns each cell as a single-key typed object
        // ({"s":...} VARCHAR, {"n":...} INTEGER, {"ts":...} TIMESTAMP in µs since epoch,
        // {"null":null}, {"b":true}). The store must unwrap those cells.
        QueueSchemaReady();
        _handler.QueueJson(HttpStatusCode.OK, """
        {
          "columns": [],
          "rows": [
            {"values":[
              {"s":"55555555-5555-5555-5555-555555555555"},
              {"ts":"1788435311000000"},
              {"s":"Mobile"},
              {"s":"Payment"},
              {"s":"Error"},
              {"s":"Gateway timeout"},
              {"s":"HttpRequestException"},
              {"null":null},
              {"null":null},
              {"null":null},
              {"n":504},
              {"null":null}
            ]}
          ]
        }
        """);
        _handler.QueueJson(HttpStatusCode.OK, """
        { "columns": [], "rows": [{"values":[{"n":1}]}] }
        """);

        var store = CreateStore();
        var result = await store.QueryAsync(0, 50);

        Assert.NotNull(result);
        Assert.Equal(1, result!.TotalCount);
        var item = Assert.Single(result.Items);
        Assert.Equal(Guid.Parse("55555555-5555-5555-5555-555555555555"), item.EventId);
        Assert.Equal("Mobile", item.Source);
        Assert.Equal(504, item.HttpStatusCode);
        Assert.Equal(new DateTime(2026, 9, 3, 11, 35, 11, DateTimeKind.Utc), item.CreatedAt);
    }

    [Fact]
    public void ParseRows_ShouldUnwrapTypedValueCells()
    {
        var json = """
        { "rows": [ { "values": [ {"s":"Mobile"}, {"n":504}, {"ts":"1788435311000000"}, {"null":null}, {"b":true} ] } ] }
        """;
        var rows = ImmuDbErrorEventStore.ParseRows(json);
        Assert.NotNull(rows);
        Assert.Equal("Mobile", rows![0][0]);
        Assert.Equal("504", rows[0][1]);
        Assert.Equal("1788435311000000", rows[0][2]);
        Assert.Null(rows[0][3]);
        Assert.Equal("true", rows[0][4]);
    }

    [Fact]
    public void ParseRows_ShouldHandlePlainArrayRows()
    {
        var json = """{ "rows": [ ["a","b"], ["c","d"] ] }""";
        var rows = ImmuDbErrorEventStore.ParseRows(json);
        Assert.NotNull(rows);
        Assert.Equal(2, rows!.Count);
        Assert.Equal("a", rows[0][0]);
        Assert.Equal("d", rows[1][1]);
    }

    [Fact]
    public void ParseRows_ShouldHandleResultsWrapper()
    {
        var json = """{ "results": [ { "rows": [ {"values":["x","y"]} ] } ] }""";
        var rows = ImmuDbErrorEventStore.ParseRows(json);
        Assert.NotNull(rows);
        Assert.Equal("x", rows![0][0]);
    }

    [Fact]
    public void ParseRows_ShouldReturnNullForNonRowJson()
    {
        Assert.Null(ImmuDbErrorEventStore.ParseRows("{}"));
        Assert.Null(ImmuDbErrorEventStore.ParseRows(null));
        Assert.Null(ImmuDbErrorEventStore.ParseRows(""));
    }

    [Fact]
    public void NormalizeMessage_ShouldCollapseNewlinesAndTruncateWithEllipsis()
    {
        Assert.Equal("Line one Line two", ImmuDbErrorEventStore.NormalizeMessage("Line one\r\nLine two"));
        Assert.Equal("A B", ImmuDbErrorEventStore.NormalizeMessage("A  B"));
        var longMessage = new string('x', 600);
        var normalized = ImmuDbErrorEventStore.NormalizeMessage(longMessage);
        Assert.Equal(512, normalized.Length);
        Assert.EndsWith("...", normalized);
    }
}

/// <summary>HttpMessageHandler that records request bodies and serves queued JSON responses.</summary>
public sealed class RecordingHttpHandler : DelegatingHandler, IDisposable
{
    private readonly Queue<HttpResponseMessage> _queue = new();
    private readonly List<string> _bodies = new();
    private readonly List<string> _paths = new();
    private bool _disposed;

    public IReadOnlyList<string> Bodies => _bodies;
    public IReadOnlyList<string> Paths => _paths;

    /// <summary>SQL statements posted to /api/v2/db/sqlexec (in order), unwrapped from the JSON envelope.</summary>
    public List<string> SqlexecBodies
        => _paths.Select((p, i) => (p, i))
            .Where(x => x.p.Contains("/api/v2/db/sqlexec"))
            .Select(x => ExtractSql(_bodies[x.i]))
            .ToList();

    private static string ExtractSql(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            return doc.RootElement.GetProperty("sql").GetString() ?? body;
        }
        catch
        {
            return body;
        }
    }

    public void QueueJson(HttpStatusCode statusCode, string json)
    {
        _queue.Enqueue(new HttpResponseMessage(statusCode)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        });
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var path = request.RequestUri?.PathAndQuery ?? "?";
        var body = request.Content?.ReadAsStringAsync(cancellationToken).GetAwaiter().GetResult() ?? "";
        _paths.Add(path);
        _bodies.Add(body);

        var response = _queue.TryDequeue(out var queued)
            ? queued
            : new HttpResponseMessage(HttpStatusCode.OK);
        return Task.FromResult(response);
    }

    public new void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
            _queue.Clear();
            base.Dispose();
        }
    }
}
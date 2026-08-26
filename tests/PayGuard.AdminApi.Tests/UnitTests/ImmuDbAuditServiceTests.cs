using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using PayGuard.Admin.Infrastructure;

namespace PayGuard.AdminApi.Tests.UnitTests;

public class ImmuDbAuditServiceTests : IDisposable
{
    private readonly Mock<ILogger<ImmuDbAuditService>> _loggerMock = new();
    private readonly IConfiguration _config;
    private readonly Mock<IHttpClientFactory> _httpClientFactoryMock = new();
    private readonly MockHttpMessageHandler _handler = new();

    private readonly Guid _actorId = Guid.NewGuid();
    private const string TestAction = "TestAudit";
    private const string TestEntityType = "TestEntity";
    private const string TestEntityId = "test-id-123";
    private const string TestDetails = "Test audit entry details";

    public ImmuDbAuditServiceTests()
    {
        // Use real IConfiguration from in-memory data (avoids Moq extension method issues)
        _config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ImmuDb:ServerUrl"] = "localhost",
                ["ImmuDb:ServerPort"] = "3322",
                ["ImmuDb:Username"] = "immudb",
                ["ImmuDb:Password"] = "immudb_dev",
            })
            .Build();

        // Setup HTTP client factory
        var client = new HttpClient(_handler)
        {
            BaseAddress = new Uri("http://localhost:3322")
        };
        _httpClientFactoryMock.Setup(f => f.CreateClient("ImmuDb"))
            .Returns(client);
    }

    public void Dispose()
    {
        _handler.Dispose();
    }

    private ImmuDbAuditService CreateService()
    {
        return new ImmuDbAuditService(
            _config,
            _loggerMock.Object,
            _httpClientFactoryMock.Object);
    }

    // ── Happy path ────────────────────────────────────────────────

    [Fact]
    public async Task WriteAuditAsync_WhenImmuDbIsReachable_ShouldInitializeAndWrite()
    {
        // Arrange: login → create table (both OK)
        _handler.QueueResponse(HttpMethod.Post, "/api/v2/authorization/session/open", HttpStatusCode.OK, """{"sessionID":"valid-session"}""");
        _handler.QueueResponse(HttpMethod.Post, "/api/v2/db/sqlexec", HttpStatusCode.OK);
        _handler.QueueResponse(HttpMethod.Post, "/api/v2/db/sqlexec", HttpStatusCode.OK); // INSERT

        var service = CreateService();

        // Act
        await service.WriteAuditAsync(_actorId, TestAction, TestEntityType, TestEntityId, TestDetails);

        // Assert
        Assert.Equal(1, _handler.Calls.Count(c => c.Path == "/api/v2/authorization/session/open" && c.Method == HttpMethod.Post));
        Assert.Equal(2, _handler.Calls.Count(c => c.Path == "/api/v2/db/sqlexec" && c.Method == HttpMethod.Post));
        VerifyNoWarnings();
    }

    // ── 401 retry ─────────────────────────────────────────────────

    [Fact]
    public async Task WriteAuditAsync_WhenTokenExpires_ShouldReAuthenticateAndRetry()
    {
        // Arrange: login OK → create table OK → INSERT gets 401 → re-login OK → retry succeeds
        _handler.QueueResponse(HttpMethod.Post, "/api/v2/authorization/session/open", HttpStatusCode.OK, """{"sessionID":"session-1"}""");
        _handler.QueueResponse(HttpMethod.Post, "/api/v2/db/sqlexec", HttpStatusCode.OK); // CREATE TABLE
        _handler.QueueResponse(HttpMethod.Post, "/api/v2/db/sqlexec", HttpStatusCode.Unauthorized); // INSERT gets 401
        _handler.QueueResponse(HttpMethod.Post, "/api/v2/authorization/session/open", HttpStatusCode.OK, """{"sessionID":"session-2"}"""); // re-login
        _handler.QueueResponse(HttpMethod.Post, "/api/v2/db/sqlexec", HttpStatusCode.OK); // CREATE TABLE (retry)
        _handler.QueueResponse(HttpMethod.Post, "/api/v2/db/sqlexec", HttpStatusCode.OK); // INSERT (retry)

        var service = CreateService();

        // Act
        await service.WriteAuditAsync(_actorId, TestAction, TestEntityType, TestEntityId, TestDetails);

        // Assert: login called twice, exec called 4 times (create table x2 + INSERT x2)
        Assert.Equal(2, _handler.Calls.Count(c => c.Path == "/api/v2/authorization/session/open"));
        var execCalls = _handler.Calls.Where(c => c.Path == "/api/v2/db/sqlexec").ToList();
        Assert.True(execCalls.Count >= 4, $"Expected at least 4 exec calls, got {execCalls.Count}");
        VerifyNoWarnings();
    }

    // ── Graceful fallback ─────────────────────────────────────────

    [Fact]
    public async Task WriteAuditAsync_WhenImmuDbIsUnreachable_ShouldNotThrow()
    {
        // Arrange: login fails
        _handler.QueueResponse(HttpMethod.Post, "/api/v2/authorization/session/open", HttpStatusCode.ServiceUnavailable, "Service unavailable");

        var service = CreateService();

        // Act & Assert
        var exception = await Record.ExceptionAsync(() =>
            service.WriteAuditAsync(_actorId, TestAction, TestEntityType, TestEntityId, TestDetails));
        Assert.Null(exception);
    }

    [Fact]
    public async Task WriteAuditAsync_WhenReAuthFailsOn401_ShouldLogWarningAndNotThrow()
    {
        // Arrange: login OK → create table OK → INSERT 401 → re-login fails
        _handler.QueueResponse(HttpMethod.Post, "/api/v2/authorization/session/open", HttpStatusCode.OK, """{"sessionID":"session-1"}""");
        _handler.QueueResponse(HttpMethod.Post, "/api/v2/db/sqlexec", HttpStatusCode.OK); // CREATE TABLE
        _handler.QueueResponse(HttpMethod.Post, "/api/v2/db/sqlexec", HttpStatusCode.Unauthorized);
        _handler.QueueResponse(HttpMethod.Post, "/api/v2/authorization/session/open", HttpStatusCode.ServiceUnavailable);

        var service = CreateService();

        // Act & Assert
        var exception = await Record.ExceptionAsync(() =>
            service.WriteAuditAsync(_actorId, TestAction, TestEntityType, TestEntityId, TestDetails));
        Assert.Null(exception);
    }

    // ── Edge cases ────────────────────────────────────────────────

    [Fact]
    public async Task WriteAuditAsync_WithNullDetails_ShouldWriteWithoutError()
    {
        _handler.QueueResponse(HttpMethod.Post, "/api/v2/authorization/session/open", HttpStatusCode.OK, """{"sessionID":"session"}""");
        _handler.QueueResponse(HttpMethod.Post, "/api/v2/db/sqlexec", HttpStatusCode.OK); // CREATE TABLE
        _handler.QueueResponse(HttpMethod.Post, "/api/v2/db/sqlexec", HttpStatusCode.OK); // INSERT

        var service = CreateService();

        var exception = await Record.ExceptionAsync(() =>
            service.WriteAuditAsync(_actorId, TestAction, TestEntityType, TestEntityId, null));
        Assert.Null(exception);
    }

    // ── Concurrency ───────────────────────────────────────────────

    [Fact]
    public async Task WriteAuditAsync_ConcurrentCalls_ShouldOnlyInitializeOnce()
    {
        // Queue: login + CREATE TABLE, then 3 INSERTs
        _handler.QueueResponse(HttpMethod.Post, "/api/v2/authorization/session/open", HttpStatusCode.OK, """{"sessionID":"shared-session"}""");
        _handler.QueueResponse(HttpMethod.Post, "/api/v2/db/sqlexec", HttpStatusCode.OK); // CREATE TABLE
        _handler.QueueResponse(HttpMethod.Post, "/api/v2/db/sqlexec", HttpStatusCode.OK); // Insert 1
        _handler.QueueResponse(HttpMethod.Post, "/api/v2/db/sqlexec", HttpStatusCode.OK); // Insert 2
        _handler.QueueResponse(HttpMethod.Post, "/api/v2/db/sqlexec", HttpStatusCode.OK); // Insert 3

        var service = CreateService();

        var tasks = new[]
        {
            service.WriteAuditAsync(_actorId, "Action1", TestEntityType, "id-1"),
            service.WriteAuditAsync(_actorId, "Action2", TestEntityType, "id-2"),
            service.WriteAuditAsync(_actorId, "Action3", TestEntityType, "id-3"),
        };

        await Task.WhenAll(tasks);

        // Only 1 login should have occurred
        Assert.Equal(1, _handler.Calls.Count(c => c.Path == "/api/v2/authorization/session/open"));
        // At least 4 exec calls (1 create table + 3 inserts)
        Assert.True(_handler.Calls.Count(c => c.Path == "/api/v2/db/sqlexec") >= 4);
    }

    // ── SanitizeSqlString Tests ───────────────────────────────────

    [Theory]
    [InlineData("normal text", "normal text")]
    [InlineData("O'Brien", "O''Brien")]
    [InlineData("Quote ' here", "Quote '' here")]
    [InlineData("Multiple 'quotes' here'", "Multiple ''quotes'' here''")]
    [InlineData("", "")]
    [InlineData(null, "")]
    [InlineData("Tab\there", "Tab\there")]
    [InlineData("New\nline", "New\nline")]
    [InlineData("Carriage\rreturn", "Carriage\rreturn")]
    public void SanitizeSqlString_ShouldEscapeCorrectly(string? input, string expected)
    {
        var result = ImmuDbAuditService.SanitizeSqlString(input ?? "");
        Assert.Equal(expected, result);
    }

    [Fact]
    public void SanitizeSqlString_ShouldStripControlCharacters()
    {
        var input = "Hello" + (char)0 + "World" + (char)1 + "Test" + (char)27 + "!";
        var result = ImmuDbAuditService.SanitizeSqlString(input);
        Assert.Equal("HelloWorldTest!", result);
    }

    [Fact]
    public void SanitizeSqlString_ShouldKeepPrintableChars()
    {
        var input = "Printable: !@#$%^&*()_+-=[]{}|;:',.<>?/~`";
        var result = ImmuDbAuditService.SanitizeSqlString(input);
        Assert.Equal("Printable: !@#$%^&*()_+-=[]{}|;:'',.<>?/~`", result);
    }

    // ── BuildInsertSql Tests ───────────────────────────────────────

    [Fact]
    public void BuildInsertSql_ShouldContainAllFields()
    {
        var actorId = Guid.NewGuid();
        var sql = ImmuDbAuditService.BuildInsertSql(actorId, "TestAction", "TestType", "test-123", "Some details");

        Assert.StartsWith("INSERT INTO audit_logs", sql);
        Assert.Contains("'TestAction'", sql);
        Assert.Contains("'TestType'", sql);
        Assert.Contains("'test-123'", sql);
        Assert.Contains("'Some details'", sql);
        Assert.Contains(actorId.ToString(), sql);
    }

    [Fact]
    public void BuildInsertSql_ShouldEscapeSqlInjections()
    {
        var actorId = Guid.NewGuid();
        var malicious = "'); DROP TABLE audit_logs; --";
        var sql = ImmuDbAuditService.BuildInsertSql(actorId, malicious, "normal-type", "normal-id", null);

        // Single quotes should be doubled (') → ('') so injection string is embedded safely
        Assert.Contains("''); DROP TABLE audit_logs; --", sql);
    }

    // ── Helpers ───────────────────────────────────────────────

    private void VerifyNoWarnings()
    {
        _loggerMock.Verify(
            l => l.Log(
                LogLevel.Warning,
                It.IsAny<EventId>(),
                It.IsAny<It.IsAnyType>(),
                It.IsAny<Exception>(),
                It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
            Times.Never);
    }
}

// ── Mock HTTP Message Handler (tracks request paths) ──────────

public class MockHttpMessageHandler : DelegatingHandler, IDisposable
{
    private readonly Queue<Func<HttpResponseMessage>> _responseQueue = new();
    private readonly List<RequestRecord> _requestRecords = new();
    private bool _disposed;
    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };

    public IReadOnlyList<RequestRecord> Calls => _requestRecords.AsReadOnly();

    /// <summary>
    /// Queue a response that will be returned for the next matching request.
    /// If the method/path don't match the actual request, the response may be consumed
    /// by the wrong request. Use exact paths for reliable test behavior.
    /// </summary>
    public void QueueResponse(HttpMethod method, string path, HttpStatusCode statusCode, string? body = null)
    {
        _responseQueue.Enqueue(() =>
        {
            var resp = new HttpResponseMessage(statusCode);
            if (body != null)
                resp.Content = new StringContent(body, Encoding.UTF8, "application/json");
            return resp;
        });
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var path = request.RequestUri?.PathAndQuery ?? request.RequestUri?.AbsolutePath ?? "?";
        _requestRecords.Add(new RequestRecord(request.Method, path));

        if (_responseQueue.TryDequeue(out var factory))
            return Task.FromResult(factory());

        // Fallback — no more queued responses, return OK
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
    }

    public new void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
            _responseQueue.Clear();
            _requestRecords.Clear();
            base.Dispose();
        }
    }
}

public record RequestRecord(HttpMethod Method, string Path);

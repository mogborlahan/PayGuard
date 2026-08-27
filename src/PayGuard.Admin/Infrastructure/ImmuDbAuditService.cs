using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using System.Net.Http.Headers;
using System.Net.Http.Json;

namespace PayGuard.Admin.Infrastructure;

/// <summary>
/// Immutable audit logger backed by immudb.
/// <para>
/// Uses the built-in immudb REST API (served by the web server on container port 8080):
///   POST {base}/api/v2/authorization/session/open  → { "sessionID": "..." }
///   POST {base}/api/v2/db/sqlexec                  (header: sessionID) → execute SQL
/// </para>
/// <para>
/// NOTE: the legacy `/v1/immurestproxy/*` paths belonged to immugw, a separate
/// proxy component that is NOT shipped in the codenotary/immudb image. The old
/// integration silently failed against every deployment for this reason.
/// </para>
/// <para>
/// Records every admin operation as an append-only, tamper-proof entry.
/// Falls back gracefully to ILogger if immudb is unreachable.
/// Intended to be registered as a SINGLETON so the session token is reused across
/// requests (the previous scoped registration re-ran login + CREATE TABLE per request).
/// </para>
/// </summary>
public class ImmuDbAuditService : IDisposable
{
    private readonly ILogger<ImmuDbAuditService> _logger;
    private readonly HttpClient _http;
    private readonly string _baseUrl;
    private readonly string _username;
    private readonly string _password;
    private readonly string _database;

    private volatile bool _initialized;
    private string? _sessionId;
    private readonly SemaphoreSlim _initGate = new(1, 1);

    public ImmuDbAuditService(
        IConfiguration configuration,
        ILogger<ImmuDbAuditService> logger,
        IHttpClientFactory httpClientFactory)
    {
        _logger = logger;
        _http = httpClientFactory.CreateClient("ImmuDb");

        // Prefer an explicit BaseUrl (used by Docker compose: http://immudb:8080).
        // Fall back to legacy ServerUrl/ServerPort keys so existing appsettings keep working;
        // default port is 8080 (web console + REST), NOT 3322 (gRPC-only).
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

    /// <summary>
    /// Writes an immutable audit entry to immudb via REST API.
    /// The /api/v2/db/sqlexec endpoint accepts raw SQL only (no parameterized queries).
    /// Values are escaped per SQL conventions (single quote doubling) and validated
    /// to strip control characters. Fails gracefully — never throws (logs warning on error).
    /// Primary audit store is PostgreSQL; immudb is the tamper-proof secondary store.
    /// </summary>
    public async Task WriteAuditAsync(
        Guid actorId,
        string action,
        string entityType,
        string entityId,
        string? details = null)
    {
        await TryWriteAuditAsync(actorId, action, entityType, entityId, details);
    }

    /// <summary>Attempts one immutable audit delivery and returns whether immudb accepted it.</summary>
    public async Task<bool> TryWriteAuditAsync(
        Guid actorId,
        string action,
        string entityType,
        string entityId,
        string? details = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            if (!_initialized)
            {
                await InitializeAsync();
                if (!_initialized) return false;
            }

            if (await ExecSqlAsync(BuildInsertSql(actorId, action, entityType, entityId, details), cancellationToken))
                return true;

            // Session may have expired server-side — re-authenticate once and retry.
            _logger.LogInformation("immudb write rejected, re-authenticating session...");
            _initialized = false;
            _sessionId = null;
            await InitializeAsync();

            if (!_initialized)
            {
                _logger.LogWarning("immudb re-authentication failed, audit entry lost");
                return false;
            }

            if (!await ExecSqlAsync(BuildInsertSql(actorId, action, entityType, entityId, details), cancellationToken))
            {
                _logger.LogWarning("immudb audit write retry failed");
                return false;
            }

            return true;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex,
                "Failed to write immutable audit entry to immudb for {Action} on {EntityType}:{EntityId}",
                action, entityType, entityId);
            return false;
        }
    }

    /// <summary>Executes a SQL statement against immudb. Returns true on success.</summary>
    private async Task<bool> ExecSqlAsync(string sql, CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{_baseUrl}/api/v2/db/sqlexec")
        {
            Content = JsonContent.Create(new { sql })
        };
        request.Headers.TryAddWithoutValidation("sessionID", _sessionId);

        using var response = await _http.SendAsync(request, cancellationToken);
        if (response.IsSuccessStatusCode)
            return true;

        // An expired session (401) is an expected, handled condition — the caller
        // re-authenticates and retries, so don't spam warnings for it.
        if (response.StatusCode != System.Net.HttpStatusCode.Unauthorized)
            _logger.LogWarning("immudb sqlexec returned {Status}", response.StatusCode);
        return false;
    }

    /// <summary>
    /// Builds a safe SQL INSERT statement for immudb.
    /// Escapes string values (single-quote doubling)
    /// and strips control characters that could be used for injection.
    /// </summary>
    internal static string BuildInsertSql(
        Guid actorId, string action, string entityType, string entityId, string? details)
    {
        var ts = DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
        var safeAction = SanitizeSqlString(action ?? "");
        var safeType = SanitizeSqlString(entityType ?? "");
        var safeId = SanitizeSqlString(entityId ?? "");
        var safeDetails = SanitizeSqlString(details ?? "");

        return "INSERT INTO audit_logs " +
               "(created_at, actor_id, action, entity_type, entity_id, details) " +
               $"VALUES ('{ts}', '{actorId}', '{safeAction}', '{safeType}', '{safeId}', '{safeDetails}')";
    }

    /// <summary>
    /// Sanitizes a string value for safe use in a SQL string literal.
    /// Doubles single quotes, strips null bytes and control characters.
    /// </summary>
    internal static string SanitizeSqlString(string value)
    {
        if (string.IsNullOrEmpty(value)) return "";

        // Strip null bytes and control characters (except tab, newline, carriage return)
        var sanitized = new System.Text.StringBuilder(value.Length);
        foreach (var c in value)
        {
            if (c == '\'')
            {
                sanitized.Append("''"); // SQL escape: double single quote
            }
            else if (c >= 32 || c == '\t' || c == '\n' || c == '\r')
            {
                sanitized.Append(c);
            }
            // Control characters (0-31 except tab/newline/CR) are stripped
        }

        return sanitized.ToString();
    }

    private async Task InitializeAsync()
    {
        if (_initialized) return;

        await _initGate.WaitAsync();
        try
        {
            if (_initialized) return; // double-check after acquiring semaphore

            // Open an immudb session (modern REST API — replaces legacy immurestproxy login)
            using var loginRequest = new HttpRequestMessage(
                HttpMethod.Post, $"{_baseUrl}/api/v2/authorization/session/open")
            {
                Content = JsonContent.Create(new { username = _username, password = _password, database = _database })
            };

            using var loginResponse = await _http.SendAsync(loginRequest);

            if (!loginResponse.IsSuccessStatusCode)
            {
                _logger.LogWarning(
                    "immudb session open failed with status {Status} at {BaseUrl} — " +
                    "immutable audit entries will NOT be written until immudb is reachable",
                    loginResponse.StatusCode, _baseUrl);
                return;
            }

            var loginResult = await loginResponse.Content.ReadFromJsonAsync<ImmuDbSessionResponse>();
            var sessionId = loginResult?.SessionID;

            if (string.IsNullOrEmpty(sessionId))
            {
                _logger.LogWarning("immudb session open succeeded but no sessionID returned");
                return;
            }
            _sessionId = sessionId;

            // Create audit_logs table if it doesn't exist (idempotent)
            var createSql = "CREATE TABLE IF NOT EXISTS audit_logs (" +
                "id INTEGER AUTO_INCREMENT, " +
                "created_at TIMESTAMP, " +
                "actor_id VARCHAR(36), " +
                "action VARCHAR[256], " +
                "entity_type VARCHAR[256], " +
                "entity_id VARCHAR[256], " +
                "details VARCHAR[2000], " +
                "PRIMARY KEY id" +
                ")";

            if (!await ExecSqlAsync(createSql))
            {
                _logger.LogWarning("immudb table creation failed");
            }

            _initialized = true;
            _logger.LogInformation("immudb REST client initialized ({BaseUrl})", _baseUrl);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to initialize immudb REST client");
        }
        finally
        {
            _initGate.Release();
        }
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

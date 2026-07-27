using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using System.Net.Http.Json;

namespace PayGuard.Admin.Infrastructure;

/// <summary>
/// Immutable audit logger backed by immudb.
/// Uses the immudb REST API (HTTP) instead of the legacy gRPC SDK for maximum compatibility.
/// Records every admin operation as an append-only, tamper-proof entry.
/// Falls back gracefully to ILogger if immudb is unreachable.
/// </summary>
public class ImmuDbAuditService : IDisposable
{
    private readonly ILogger<ImmuDbAuditService> _logger;
    private readonly HttpClient _http;
    private readonly string _baseUrl;
    private readonly string _username;
    private readonly string _password;

    private volatile bool _initialized;
    private string? _token;
    private readonly SemaphoreSlim _initGate = new(1, 1);

    public ImmuDbAuditService(
        IConfiguration configuration,
        ILogger<ImmuDbAuditService> logger,
        IHttpClientFactory httpClientFactory)
    {
        _logger = logger;
        _http = httpClientFactory.CreateClient("ImmuDb");
        _baseUrl = $"http://{configuration.GetValue<string>("ImmuDb:ServerUrl") ?? "localhost"}:{configuration.GetValue<int>("ImmuDb:ServerPort", 3322)}";
        _username = configuration.GetValue<string>("ImmuDb:Username") ?? "immudb";
        _password = configuration.GetValue<string>("ImmuDb:Password") ?? "immudb_dev";
    }

    /// <summary>
    /// Writes an immutable audit entry to immudb via REST API.
    /// The immudb REST API (/v1/immurestproxy/exec) accepts raw SQL only (no parameterized queries).
    /// Values are escaped per PostgreSQL conventions (single quote doubling) and validated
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
        try
        {
            if (!_initialized)
            {
                await InitializeAsync();
                if (!_initialized) return;
            }

            var sql = BuildInsertSql(actorId, action, entityType, entityId, details);
            var json = System.Text.Json.JsonSerializer.Serialize(new { sql });

            var request = new HttpRequestMessage(HttpMethod.Post, $"{_baseUrl}/v1/immurestproxy/exec")
            {
                Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json")
            };

            if (!string.IsNullOrEmpty(_token))
                request.Headers.TryAddWithoutValidation("Authorization", $"Bearer {_token}");

            var response = await _http.SendAsync(request);

            // Token expired? Reset and try once more
            if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized)
            {
                _logger.LogInformation("immudb token expired, re-authenticating...");
                _initialized = false;
                _token = null;
                await InitializeAsync();

                if (!_initialized || string.IsNullOrEmpty(_token))
                {
                    _logger.LogWarning("immudb re-authentication failed, audit entry lost");
                    return;
                }

                // Retry with fresh token
                var retryJson = System.Text.Json.JsonSerializer.Serialize(new { sql });
                var retryRequest = new HttpRequestMessage(HttpMethod.Post, $"{_baseUrl}/v1/immurestproxy/exec")
                {
                    Content = new StringContent(retryJson, System.Text.Encoding.UTF8, "application/json")
                };
                retryRequest.Headers.TryAddWithoutValidation("Authorization", $"Bearer {_token}");
                var retryResponse = await _http.SendAsync(retryRequest);

                if (!retryResponse.IsSuccessStatusCode)
                {
                    _logger.LogWarning("immudb audit write retry failed with {Status}", retryResponse.StatusCode);
                }
            }
            else if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("immudb REST API returned {Status} for audit write", response.StatusCode);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex,
                "Failed to write immutable audit entry to immudb for {Action} on {EntityType}:{EntityId}. " +
                "Operation logged to console only.",
                action, entityType, entityId);
        }
    }

    /// <summary>
    /// Builds a safe SQL INSERT statement for immudb.
    /// Escapes string values per PostgreSQL convention (single-quote doubling)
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
    /// Sanitizes a string value for safe use in a PostgreSQL string literal.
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
                sanitized.Append("''"); // PostgreSQL escape: double single quote
            }
            else if (c >= 32 || c == '\t' || c == '\n' || c == '\r')
            {
                sanitized.Append(c);
            }
            // Control characters (0-31 except tab/newline/CR) are stripped
        }

        return sanitized.ToString();
    }    private async Task InitializeAsync()
    {
        if (_initialized) return;

        await _initGate.WaitAsync();
        try
        {
            if (_initialized) return; // double-check after acquiring semaphore

            string? token = null;

            // Login to immudb
            var loginPayload = new { username = _username, password = _password };
            var loginResponse = await _http.PostAsJsonAsync($"{_baseUrl}/v1/immurestproxy/login", loginPayload);

            if (!loginResponse.IsSuccessStatusCode)
            {
                _logger.LogWarning("immudb login failed with status {Status}", loginResponse.StatusCode);
                return;
            }

            var loginResult = await loginResponse.Content.ReadFromJsonAsync<ImmuDbLoginResponse>();
            token = loginResult?.Token;

            if (string.IsNullOrEmpty(token))
            {
                _logger.LogWarning("immudb login succeeded but no token returned");
                return;
            }

            // Create audit_logs table if it doesn't exist
            var createSql = "CREATE TABLE IF NOT EXISTS audit_logs (" +
                "id INTEGER AUTO_INCREMENT, " +
                "created_at TIMESTAMP, " +
                "actor_id VARCHAR(36), " +
                "action VARCHAR(256), " +
                "entity_type VARCHAR(256), " +
                "entity_id VARCHAR(256), " +
                "details VARCHAR(2000), " +
                "PRIMARY KEY id" +
                ")";

            var body = new { sql = createSql };
            var tableRequest = new HttpRequestMessage(HttpMethod.Post, $"{_baseUrl}/v1/immurestproxy/exec")
            {
                Content = JsonContent.Create(body)
            };
            tableRequest.Headers.TryAddWithoutValidation("Authorization", $"Bearer {token}");

            var tableResponse = await _http.SendAsync(tableRequest);
            if (!tableResponse.IsSuccessStatusCode)
            {
                _logger.LogWarning("immudb table creation returned {Status}", tableResponse.StatusCode);
            }

            _token = token;
            _initialized = true;
            _logger.LogInformation("immudb REST client initialized");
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

    private class ImmuDbLoginResponse
    {
        public string? Token { get; set; }
    }

    public void Dispose()
    {
        _http.Dispose();
        _initGate.Dispose();
        GC.SuppressFinalize(this);
    }
}

using System.Net.Http.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace PayGuard.Admin.Infrastructure;

/// <summary>
/// Verifies the immudb immutable audit store is reachable by opening a session via
/// its built-in REST API (/api/v2/authorization/session/open). A failure here means
/// admin/user audit entries are NOT being written to the tamper-proof store —
/// surfaced as Unhealthy so /health endpoints catch it in deployment pipelines.
/// Lives in PayGuard.Admin so both PayGuard.Web and PayGuard.AdminApi can register it.
/// </summary>
public class ImmuDbHealthCheck : IHealthCheck
{
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IConfiguration _configuration;

    public ImmuDbHealthCheck(
        IHttpClientFactory httpClientFactory,
        IConfiguration configuration)
    {
        _httpClientFactory = httpClientFactory;
        _configuration = configuration;
    }

    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        // P4 hardening: during the 09-07 stall each check reported ~98s durations
        // because HttpClient.Timeout only bounds the response phase, while the
        // health-check pipeline waited on the connection phase unbounded. The check
        // must fail fast: a 5s ceiling total — immudb session-open is a local call
        // that normally completes in milliseconds, and 100s × repeated checks is
        // what amplified one stall into 359 error events.
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            var baseUrl = ResolveBaseUrl();
            using var http = _httpClientFactory.CreateClient("ImmuDb");
            http.Timeout = TimeSpan.FromSeconds(5);

            var username = _configuration.GetValue<string>("ImmuDb:Username") ?? "immudb";
            var password = _configuration.GetValue<string>("ImmuDb:Password") ?? "immudb_dev";
            var database = _configuration.GetValue<string>("ImmuDb:Database") ?? "defaultdb";

            using var response = await http.PostAsJsonAsync(
                $"{baseUrl}/api/v2/authorization/session/open",
                new { username, password, database },
                timeoutCts.Token);

            return response.IsSuccessStatusCode
                ? HealthCheckResult.Healthy($"immudb is reachable at {baseUrl}")
                : HealthCheckResult.Unhealthy($"immudb session open returned {response.StatusCode} at {baseUrl}");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return HealthCheckResult.Unhealthy("immudb health check timed out after 5s (fail-fast)");
        }
        catch (Exception ex)
        {
            return HealthCheckResult.Unhealthy($"immudb: {ex.Message}");
        }
    }

    private string ResolveBaseUrl()
    {
        var baseUrl = _configuration.GetValue<string>("ImmuDb:BaseUrl");
        if (!string.IsNullOrWhiteSpace(baseUrl))
            return baseUrl.TrimEnd('/');

        var host = _configuration.GetValue<string>("ImmuDb:ServerUrl") ?? "localhost";
        var webPort = _configuration.GetValue<int?>("ImmuDb:WebPort") ?? 8080;
        return $"http://{host}:{webPort}";
    }
}

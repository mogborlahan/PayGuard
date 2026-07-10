using Microsoft.Extensions.Diagnostics.HealthChecks;
using Minio;

namespace PayGuard.Web.HealthChecks;

public class MinIOHealthCheck : IHealthCheck
{
    private readonly IMinioClient _client;

    public MinIOHealthCheck(IMinioClient client)
    {
        _client = client;
    }

    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var buckets = await _client.ListBucketsAsync(cancellationToken);
            return HealthCheckResult.Healthy($"MinIO is reachable ({buckets.Buckets.Count} buckets)");
        }
        catch (Exception ex)
        {
            return HealthCheckResult.Unhealthy($"MinIO: {ex.Message}");
        }
    }
}

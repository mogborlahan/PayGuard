using Microsoft.Extensions.Diagnostics.HealthChecks;
using Minio;

namespace PayGuard.Web.HealthChecks;

/// <summary>
/// Health check for MinIO (S3-compatible object storage).
/// Reports Degraded rather than Unhealthy on failure so that
/// the readiness probe still returns Healthy for the critical
/// dependencies (PostgreSQL, Redis). This prevents MinIO
/// issues from blocking load balancer routing.
/// </summary>
public class MinIOHealthCheck : IHealthCheck
{
    private readonly IMinioClient _client;
    private readonly ILogger<MinIOHealthCheck> _logger;

    public MinIOHealthCheck(IMinioClient client, ILogger<MinIOHealthCheck> logger)
    {
        _client = client;
        _logger = logger;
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
            _logger.LogWarning(ex, "MinIO health check failed (non-critical)");
            return HealthCheckResult.Degraded($"MinIO: {ex.Message}");
        }
    }
}

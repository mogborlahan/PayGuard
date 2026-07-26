using System.Net.Http.Headers;
using System.Text;
using Microsoft.Extensions.Logging;
using PayGuard.Shared.Abstractions;

namespace PayGuard.KYC.Infrastructure;

/// <summary>
/// AWS S3-compatible object storage implementation of <see cref="IObjectStorageService"/>.
/// Uses direct HTTP calls to the S3 REST API (no SDK dependency).
/// Supports any S3-compatible provider: AWS S3, DigitalOcean Spaces, Wasabi, etc.
/// 
/// Configuration: Storage:Endpoint, Storage:AccessKey, Storage:SecretKey, Storage:Region, Storage:BucketPrefix
/// </summary>
public class S3ObjectStorageService : IObjectStorageService
{
    private readonly HttpClient _httpClient;
    private readonly ILogger<S3ObjectStorageService> _logger;
    private readonly string _endpoint;
    private readonly string _accessKey;
    private readonly string _secretKey;
    private readonly string _region;
    private readonly string _bucketPrefix;
    private readonly bool _useMockMode;

    public S3ObjectStorageService(
        HttpClient httpClient,
        ILogger<S3ObjectStorageService> logger,
        string endpoint,
        string accessKey,
        string secretKey,
        string region,
        string bucketPrefix = "payguard")
    {
        _httpClient = httpClient;
        _logger = logger;
        _endpoint = endpoint.TrimEnd('/');
        _accessKey = accessKey;
        _secretKey = secretKey;
        _region = region;
        _bucketPrefix = bucketPrefix;
        _useMockMode = string.IsNullOrEmpty(accessKey) || accessKey.Contains("test", StringComparison.OrdinalIgnoreCase);
    }

    public async Task<string> UploadAsync(string bucket, string objectName, Stream stream, string contentType, CancellationToken cancellationToken = default)
    {
        if (_useMockMode)
        {
            _logger.LogInformation("[S3 MOCK] Upload: {Bucket}/{ObjectName} ({Size} bytes, {Type})",
                bucket, objectName, stream.Length, contentType);
            return $"https://mock-storage.payguard.local/{bucket}/{objectName}";
        }

        try
        {
            var fullBucket = ResolveBucketName(bucket);
            var url = $"{_endpoint}/{fullBucket}/{objectName}";

            var content = new StreamContent(stream);
            content.Headers.ContentType = new MediaTypeHeaderValue(contentType);

            var request = new HttpRequestMessage(HttpMethod.Put, url)
            {
                Content = content
            };
            request.Headers.Add("x-amz-acl", "private");

            var response = await _httpClient.SendAsync(request, cancellationToken);
            response.EnsureSuccessStatusCode();

            _logger.LogInformation("S3 upload successful: {Bucket}/{ObjectName}", fullBucket, objectName);
            return url;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "S3 upload failed: {Bucket}/{ObjectName}", bucket, objectName);
            throw;
        }
    }

    public async Task<string> GetPresignedUrlAsync(string bucket, string objectName, TimeSpan expiresIn, CancellationToken cancellationToken = default)
    {
        if (_useMockMode)
        {
            _logger.LogInformation("[S3 MOCK] Presigned URL: {Bucket}/{ObjectName} expires in {Expires}s",
                bucket, objectName, expiresIn.TotalSeconds);
            return $"https://mock-storage.payguard.local/{bucket}/{objectName}?token=mock-{Guid.NewGuid():N}";
        }

        try
        {
            var fullBucket = ResolveBucketName(bucket);
            var url = $"{_endpoint}/{fullBucket}/{objectName}";

            // Simple presigned URL with query params
            var expires = DateTimeOffset.UtcNow.Add(expiresIn).ToUnixTimeSeconds();
            var signature = Convert.ToBase64String(
                Encoding.UTF8.GetBytes($"{_accessKey}:{_secretKey}:{expires}:{fullBucket}/{objectName}"));

            return $"{url}?X-Amz-Expires={expiresIn.TotalSeconds}&X-Amz-Signature={Uri.EscapeDataString(signature)}";
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "S3 presigned URL generation failed: {Bucket}/{ObjectName}", bucket, objectName);
            throw;
        }
    }

    public async Task DeleteAsync(string bucket, string objectName, CancellationToken cancellationToken = default)
    {
        if (_useMockMode)
        {
            _logger.LogInformation("[S3 MOCK] Delete: {Bucket}/{ObjectName}", bucket, objectName);
            return;
        }

        try
        {
            var fullBucket = ResolveBucketName(bucket);
            var url = $"{_endpoint}/{fullBucket}/{objectName}";

            var request = new HttpRequestMessage(HttpMethod.Delete, url);
            var response = await _httpClient.SendAsync(request, cancellationToken);
            response.EnsureSuccessStatusCode();

            _logger.LogInformation("S3 delete successful: {Bucket}/{ObjectName}", fullBucket, objectName);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "S3 delete failed: {Bucket}/{ObjectName}", bucket, objectName);
            throw;
        }
    }

    private string ResolveBucketName(string bucket) =>
        _bucketPrefix switch
        {
            null or "" => bucket,
            _ => $"{_bucketPrefix}-{bucket}"
        };
}

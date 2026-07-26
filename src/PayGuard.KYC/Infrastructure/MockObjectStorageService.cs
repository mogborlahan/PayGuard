using Microsoft.Extensions.Logging;
using PayGuard.Shared.Abstractions;

namespace PayGuard.KYC.Infrastructure;

/// <summary>
/// Mock implementation of <see cref="IObjectStorageService"/> for development and testing.
/// All operations are logged — no real API calls are made.
/// Toggle via configuration: storage.adapter.mock_enabled = true
/// </summary>
public class MockObjectStorageService : IObjectStorageService
{
    private readonly ILogger<MockObjectStorageService> _logger;
    private static long _mockFileCounter;

    public MockObjectStorageService(ILogger<MockObjectStorageService> logger)
    {
        _logger = logger;
    }

    public Task<string> UploadAsync(string bucket, string objectName, Stream stream, string contentType, CancellationToken cancellationToken = default)
    {
        var fileId = Interlocked.Increment(ref _mockFileCounter);
        _logger.LogInformation("[MOCK STORAGE] Upload: {Bucket}/{ObjectName} ({Size} bytes, {Type}) — mock file #{FileId}",
            bucket, objectName, stream.Length, contentType, fileId);

        var mockUrl = $"https://mock-storage.payguard.local/{bucket}/{objectName}?mock={fileId}";
        return Task.FromResult(mockUrl);
    }

    public Task<string> GetPresignedUrlAsync(string bucket, string objectName, TimeSpan expiresIn, CancellationToken cancellationToken = default)
    {
        _logger.LogInformation("[MOCK STORAGE] Presigned URL: {Bucket}/{ObjectName} expires in {Expires}s",
            bucket, objectName, expiresIn.TotalSeconds);

        var mockUrl = $"https://mock-storage.payguard.local/{bucket}/{objectName}?token=mock-{Guid.NewGuid():N}";
        return Task.FromResult(mockUrl);
    }

    public Task DeleteAsync(string bucket, string objectName, CancellationToken cancellationToken = default)
    {
        _logger.LogInformation("[MOCK STORAGE] Delete: {Bucket}/{ObjectName}", bucket, objectName);
        return Task.CompletedTask;
    }
}

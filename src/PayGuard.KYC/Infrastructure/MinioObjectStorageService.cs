using Microsoft.Extensions.Logging;
using Minio;
using Minio.DataModel.Args;
using PayGuard.Shared.Abstractions;

namespace PayGuard.KYC.Infrastructure;

/// <summary>
/// S3-compatible object storage implementation using MinIO .NET SDK.
/// Handles document uploads, presigned URL generation, and object deletion
/// for KYC documents, dispute evidence, and receipts.
/// </summary>
public class MinioObjectStorageService : IObjectStorageService
{
    private readonly IMinioClient _minioClient;
    private readonly ILogger<MinioObjectStorageService> _logger;

    public MinioObjectStorageService(IMinioClient minioClient, ILogger<MinioObjectStorageService> logger)
    {
        _minioClient = minioClient;
        _logger = logger;
    }

    public async Task<string> UploadAsync(string bucket, string objectName, Stream stream, string contentType, CancellationToken cancellationToken = default)
    {
        try
        {
            // Ensure the bucket exists (idempotent)
            var bucketExists = await _minioClient.BucketExistsAsync(
                new BucketExistsArgs().WithBucket(bucket), cancellationToken);

            if (!bucketExists)
            {
                await _minioClient.MakeBucketAsync(
                    new MakeBucketArgs().WithBucket(bucket), cancellationToken);
                _logger.LogInformation("Created bucket {Bucket}", bucket);
            }

            // Upload the file
            var putObjectArgs = new PutObjectArgs()
                .WithBucket(bucket)
                .WithObject(objectName)
                .WithStreamData(stream)
                .WithObjectSize(stream.Length)
                .WithContentType(contentType);

            await _minioClient.PutObjectAsync(putObjectArgs, cancellationToken);

            // Construct the public URL (for local dev with MinIO)
            // In production, this should use the configured endpoint
            var endpoint = _minioClient.Config.Endpoint;
            var url = $"{endpoint}/{bucket}/{objectName}";

            _logger.LogInformation("Uploaded {ObjectName} to bucket {Bucket} ({Size} bytes, {ContentType})",
                objectName, bucket, stream.Length, contentType);

            return url;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to upload {ObjectName} to bucket {Bucket}", objectName, bucket);
            throw;
        }
    }

    public async Task<string> GetPresignedUrlAsync(string bucket, string objectName, TimeSpan expiresIn, CancellationToken cancellationToken = default)
    {
        try
        {
            var args = new PresignedGetObjectArgs()
                .WithBucket(bucket)
                .WithObject(objectName)
                .WithExpiry((int)expiresIn.TotalSeconds);

            var url = await _minioClient.PresignedGetObjectAsync(args);
            return url;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to generate presigned URL for {ObjectName} in bucket {Bucket}", objectName, bucket);
            throw;
        }
    }

    public async Task DeleteAsync(string bucket, string objectName, CancellationToken cancellationToken = default)
    {
        try
        {
            var args = new RemoveObjectArgs()
                .WithBucket(bucket)
                .WithObject(objectName);

            await _minioClient.RemoveObjectAsync(args, cancellationToken);
            _logger.LogInformation("Deleted {ObjectName} from bucket {Bucket}", objectName, bucket);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to delete {ObjectName} from bucket {Bucket}", objectName, bucket);
            throw;
        }
    }
}

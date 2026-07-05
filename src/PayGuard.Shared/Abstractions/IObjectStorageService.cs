namespace PayGuard.Shared.Abstractions;

/// <summary>
/// Abstraction for S3-compatible object storage (MinIO). Used by the KYC module
/// to store uploaded identification documents, and by the Dispute module for
/// evidence files.
/// </summary>
public interface IObjectStorageService
{
    /// <summary>
    /// Uploads a file stream to the specified bucket with the given object name.
    /// </summary>
    /// <param name="bucket">Bucket name (e.g., "payguard-kyc-dev").</param>
    /// <param name="objectName">Key/path for the object (e.g., "users/{userId}/{fileId}.pdf").</param>
    /// <param name="stream">File content stream.</param>
    /// <param name="contentType">MIME type of the file.</param>
    /// <param name="cancellationToken">Optional cancellation token.</param>
    /// <returns>The public or presigned URL of the uploaded object.</returns>
    Task<string> UploadAsync(string bucket, string objectName, Stream stream, string contentType, CancellationToken cancellationToken = default);

    /// <summary>
    /// Generates a presigned GET URL valid for the specified duration.
    /// </summary>
    /// <param name="bucket">Bucket name.</param>
    /// <param name="objectName">Object key.</param>
    /// <param name="expiresIn">Time until the URL expires.</param>
    /// <param name="cancellationToken">Optional cancellation token.</param>
    /// <returns>A presigned URL for temporary access.</returns>
    Task<string> GetPresignedUrlAsync(string bucket, string objectName, TimeSpan expiresIn, CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes an object from the specified bucket.
    /// </summary>
    Task DeleteAsync(string bucket, string objectName, CancellationToken cancellationToken = default);
}

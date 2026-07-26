using Microsoft.Extensions.Logging;
using PayGuard.Shared.Abstractions;

namespace PayGuard.Escrow.Infrastructure;

/// <summary>
/// Handles IVR call recording storage — downloads recordings from the telephony provider's
/// URL and stores them in MinIO/S3-compatible object storage. Provides a clean abstraction
/// so the delivery service doesn't need to know about storage internals.
///
/// In mock mode (no real telephony provider), recordings are simulated by uploading a
/// placeholder text file that logs the call metadata. In production, the telephony provider
/// (Africa's Talking or Twilio) sends a webhook with the recording URL after the call ends;
/// this service downloads that recording, re-uploads it to MinIO, and returns the MinIO URL.
/// </summary>
public class IvrRecordingService
{
    private readonly IObjectStorageService _storageService;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<IvrRecordingService> _logger;

    // Bucket for IVR call recordings — separate from KYC docs and dispute evidence
    private const string IvrRecordingBucket = "payguard-ivr-recordings";

    public IvrRecordingService(
        IObjectStorageService storageService,
        IHttpClientFactory httpClientFactory,
        ILogger<IvrRecordingService> logger)
    {
        _storageService = storageService;
        _httpClientFactory = httpClientFactory;
        _logger = logger;
    }

    /// <summary>
    /// Stores an IVR call recording. In production, downloads from the provider's recording
    /// URL and uploads to MinIO. In mock mode, creates a placeholder text log.
    /// </summary>
    /// <param name="providerRecordingUrl">
    /// The recording URL from the telephony provider (Africa's Talking / Twilio).
    /// If null or empty, a mock placeholder is created.
    /// </param>
    /// <param name="callSid">The provider's call SID for traceability in the object name.</param>
    /// <param name="leg">"dispatch" or "delivery" — used in the object name prefix.</param>
    /// <param name="cancellationToken">Optional cancellation token.</param>
    /// <returns>The MinIO URL of the stored recording, or null if storage failed.</returns>
    public async Task<string?> StoreRecordingAsync(
        string? providerRecordingUrl,
        string callSid,
        string leg,
        CancellationToken cancellationToken = default)
    {
        try
        {
            if (!string.IsNullOrEmpty(providerRecordingUrl))
            {
                // Production path: download from provider and re-upload to MinIO
                return await DownloadAndUploadAsync(providerRecordingUrl, callSid, leg, cancellationToken);
            }
            else
            {
                // Mock/development path: create a placeholder recording log
                return await CreateMockRecordingAsync(callSid, leg, cancellationToken);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to store IVR recording for call {CallSid} ({Leg} leg)", callSid, leg);
            return null;
        }
    }

    /// <summary>
    /// Downloads a recording from the provider's URL and uploads it to MinIO.
    /// </summary>
    private async Task<string> DownloadAndUploadAsync(
        string recordingUrl,
        string callSid,
        string leg,
        CancellationToken cancellationToken)
    {
        var httpClient = _httpClientFactory.CreateClient("IvrRecordingDownload");
        var response = await httpClient.GetAsync(recordingUrl, cancellationToken);
        response.EnsureSuccessStatusCode();

        var contentType = response.Content.Headers.ContentType?.MediaType ?? "audio/wav";
        var extension = contentType switch
        {
            "audio/mpeg" or "audio/mp3" => ".mp3",
            "audio/wav" or "audio/x-wav" => ".wav",
            "audio/ogg" => ".ogg",
            _ => ".wav"
        };

        var objectName = $"calls/{leg}/{callSid}/{Guid.NewGuid():N}{extension}";
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);

        var url = await _storageService.UploadAsync(
            IvrRecordingBucket,
            objectName,
            stream,
            contentType,
            cancellationToken);

        _logger.LogInformation(
            "Stored IVR recording for call {CallSid} ({Leg} leg): {Url}",
            callSid, leg, url);

        return url;
    }

    /// <summary>
    /// Creates a mock placeholder recording that logs the call metadata.
    /// This allows the flow to be tested end-to-end without a real telephony provider.
    /// </summary>
    private async Task<string> CreateMockRecordingAsync(
        string callSid,
        string leg,
        CancellationToken cancellationToken)
    {
        var timestamp = DateTime.UtcNow.ToString("O");
        var placeholderContent = $"IVR Call Recording (Mock)\nCallSid: {callSid}\nLeg: {leg}\nTimestamp: {timestamp}\n";
        var objectName = $"calls/{leg}/{callSid}/{Guid.NewGuid():N}.txt";

        await using var stream = new MemoryStream();
        await using var writer = new StreamWriter(stream);
        await writer.WriteAsync(placeholderContent);
        await writer.FlushAsync(cancellationToken);
        stream.Position = 0;

        var url = await _storageService.UploadAsync(
            IvrRecordingBucket,
            objectName,
            stream,
            "text/plain",
            cancellationToken);

        _logger.LogInformation(
            "Created mock IVR recording for call {CallSid} ({Leg} leg): {Url}",
            callSid, leg, url);

        return url;
    }
}

using System.Net.Http.Headers;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace PayGuard.Dispute.Infrastructure;

/// <summary>
/// Scans uploads with a ClamAV sidecar over HTTP (spec §11.7). The endpoint is expected to
/// accept the raw file bytes and answer with a clamd-style result line ("stream: OK" or
/// "stream: {Signature} FOUND").
///
/// Policy: disabled until <c>ClamAv:Enabled</c> is true (the dev/test default, so local
/// stacks without the sidecar keep working). Once enabled the gate is fail-closed — an
/// unreachable or erroring scanner rejects the upload rather than silently passing malware.
/// The MIME allowlist and size cap live in the upload controller; this service only decides
/// whether the content is malware-free.
/// </summary>
public sealed class ClamAvFileScanner : IFileScanner
{
    private readonly HttpClient _http;
    private readonly IConfiguration _configuration;
    private readonly ILogger<ClamAvFileScanner> _logger;

    public ClamAvFileScanner(
        HttpClient http,
        IConfiguration configuration,
        ILogger<ClamAvFileScanner> logger)
    {
        _http = http;
        _configuration = configuration;
        _logger = logger;
    }

    public async Task<FileScanResult> ScanAsync(
        Stream content, string fileName, CancellationToken cancellationToken = default)
    {
        if (!_configuration.GetValue<bool>("ClamAv:Enabled"))
            return new FileScanResult(true, Detail: "ClamAV not enabled — scan skipped");

        try
        {
            using var buffer = new MemoryStream();
            await content.CopyToAsync(buffer, cancellationToken);
            var payload = buffer.ToArray();

            var scanUrl = _configuration["ClamAv:ScanUrl"] ?? "http://localhost:3310/scan";
            using var request = new HttpRequestMessage(HttpMethod.Post, scanUrl)
            {
                Content = new ByteArrayContent(payload)
            };
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");

            using var response = await _http.SendAsync(request, cancellationToken);
            var body = await response.Content.ReadAsStringAsync(cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("ClamAV scanner returned HTTP {Status} for {FileName}", (int)response.StatusCode, fileName);
                return new FileScanResult(false, Detail: $"malware scanner returned HTTP {(int)response.StatusCode}");
            }

            if (body.Contains("FOUND", StringComparison.OrdinalIgnoreCase))
            {
                var threat = ParseThreatName(body);
                _logger.LogWarning("ClamAV flagged {FileName} as {Threat}", fileName, threat);
                return new FileScanResult(false, ThreatName: threat, Detail: "malware detected");
            }

            if (body.Contains("OK", StringComparison.OrdinalIgnoreCase))
                return new FileScanResult(true, Detail: "scanned clean");

            var trimmed = body.Trim();
            var sample = trimmed.Length <= 120 ? trimmed : trimmed[..120];
            _logger.LogWarning("Unexpected ClamAV response for {FileName}: {Body}", fileName, sample);
            return new FileScanResult(false, Detail: $"unexpected scanner response: {sample}");
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "ClamAV scan failed for {FileName} — rejecting upload (fail-closed)", fileName);
            return new FileScanResult(false, Detail: "malware scanner unavailable — please retry later");
        }
    }

    private static string ParseThreatName(string body)
    {
        const string foundMarker = "FOUND";
        var idx = body.IndexOf(foundMarker, StringComparison.OrdinalIgnoreCase);
        var prefix = idx > 0 ? body[..idx].Trim() : body.Trim();
        var colon = prefix.LastIndexOf(':');
        var threat = colon >= 0 ? prefix[(colon + 1)..].Trim() : prefix;
        return string.IsNullOrWhiteSpace(threat) ? "unknown threat" : threat;
    }
}

namespace PayGuard.Dispute.Infrastructure;

/// <summary>Outcome of a malware scan on an uploaded file (spec §11.7).</summary>
public record FileScanResult(
    bool Clean,
    string? ThreatName = null,
    string? Detail = null);

/// <summary>
/// Malware gate applied before a user-uploaded file is stored (spec §11.7). Implementations
/// scan the byte stream and report whether it may be stored.
/// </summary>
public interface IFileScanner
{
    Task<FileScanResult> ScanAsync(Stream content, string fileName, CancellationToken cancellationToken = default);
}

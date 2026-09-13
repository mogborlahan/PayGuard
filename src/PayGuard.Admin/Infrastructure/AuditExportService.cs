using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using PayGuard.Admin.Application;
using PayGuard.Admin.Domain;

namespace PayGuard.Admin.Infrastructure;

/// <summary>
/// Verifiable audit extract export + hash-chain verification (§ PAYGUARD_AUDIT_TRAIL_ARCHITECTURE).
/// - Recomputes the SHA-256 hash chain over audit_logs and reports any mismatches.
/// - Produces an HMAC-SHA256 signed export envelope (manifest hash + signature)
///   so an exported extract can be verified by a third party without DB access.
/// - Reports the configured retention window and how many records fall outside it.
/// Retention days are read from the system configuration key "AUDIT_RETENTION_DAYS"
/// (default 365) — configurable per environment.
/// </summary>
public class AuditExportService
{
    private readonly AdminRepository _repository;
    private readonly IConfiguration _configuration;
    private readonly ILogger<AuditExportService> _logger;

    public const string DefaultRetentionDaysKey = "AUDIT_RETENTION_DAYS";
    public const int DefaultRetentionDays = 365;
    public const string SignatureAlgorithm = "HMAC-SHA256";

    public AuditExportService(
        AdminRepository repository,
        IConfiguration configuration,
        ILogger<AuditExportService> logger)
    {
        _repository = repository;
        _configuration = configuration;
        _logger = logger;
    }

    /// <summary>
    /// Recomputes the hash chain over audit records in CreatedAt order (ties broken by Id).
    /// A record's hash is valid when AuditLog.ComputeHash(...) with the stored fields
    /// plus the previous record's hash matches the stored RecordHash.
    /// </summary>
    public async Task<AuditChainVerificationResult> VerifyChainAsync(
        DateTime? fromDate = null,
        DateTime? toDate = null,
        CancellationToken ct = default)
    {
        var records = await _repository.GetAuditLogsForVerificationAsync(fromDate, toDate, ct);
        return VerifyChain(records);
    }

    /// <summary>
    /// Recomputes the hash chain over an already-fetched record set (CreatedAt order,
    /// ties broken by Id). A record's hash is valid when AuditLog.ComputeHash(...) with
    /// the stored fields plus the previous record's hash matches the stored RecordHash.
    /// </summary>
    private AuditChainVerificationResult VerifyChain(IReadOnlyList<AuditLog> records)
    {
        var mismatches = new List<Guid>();
        var verified = 0;

        string? previousHash = null;
        string? firstHash = null;
        string? lastHash = null;

        foreach (var r in records)
        {
            var expected = AuditLog.ComputeHash(
                r.AdminId, r.Action, r.EntityType, r.EntityId, r.Details, r.ActorType, previousHash,
                r.OnBehalfOfUserId);

            if (string.Equals(expected, r.RecordHash, StringComparison.OrdinalIgnoreCase))
                verified++;
            else
                mismatches.Add(r.Id);

            firstHash ??= r.RecordHash;
            lastHash = r.RecordHash;
            previousHash = r.RecordHash;
        }

        _logger.LogInformation(
            "Audit chain verification: {Verified}/{Total} records verified, {Mismatches} mismatch(es)",
            verified, records.Count, mismatches.Count);

        return new AuditChainVerificationResult(
            IsValid: mismatches.Count == 0,
            TotalRecords: records.Count,
            VerifiedRecords: verified,
            MismatchedRecords: mismatches.Count,
            FirstRecordHash: firstHash,
            LastRecordHash: lastHash,
            MismatchedRecordIds: mismatches);
    }

    /// <summary>
    /// Produces a signed, verifiable export of the audit trail for a date range.
    /// The manifest hash is SHA-256 of the canonical JSON of the record set; the
    /// signature is HMAC-SHA256 over the manifest hash with the configured key
    /// (AuditExport:SigningKey, falling back to Jwt:Secret, then a dev-only default).
    /// </summary>
    public async Task<AuditExportResult> ExportAsync(
        DateTime? fromDate = null,
        DateTime? toDate = null,
        CancellationToken ct = default)
    {
        var records = await _repository.GetAuditLogsForVerificationAsync(fromDate, toDate, ct);
        var chain = VerifyChain(records);

        var exportRecords = records.Select(r => new AuditExportRecord(
            r.Id, r.AdminId, r.Action, r.EntityType, r.EntityId, r.Details, r.ActorType, r.CreatedAt,
            r.PreviousHash, r.RecordHash, r.OnBehalfOfUserId)).ToList();

        var exportId = $"audit-{DateTime.UtcNow:yyyyMMddHHmmss}-{Guid.NewGuid():N}";

        // Canonical JSON of the record set → manifest hash
        var canonical = JsonSerializer.Serialize(exportRecords, JsonOptions);
        var manifestHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)))
            .ToLowerInvariant();

        var signature = ComputeSignature(manifestHash);

        _logger.LogInformation(
            "Audit export {ExportId} generated: {Count} records ({From:O} → {To:O}), chain valid={IsValid}",
            exportId, exportRecords.Count, fromDate, toDate, chain.IsValid);

        return new AuditExportResult(
            exportId,
            DateTime.UtcNow,
            exportRecords.Count,
            fromDate,
            toDate,
            manifestHash,
            signature,
            SignatureAlgorithm,
            chain,
            exportRecords);
    }

    /// <summary>
    /// Verifies an exported envelope's signature + manifest hash without DB access.
    /// Returns true if the recomputed HMAC matches the supplied signature for the
    /// given manifest hash. Returns false (never throws) if the signing key is not
    /// configured — an unsigned environment cannot produce a verifiable signature.
    /// </summary>
    public bool VerifyExportSignature(string manifestHash, string signature)
    {
        if (string.IsNullOrWhiteSpace(manifestHash) || string.IsNullOrWhiteSpace(signature))
            return false;

        try
        {
            var expected = ComputeSignature(manifestHash);
            return CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(expected),
                Encoding.UTF8.GetBytes(signature));
        }
        catch (InvalidOperationException)
        {
            // Signing key not configured — cannot verify. Fail closed, do not throw.
            return false;
        }
    }

    /// <summary>
    /// Reports the configured retention window and how many audit records fall
    /// inside vs outside it. Purely informational — records are NEVER deleted
    /// (append-only enforcement), but this surfaces data that may need archival.
    /// </summary>
    public async Task<AuditRetentionResult> GetRetentionInfoAsync(CancellationToken ct = default)
    {
        var retentionDays = await GetRetentionDaysAsync(ct);
        var cutoff = DateTime.UtcNow.AddDays(-retentionDays);

        var total = await _repository.GetAuditLogCountAsync();
        var outside = await _repository.CountAuditLogsBeforeAsync(cutoff, ct);

        return new AuditRetentionResult(
            retentionDays,
            cutoff,
            total,
            Math.Max(0, total - outside),
            outside);
    }

    /// <summary>
    /// Reads the configured retention period (days) from system configuration,
    /// falling back to the default of 365.
    /// </summary>
    public async Task<int> GetRetentionDaysAsync(CancellationToken ct = default)
    {
        try
        {
            var config = await _repository.GetConfigurationByKeyAsync(DefaultRetentionDaysKey);
            if (config is not null && int.TryParse(config.Value, out var days) && days > 0)
                return days;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to read {Key}; using default {Default} days",
                DefaultRetentionDaysKey, DefaultRetentionDays);
        }

        return DefaultRetentionDays;
    }

    private string ComputeSignature(string manifestHash)
    {
        var key = _configuration["AuditExport:SigningKey"]
                  ?? _configuration["Jwt:Secret"];

        if (string.IsNullOrEmpty(key))
        {
            // Fail closed — a missing signing key means signatures cannot be trusted.
            // Reject rather than fall back to a well-known dev default that anyone
            // could use to forge exports.
            throw new InvalidOperationException(
                "Audit export signing key is not configured. Set AuditExport:SigningKey (or Jwt:Secret) " +
                "before generating verifiable audit exports.");
        }

        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(key));
        var hash = hmac.ComputeHash(Encoding.UTF8.GetBytes(manifestHash));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
    };
}

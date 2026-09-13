namespace PayGuard.Admin.Application;

/// <summary>
/// A single audit record as exported for external verification.
/// Includes the stored hash chain fields so consumers can re-verify integrity.
/// </summary>
public record AuditExportRecord(
    Guid Id,
    Guid AdminId,
    string Action,
    string EntityType,
    string EntityId,
    string? Details,
    string ActorType,
    DateTime CreatedAt,
    string? PreviousHash,
    string RecordHash,
    Guid? OnBehalfOfUserId = null);

/// <summary>
/// Result of recomputing the SHA-256 hash chain over audit records.
/// </summary>
public record AuditChainVerificationResult(
    bool IsValid,
    int TotalRecords,
    int VerifiedRecords,
    int MismatchedRecords,
    string? FirstRecordHash,
    string? LastRecordHash,
    IReadOnlyList<Guid>? MismatchedRecordIds);

/// <summary>
/// The signed export envelope. The manifest hash covers the canonical JSON of the
/// record set so tampering is detectable. The signature is an HMAC-SHA256 over the
/// manifest hash using the configured audit export key.
/// </summary>
public record AuditExportResult(
    string ExportId,
    DateTime GeneratedAtUtc,
    int RecordCount,
    DateTime? FromDate,
    DateTime? ToDate,
    string ManifestHash,
    string Signature,
    string SignatureAlgorithm,
    AuditChainVerificationResult ChainVerification,
    IReadOnlyList<AuditExportRecord> Records);

/// <summary>
/// Configuration + stats for the audit retention window.
/// </summary>
public record AuditRetentionResult(
    int RetentionDays,
    DateTime RetentionCutoffUtc,
    long TotalRecords,
    long WithinRetentionCount,
    long OutsideRetentionCount);

/// <summary>
/// Request to verify an exported envelope's HMAC signature against its manifest hash.
/// </summary>
public record VerifyAuditExportRequest(
    string ManifestHash,
    string Signature);

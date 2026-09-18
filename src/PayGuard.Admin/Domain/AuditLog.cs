using System.Security.Cryptography;
using System.Text;
using PayGuard.Shared.Abstractions;

namespace PayGuard.Admin.Domain;

public class AuditLog : BaseEntity
{
    public Guid AdminId { get; private set; }
    public string Action { get; private set; }
    public string EntityType { get; private set; }
    public string EntityId { get; private set; }
    public string? Details { get; private set; }
    public string ActorType { get; private set; }
    /// <summary>
    /// Subject on whose behalf an operator action was performed (§27.12, roadmap T-2).
    /// Null for ordinary user/self actions. Hashed into <see cref="RecordHash"/> so
    /// the operator/subject pair is tamper-evident, never just a details string.
    /// </summary>
    public Guid? OnBehalfOfUserId { get; private set; }
    /// <summary>Hash of the previous audit record in the chain (SHA-256 hex). Null for first record.</summary>
    public string? PreviousHash { get; private set; }
    /// <summary>Hash of (this record's content + PreviousHash) for tamper detection.</summary>
    public string RecordHash { get; private set; }

    private AuditLog()
    {
        Action = string.Empty;
        EntityType = string.Empty;
        EntityId = string.Empty;
        ActorType = "Admin";
        RecordHash = string.Empty;
    }

    /// <summary>
    /// Creates an audit log entry with hash chaining for tamper detection.
    /// </summary>
    /// <param name="adminId">The ID of the actor (admin or user).</param>
    /// <param name="action">The action performed.</param>
    /// <param name="entityType">The type of entity affected.</param>
    /// <param name="entityId">The ID of the entity affected.</param>
    /// <param name="details">Optional details about the action.</param>
    /// <param name="previousHash">Hash of the previous audit record, or null if first record.</param>
    /// <param name="actorType">The type of actor: "Admin", "User", or "System". Defaults to "Admin" for backward compatibility.</param>
    /// <param name="onBehalfOfUserId">Subject on whose behalf the action was performed (§27.12, T-2). Null for self actions.</param>
    public AuditLog(Guid adminId, string action, string entityType, string entityId, string? details = null, string? previousHash = null, string actorType = "Admin", Guid? onBehalfOfUserId = null)
    {
        AdminId = adminId;
        Action = action;
        EntityType = entityType;
        EntityId = entityId;
        Details = details;
        ActorType = actorType;
        OnBehalfOfUserId = onBehalfOfUserId;
        PreviousHash = string.IsNullOrEmpty(previousHash) ? null : previousHash;
        RecordHash = ComputeHash(adminId, action, entityType, entityId, details, actorType, PreviousHash, onBehalfOfUserId);
    }

    /// <summary>
    /// Computes the SHA-256 hash for this audit record.
    /// The hash includes all content fields plus the previous record's hash.
    ///
    /// §27.12/T-2: the on-behalf-of subject is hashed in when present (a NULL subject
    /// contributes nothing, so every existing chain stays byte-identical — only
    /// on-behalf rows change their canonical string). A tampered/forged subject is
    /// therefore tamper-evident, and the operator/subject pair is never editable
    /// without breaking the chain.
    /// </summary>
    public static string ComputeHash(
        Guid adminId, string action, string entityType, string entityId,
        string? details, string? actorType, string? previousHash, Guid? onBehalfOfUserId = null)
    {
        var sb = new StringBuilder();
        sb.Append(adminId.ToString("N"));
        sb.Append('|').Append(action ?? "");
        sb.Append('|').Append(entityType ?? "");
        sb.Append('|').Append(entityId ?? "");
        sb.Append('|').Append(details ?? "");
        sb.Append('|').Append(actorType ?? "Admin");
        if (onBehalfOfUserId.HasValue)
            sb.Append('|').Append(onBehalfOfUserId.Value.ToString("N"));
        sb.Append('|').Append(previousHash ?? "");

        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString()));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    /// <summary>
    /// Re-links this record onto the current tail of the chain: stamps PreviousHash with the
    /// supplied previous record's hash and recomputes RecordHash over this record's content.
    /// Used by the repository on insert (so every write chains regardless of caller) and by the
    /// one-time backfill for records persisted before chaining was in place.
    /// </summary>
    public void Rechain(string? previousHash)
    {
        PreviousHash = string.IsNullOrEmpty(previousHash) ? null : previousHash;
        RecordHash = ComputeHash(AdminId, Action, EntityType, EntityId, Details, ActorType, PreviousHash, OnBehalfOfUserId);
    }

    /// <summary>
    /// Re-stamps CreatedAt/UpdatedAt. Called by <see cref="AdminRepository.AddAuditLogAsync"/>
    /// immediately before chaining so that CreatedAt order equals chain-append order.
    ///
    /// Why: the advisory lock serializes appends, but CreatedAt was historically stamped at
    /// construction time — a writer that acquired the lock later could carry an EARLIER
    /// timestamp than a row appended just before it, so the (CreatedAt, Id) chain walk read
    /// those correctly-linked rows as forks (two such false breaches observed live 2026-09-18,
    /// rows appended ~6ms apart during a concurrent-lockdown burst). CreatedAt is NOT part of
    /// <see cref="RecordHash"/>, so re-stamping never invalidates a link.
    ///
    /// When <paramref name="notBeforeUtc"/> (the current tail's CreatedAt) is supplied and
    /// the clock has not advanced past it, the stamp becomes tail + 1ms: CreatedAt is
    /// strictly increasing across the trail, so the (CreatedAt, Id) walk — whose Id
    /// tiebreak is a random Guid — can never see a tie to mis-order.
    /// </summary>
    public void StampAppendedAtUtc(DateTime? notBeforeUtc = null)
    {
        var now = DateTime.UtcNow;
        if (notBeforeUtc.HasValue && notBeforeUtc.Value >= now)
            now = notBeforeUtc.Value.AddMilliseconds(1);
        CreatedAt = now;
        UpdatedAt = now;
    }
}

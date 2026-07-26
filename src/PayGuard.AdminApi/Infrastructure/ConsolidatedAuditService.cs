using Microsoft.EntityFrameworkCore;
using PayGuard.Admin.Application;
using PayGuard.Escrow.Infrastructure;
using PayGuard.Identity.Infrastructure;
using PayGuard.Admin.Infrastructure;

namespace PayGuard.AdminApi.Infrastructure;

/// <summary>
/// Service that provides a consolidated view of all append-only audit/event sources.
/// Queries admin.audit_logs, escrow.ledger_entries, scoring.trust_score_event_ledger,
/// and admin.system_configuration_history — all unified into a single, time-ordered feed.
/// </summary>
public class ConsolidatedAuditService
{
    private readonly AdminDbContext _adminDb;
    private readonly EscrowDbContext _escrowDb;
    private readonly IdentityDbContext _identityDb;
    private readonly ILogger<ConsolidatedAuditService> _logger;

    public ConsolidatedAuditService(
        AdminDbContext adminDb,
        EscrowDbContext escrowDb,
        IdentityDbContext identityDb,
        ILogger<ConsolidatedAuditService> logger)
    {
        _adminDb = adminDb;
        _escrowDb = escrowDb;
        _identityDb = identityDb;
        _logger = logger;
    }

    /// <summary>
    /// Queries all event sources and returns a unified, time-sorted, paginated result.
    /// Each source is queried independently with generous limits, sorted client-side.
    /// </summary>
    public async Task<ConsolidatedAuditResult> GetConsolidatedAuditAsync(
        int page = 1,
        int pageSize = 50,
        string? source = null,
        string? search = null,
        DateTime? fromDate = null,
        DateTime? toDate = null)
    {
        var tasks = new List<Task<List<ConsolidatedAuditEvent>>>();

        // Query each source in parallel (unless filtered to a specific source)
        if (string.IsNullOrEmpty(source) || source == "admin")
        {
            tasks.Add(GetAdminAuditLogsAsync(search, fromDate, toDate));
        }
        if (string.IsNullOrEmpty(source) || source == "escrow")
        {
            tasks.Add(GetEscrowLedgerEntriesAsync(search, fromDate, toDate));
        }
        if (string.IsNullOrEmpty(source) || source == "trust_score")
        {
            tasks.Add(GetTrustScoreEventsAsync(search, fromDate, toDate));
        }
        if (string.IsNullOrEmpty(source) || source == "config")
        {
            tasks.Add(GetConfigHistoryAsync(search, fromDate, toDate));
        }

        var results = await Task.WhenAll(tasks);
        var allEvents = results.SelectMany(r => r).ToList();

        // Sort by timestamp descending (most recent first)
        allEvents.Sort((a, b) => b.Timestamp.CompareTo(a.Timestamp));

        var totalCount = allEvents.Count;
        var skip = (Math.Max(page, 1) - 1) * Math.Clamp(pageSize, 1, 200);
        var items = allEvents.Skip(skip).Take(Math.Clamp(pageSize, 1, 200)).ToList();

        return new ConsolidatedAuditResult(page, pageSize, totalCount, items);
    }

    private async Task<List<ConsolidatedAuditEvent>> GetAdminAuditLogsAsync(
        string? search, DateTime? fromDate, DateTime? toDate)
    {
        try
        {
            IQueryable<Admin.Domain.AuditLog> query = _adminDb.AuditLogs.AsNoTracking();

            if (!string.IsNullOrWhiteSpace(search))
                query = query.Where(l =>
                    l.Action.Contains(search) ||
                    l.EntityType.Contains(search) ||
                    (l.Details != null && l.Details.Contains(search)));

            if (fromDate.HasValue)
                query = query.Where(l => l.CreatedAt >= fromDate.Value);
            if (toDate.HasValue)
                query = query.Where(l => l.CreatedAt <= toDate.Value);

            var logs = await query
                .OrderByDescending(l => l.CreatedAt)
                .Take(1000)
                .ToListAsync();

            // Resolve admin IDs to names
            var adminIds = logs.Where(l => l.AdminId != Guid.Empty)
                .Select(l => l.AdminId)
                .Distinct()
                .ToList();

            var nameMap = new Dictionary<Guid, string>();
            if (adminIds.Count > 0)
            {
                var users = await _identityDb.Users
                    .Where(u => adminIds.Contains(u.Id))
                    .Select(u => new { u.Id, Name = u.FirstName + " " + u.LastName })
                    .ToListAsync();
                foreach (var u in users)
                    nameMap[u.Id] = u.Name;
            }

            return logs.Select(l => new ConsolidatedAuditEvent(
                Source: "admin",
                EventType: l.Action,
                ActorId: l.AdminId.ToString(),
                ActorName: nameMap.TryGetValue(l.AdminId, out var name) ? name : l.AdminId.ToString("N")[..8],
                EntityId: l.EntityId,
                Details: l.Details ?? l.Action,
                Timestamp: l.CreatedAt
            )).ToList();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to query admin audit logs for consolidated view");
            return new List<ConsolidatedAuditEvent>();
        }
    }

    private async Task<List<ConsolidatedAuditEvent>> GetEscrowLedgerEntriesAsync(
        string? search, DateTime? fromDate, DateTime? toDate)
    {
        try
        {
            IQueryable<Escrow.Domain.LedgerEntry> query = _escrowDb.LedgerEntries.AsNoTracking();

            if (!string.IsNullOrWhiteSpace(search))
                query = query.Where(e =>
                    (e.Reason != null && e.Reason.Contains(search)) ||
                    e.EntryType.ToString().Contains(search));

            if (fromDate.HasValue)
                query = query.Where(e => e.CreatedAt >= fromDate.Value);
            if (toDate.HasValue)
                query = query.Where(e => e.CreatedAt <= toDate.Value);

            var entries = await query
                .OrderByDescending(e => e.CreatedAt)
                .Take(1000)
                .ToListAsync();

            return entries.Select(e => new ConsolidatedAuditEvent(
                Source: "escrow",
                EventType: $"Ledger/{e.EntryType}",
                ActorId: e.ActorId.ToString(),
                ActorName: null,
                EntityId: e.TransactionId.ToString(),
                Details: $"{e.Reason ?? e.EntryType.ToString()} | ₦{Math.Abs(e.AmountKobo) / 100m:F2} {(e.AmountKobo >= 0 ? "CR" : "DR")}",
                Timestamp: e.CreatedAt
            )).ToList();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to query escrow ledger entries for consolidated view");
            return new List<ConsolidatedAuditEvent>();
        }
    }

    private async Task<List<ConsolidatedAuditEvent>> GetTrustScoreEventsAsync(
        string? search, DateTime? fromDate, DateTime? toDate)
    {
        try
        {
            IQueryable<Identity.Domain.TrustScoreEventLedger> query = _identityDb.TrustScoreEventLedgers.AsNoTracking();

            if (!string.IsNullOrWhiteSpace(search))
                query = query.Where(e =>
                    e.ReasonText.Contains(search) ||
                    e.EventType.ToString().Contains(search));

            if (fromDate.HasValue)
                query = query.Where(e => e.CreatedAt >= fromDate.Value);
            if (toDate.HasValue)
                query = query.Where(e => e.CreatedAt <= toDate.Value);

            var entries = await query
                .OrderByDescending(e => e.CreatedAt)
                .Take(1000)
                .ToListAsync();

            return entries.Select(e => new ConsolidatedAuditEvent(
                Source: "trust_score",
                EventType: $"TrustScore/{e.EventType}",
                ActorId: e.UserId.ToString(),
                ActorName: null,
                EntityId: e.RelatedTransactionId?.ToString() ?? e.RelatedDisputeId?.ToString(),
                Details: $"{e.ReasonText} (score: {e.RunningStandingScoreAfter}, delta: {e.AppliedScoreDelta:F1})",
                Timestamp: e.CreatedAt
            )).ToList();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to query trust score events for consolidated view");
            return new List<ConsolidatedAuditEvent>();
        }
    }

    private async Task<List<ConsolidatedAuditEvent>> GetConfigHistoryAsync(
        string? search, DateTime? fromDate, DateTime? toDate)
    {
        try
        {
            IQueryable<Admin.Domain.SystemConfigurationHistory> query = _adminDb.ConfigurationHistory.AsNoTracking();

            if (!string.IsNullOrWhiteSpace(search))
                query = query.Where(h =>
                    h.Key.Contains(search) ||
                    h.Action.Contains(search) ||
                    h.Reason.Contains(search));

            if (fromDate.HasValue)
                query = query.Where(h => h.ChangedAt >= fromDate.Value);
            if (toDate.HasValue)
                query = query.Where(h => h.ChangedAt <= toDate.Value);

            var entries = await query
                .OrderByDescending(h => h.ChangedAt)
                .Take(1000)
                .ToListAsync();

            // Resolve admin IDs to names
            var adminIds = entries.Where(e => e.ChangedBy != Guid.Empty)
                .Select(e => e.ChangedBy)
                .Distinct()
                .ToList();

            var nameMap = new Dictionary<Guid, string>();
            if (adminIds.Count > 0)
            {
                var users = await _identityDb.Users
                    .Where(u => adminIds.Contains(u.Id))
                    .Select(u => new { u.Id, Name = u.FirstName + " " + u.LastName })
                    .ToListAsync();
                foreach (var u in users)
                    nameMap[u.Id] = u.Name;
            }

            return entries.Select(e => new ConsolidatedAuditEvent(
                Source: "config",
                EventType: $"Config/{e.Action}",
                ActorId: e.ChangedBy.ToString(),
                ActorName: nameMap.TryGetValue(e.ChangedBy, out var name) ? name : e.ChangedBy.ToString("N")[..8],
                EntityId: e.Key,
                Details: $"{e.Reason} | \"{e.OldValueMasked ?? "(new)"}\" → \"{e.NewValueMasked}\"",
                Timestamp: e.ChangedAt
            )).ToList();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to query config history for consolidated view");
            return new List<ConsolidatedAuditEvent>();
        }
    }
}

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PayGuard.Admin.Domain;

namespace PayGuard.Admin.Infrastructure;

public class AdminRepository
{
    private readonly AdminDbContext _context;
    private readonly ILogger<AdminRepository> _logger;

    public AdminRepository(AdminDbContext context, ILogger<AdminRepository> logger)
    {
        _context = context;
        _logger = logger;
    }    public async Task<IReadOnlyList<AuditLog>> GetAuditLogsAsync(
        int skip,

        int take,
        string? entityType = null,
        string? action = null,
        Guid? adminId = null,
        DateTime? fromDate = null,
        DateTime? toDate = null,
        string? actorType = null,
        string? search = null)
    {
        // P2 regression guard (2201X): negative OFFSET is a Postgres-level error.
        skip = Math.Max(skip, 0);

        IQueryable<AuditLog> query = _context.AuditLogs;

        if (!string.IsNullOrWhiteSpace(entityType))
            query = query.Where(l => l.EntityType == entityType);

        if (!string.IsNullOrWhiteSpace(action))
            query = query.Where(l => l.Action.Contains(action));

        if (adminId.HasValue)
            query = query.Where(l => l.AdminId == adminId.Value);

        if (fromDate.HasValue)
            query = query.Where(l => l.CreatedAt >= fromDate.Value);

        if (toDate.HasValue)
            query = query.Where(l => l.CreatedAt <= toDate.Value);

        if (!string.IsNullOrWhiteSpace(actorType))
            query = query.Where(l => l.ActorType == actorType);

        if (!string.IsNullOrWhiteSpace(search))
            query = query.Where(l =>
                l.AdminId.ToString().Contains(search) ||
                l.Action.Contains(search) ||
                l.EntityType.Contains(search) ||
                l.EntityId.Contains(search) ||
                (l.Details != null && l.Details.Contains(search)));

        query = query.OrderByDescending(l => l.CreatedAt);

        return await query
            .Skip(skip)
            .Take(take)
            .ToListAsync();
    }

    /// <summary>
    /// Persists an audit record chained onto the current tail of the hash chain.
    ///
    /// The record's PreviousHash/RecordHash are stamped here from the actual tail
    /// (CreatedAt/Id order — the same order VerifyChainAsync walks) rather than trusting
    /// whatever previousHash callers pass, so every write — middleware, services, hosted
    /// workers — chains correctly by construction. On Postgres, concurrent writers are
    /// serialized with an advisory transaction lock so the chain can never fork; other
    /// providers (e.g. the EF InMemory test provider) take the simpler no-lock path.
    /// </summary>
    /// <remarks>Virtual so tests can stub audit persistence when exercising controllers that write audit events.</remarks>
    public virtual async Task AddAuditLogAsync(AuditLog log)
    {
        if (_context.Database.IsNpgsql())
        {
            var ownsTransaction = _context.Database.CurrentTransaction is null;
            if (ownsTransaction)
                await _context.Database.BeginTransactionAsync();

            try
            {
                await _context.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(hashtext('pg_audit_chain'))");
                // Stamp AFTER acquiring the lock so CreatedAt order == append order —
                // the chain walk (CreatedAt, Id) would otherwise misread correctly-linked
                // rows as forks when lock acquisition inverts vs construction timestamps
                // (see AuditLog.StampAppendedAtUtc). The tail's CreatedAt floor keeps
                // stamps strictly increasing, eliminating ties whose random-Guid
                // tiebreak could mis-order.
                var (tailHash, tailCreatedAt) = await GetLastAuditRecordAsync();
                log.StampAppendedAtUtc(tailCreatedAt);
                log.Rechain(tailHash);
                await _context.AuditLogs.AddAsync(log);
                await _context.ImmutableAuditOutbox.AddAsync(new ImmutableAuditOutbox(log));
                await _context.SaveChangesAsync();

                if (ownsTransaction)
                    await _context.Database.CommitTransactionAsync();
            }
            catch
            {
                if (ownsTransaction && _context.Database.CurrentTransaction is not null)
                    await _context.Database.RollbackTransactionAsync();
                throw;
            }
        }
        else
        {
            // Same stamping contract as the Npgsql branch: append order == CreatedAt order.
            var (tailHash, tailCreatedAt) = await GetLastAuditRecordAsync();
            log.StampAppendedAtUtc(tailCreatedAt);
            log.Rechain(tailHash);
            await _context.AuditLogs.AddAsync(log);
            await _context.ImmutableAuditOutbox.AddAsync(new ImmutableAuditOutbox(log));
            await _context.SaveChangesAsync();
        }
    }

    /// <summary>Hash + CreatedAt of the current tail record — the hash the next record
    /// must chain onto, and the floor for the next record's strictly-increasing stamp.</summary>
    private async Task<(string? Hash, DateTime? CreatedAt)> GetLastAuditRecordAsync(CancellationToken ct = default)
    {
        var tail = await _context.AuditLogs
            .OrderByDescending(l => l.CreatedAt)
            .ThenByDescending(l => l.Id)
            .Select(l => new { l.RecordHash, l.CreatedAt })
            .FirstOrDefaultAsync(ct);
        return (string.IsNullOrEmpty(tail?.RecordHash) ? null : tail.RecordHash, tail?.CreatedAt);
    }

    /// <summary>
    /// Fetches audit logs in CreatedAt order (ties broken by Id) for hash-chain
    /// verification and verifiable export. Optionally scoped to a date range.
    /// </summary>
    public async Task<IReadOnlyList<AuditLog>> GetAuditLogsForVerificationAsync(
        DateTime? fromDate = null,
        DateTime? toDate = null,
        CancellationToken ct = default)
    {
        IQueryable<AuditLog> query = _context.AuditLogs;

        if (fromDate.HasValue)
            query = query.Where(l => l.CreatedAt >= fromDate.Value);

        if (toDate.HasValue)
            query = query.Where(l => l.CreatedAt <= toDate.Value);

        return await query
            .OrderBy(l => l.CreatedAt)
            .ThenBy(l => l.Id)
            .ToListAsync(ct);
    }

    /// <summary>
    /// Counts audit logs created strictly before the given cutoff (retention window).
    /// </summary>
    public async Task<long> CountAuditLogsBeforeAsync(DateTime cutoff, CancellationToken ct = default)
    {
        return await _context.AuditLogs
            .LongCountAsync(l => l.CreatedAt < cutoff, ct);
    }

    public async Task<SystemConfiguration?> GetConfigurationByKeyAsync(string key) =>
        await _context.SystemConfigurations.FirstOrDefaultAsync(c => c.Key == key);

    /// <summary>
    /// Reads a configuration value verbatim, WITHOUT the secret masking applied on read
    /// paths. Server-side security decisions that must compare the real value (the
    /// lockdown bypass token) cannot use the masked projection: GetMaskedValue() returns
    /// the constant "****" for any secret of 4 characters or fewer, so comparing against
    /// it both fails open and never matches a real token.
    /// </summary>
    public async Task<string?> GetRawConfigurationValueAsync(string key) =>
        await _context.SystemConfigurations
            .Where(c => c.Key == key)
            .Select(c => (string?)c.Value)
            .FirstOrDefaultAsync();

    public async Task<IReadOnlyList<SystemConfiguration>> GetAllConfigurationsAsync() =>
        await _context.SystemConfigurations
            .OrderBy(c => c.Key)
            .ToListAsync();

    public async Task<int> GetAuditLogCountAsync(
        string? entityType = null,
        string? action = null,
        Guid? adminId = null,
        DateTime? fromDate = null,
        DateTime? toDate = null,
        string? actorType = null,
        string? search = null)
    {
        IQueryable<AuditLog> query = _context.AuditLogs;

        if (!string.IsNullOrWhiteSpace(entityType))
            query = query.Where(l => l.EntityType == entityType);

        if (!string.IsNullOrWhiteSpace(action))
            query = query.Where(l => l.Action.Contains(action));

        if (adminId.HasValue)
            query = query.Where(l => l.AdminId == adminId.Value);

        if (fromDate.HasValue)
            query = query.Where(l => l.CreatedAt >= fromDate.Value);

        if (toDate.HasValue)
            query = query.Where(l => l.CreatedAt <= toDate.Value);

        if (!string.IsNullOrWhiteSpace(actorType))
            query = query.Where(l => l.ActorType == actorType);

        if (!string.IsNullOrWhiteSpace(search))
            query = query.Where(l =>
                l.AdminId.ToString().Contains(search) ||
                l.Action.Contains(search) ||
                l.EntityType.Contains(search) ||
                l.EntityId.Contains(search) ||
                (l.Details != null && l.Details.Contains(search)));

        return await query.CountAsync();
    }

    public async Task AddConfigurationAsync(SystemConfiguration config)
    {
        await _context.SystemConfigurations.AddAsync(config);
        await _context.SaveChangesAsync();
    }

    public async Task UpdateConfigurationAsync(SystemConfiguration config)
    {
        _context.SystemConfigurations.Update(config);
        await _context.SaveChangesAsync();
    }

    // ── Approval Requests ────────────────────────────────────────────

    public async Task<IReadOnlyList<ApprovalRequest>> GetPendingApprovalRequestsAsync(int skip, int take)
    {
        // P2 regression guard (2201X): negative OFFSET is a Postgres-level error.
        skip = Math.Max(skip, 0);
        return await _context.ApprovalRequests
            .Where(a => a.Status == ApprovalStatus.Pending)
            .OrderByDescending(a => a.CreatedAt)
            .Skip(skip)
            .Take(take)
            .ToListAsync();
    }

    public async Task<int> GetPendingApprovalCountAsync()
    {
        return await _context.ApprovalRequests
            .CountAsync(a => a.Status == ApprovalStatus.Pending);
    }

    public async Task<ApprovalRequest?> GetApprovalRequestByIdAsync(Guid id)
    {
        return await _context.ApprovalRequests
            .FirstOrDefaultAsync(a => a.Id == id);
    }

    public async Task<ApprovalRequest?> GetPendingApprovalForTransactionAsync(
        Guid transactionId, ApprovalRequestType type)
    {
        return await _context.ApprovalRequests
            .Where(a => a.TransactionId == transactionId
                && a.RequestType == type
                && a.Status == ApprovalStatus.Pending)
            .FirstOrDefaultAsync();
    }

    public async Task AddApprovalRequestAsync(ApprovalRequest request)
    {
        await _context.ApprovalRequests.AddAsync(request);
        await _context.SaveChangesAsync();
    }

    public async Task UpdateApprovalRequestAsync(ApprovalRequest request)
    {
        _context.ApprovalRequests.Update(request);
        await _context.SaveChangesAsync();
    }

    public async Task<decimal> GetMakerCheckerThresholdKoboAsync()
    {
        var config = await _context.SystemConfigurations
            .FirstOrDefaultAsync(c => c.Key == "MAKER_CHECKER_THRESHOLD_KOBO");

        if (config is null || !decimal.TryParse(config.Value, out var threshold))
            return 0m; // Default: no threshold (all releases require approval)

        return threshold;
    }

    // ── Configuration Governance (§13) ───────────────────────────────

    public async Task<IReadOnlyList<SystemConfiguration>> GetConfigurationsByTierAsync(ConfigTier? tierFilter)
    {
        IQueryable<SystemConfiguration> query = _context.SystemConfigurations
            .OrderBy(c => c.Category).ThenBy(c => c.Key);

        if (tierFilter.HasValue)
            query = query.Where(c => c.Tier == tierFilter.Value);

        return await query.ToListAsync();
    }

    public async Task<IReadOnlyList<SystemConfiguration>> GetConfigurationsByPrefixAsync(string prefix)
    {
        return await _context.SystemConfigurations
            .Where(c => c.Key.StartsWith(prefix))
            .OrderBy(c => c.Key)
            .ToListAsync();
    }

    public async Task<IReadOnlyList<SystemConfigurationHistory>> GetConfigurationHistoryAsync(
        string key, int skip, int take)
    {
        // P2 regression guard (2201X): negative OFFSET is a Postgres-level error.
        skip = Math.Max(skip, 0);
        return await _context.ConfigurationHistory
            .Where(h => h.Key == key)
            .OrderByDescending(h => h.ChangedAt)
            .Skip(skip)
            .Take(take)
            .ToListAsync();
    }

    public async Task AddConfigurationHistoryAsync(SystemConfigurationHistory history)
    {
        await _context.ConfigurationHistory.AddAsync(history);
        await _context.SaveChangesAsync();
    }

    public async Task<SystemConfiguration?> GetConfigurationByIdAsync(Guid id)
    {
        return await _context.SystemConfigurations.FindAsync(id);
    }

    public async Task<ApprovalRequest?> GetPendingConfigChangeApprovalAsync(string configKey)
    {
        // Scoped to the requested key: without the ConfigKey filter this returned the most
        // recent pending config change for *any* key, so one stuck request silently swallowed
        // every later change request (the caller then reported it as "already pending" for a
        // key that had no request at all).
        return await _context.ApprovalRequests
            .Where(a => a.ConfigKey == configKey)
            .Where(a => a.RequestType == ApprovalRequestType.ConfigChangeTier2
                || a.RequestType == ApprovalRequestType.ConfigChangeTier3)
            .Where(a => a.Status == ApprovalStatus.Pending)
            .OrderByDescending(a => a.CreatedAt)
            .FirstOrDefaultAsync();
    }

    // ── Break-Glass Access ────────────────────────────────────────────

    public async Task<IReadOnlyList<BreakGlassAccess>> GetActiveBreakGlassSessionsAsync()
    {
        return await _context.BreakGlassAccesses
            .Where(b => b.Status == BreakGlassStatus.Active)
            .OrderByDescending(b => b.CreatedAt)
            .ToListAsync();
    }

    public async Task<IReadOnlyList<BreakGlassAccess>> GetAllBreakGlassSessionsAsync(int skip, int take)
    {
        // P2 regression guard (2201X): negative OFFSET is a Postgres-level error.
        skip = Math.Max(skip, 0);
        return await _context.BreakGlassAccesses
            .OrderByDescending(b => b.CreatedAt)
            .Skip(skip)
            .Take(take)
            .ToListAsync();
    }

    public async Task<int> GetBreakGlassSessionCountAsync()
    {
        return await _context.BreakGlassAccesses.CountAsync();
    }

    public async Task<BreakGlassAccess?> GetBreakGlassSessionByIdAsync(Guid id)
    {
        return await _context.BreakGlassAccesses.FindAsync(id);
    }

    public async Task AddBreakGlassSessionAsync(BreakGlassAccess session)
    {
        await _context.BreakGlassAccesses.AddAsync(session);
        await _context.SaveChangesAsync();
    }

    public async Task UpdateBreakGlassSessionAsync(BreakGlassAccess session)
    {
        _context.BreakGlassAccesses.Update(session);
        await _context.SaveChangesAsync();
    }

    public async Task<bool> IsBreakGlassActiveForAspectAsync(BreakGlassAspect aspect)
    {
        return await _context.BreakGlassAccesses
            .AnyAsync(b => b.Status == BreakGlassStatus.Active
                && b.ExpiresAt > DateTime.UtcNow
                && (b.Aspect == aspect || b.Aspect == BreakGlassAspect.All));
    }

    public async Task<int> ExpireStaleBreakGlassSessionsAsync()
    {
        var now = DateTime.UtcNow;
        var expired = await _context.BreakGlassAccesses
            .Where(b => b.Status == BreakGlassStatus.Active && b.ExpiresAt <= now)
            .ExecuteUpdateAsync(s => s
                .SetProperty(b => b.Status, BreakGlassStatus.Expired)
                .SetProperty(b => b.ResolvedAt, now)
                .SetProperty(b => b.UpdatedAt, now));

        if (expired > 0)
            _logger.LogInformation("Expired {Count} stale break-glass session(s)", expired);
        return expired;
    }

    // ── Error Events ──────────────────────────────────────────────────

    public async Task AddErrorEventAsync(ErrorEvent errorEvent)
    {
        await _context.ErrorEvents.AddAsync(errorEvent);
        await _context.SaveChangesAsync();
    }

    /// <summary>
    /// Persists a batch of captured error-log entries (from the Serilog error sink) in a single
    /// insert. Writes through the repository directly so persistence emits no log events of its own.
    /// Returns the persisted entities (with their GUIDs) so callers can mirror them into the
    /// immutable store with matching identifiers.
    /// Messages are normalized to a single line and truncated with a trailing "..." so the
    /// admin Error Events list always shows compact one-liners.
    /// </summary>
    public async Task<IReadOnlyList<ErrorEvent>> PersistErrorEvents(IEnumerable<PayGuard.Admin.Infrastructure.Logging.ErrorLogEntry> entries, CancellationToken cancellationToken = default)
    {
        var events = entries
            .Select(e => new ErrorEvent(
                e.Source,
                e.Category,
                e.Severity,
                PayGuard.Admin.Infrastructure.ImmuDbErrorEventStore.NormalizeMessage(e.Message),
                Truncate(e.ExceptionType, 200),
                e.StackTrace,
                Truncate(e.CorrelationId, 64),
                e.UserId,
                null,
                e.Metadata))
            .ToList();

        if (events.Count == 0)
            return events;

        await _context.ErrorEvents.AddRangeAsync(events, cancellationToken);
        await _context.SaveChangesAsync(cancellationToken);
        return events;
    }

    private static string? Truncate(string? value, int maxLength)
    {
        if (string.IsNullOrEmpty(value)) return value;
        return value.Length <= maxLength ? value : value[..maxLength];
    }

    private static IQueryable<ErrorEvent> ApplyErrorEventFilters(
        IQueryable<ErrorEvent> query,
        ErrorSeverity? minSeverity = null,
        ErrorSource? source = null,
        ErrorCategory? category = null,
        bool? unresolvedOnly = null,
        DateTime? fromDate = null,
        DateTime? toDate = null,
        bool? fixedOnly = null)
    {
        if (minSeverity.HasValue)
            query = query.Where(e => e.Severity >= minSeverity.Value);

        if (source.HasValue)
            query = query.Where(e => e.Source == source.Value);

        if (category.HasValue)
            query = query.Where(e => e.Category == category.Value);

        if (unresolvedOnly == true)
            query = query.Where(e => !e.IsResolved);

        if (fixedOnly == true)
            query = query.Where(e => e.IsResolved);
        else if (fixedOnly == false)
            query = query.Where(e => !e.IsResolved);

        if (fromDate.HasValue)
            query = query.Where(e => e.CreatedAt >= fromDate.Value);

        if (toDate.HasValue)
            query = query.Where(e => e.CreatedAt <= toDate.Value);

        return query;
    }

    public async Task<IReadOnlyList<ErrorEvent>> GetErrorEventsAsync(
        int skip, int take,
        ErrorSeverity? minSeverity = null,
        ErrorSource? source = null,
        ErrorCategory? category = null,
        bool? unresolvedOnly = null,
        DateTime? fromDate = null,
        DateTime? toDate = null,
        bool? fixedOnly = null)
    {
        // P2 regression guard (2201X): negative OFFSET is a Postgres-level error.
        skip = Math.Max(skip, 0);
        var query = ApplyErrorEventFilters(
            _context.ErrorEvents, minSeverity, source, category,
            unresolvedOnly, fromDate, toDate, fixedOnly);

        return await query
            .OrderByDescending(e => e.CreatedAt)
            .Skip(skip)
            .Take(take)
            .ToListAsync();
    }

    /// <summary>
    /// Counts error events matching the same filters as <see cref="GetErrorEventsAsync"/>
    /// (all pages), so list endpoints can report an accurate total for pagination.
    /// </summary>
    public async Task<int> GetErrorEventTotalCountAsync(
        ErrorSeverity? minSeverity = null,
        ErrorSource? source = null,
        ErrorCategory? category = null,
        bool? unresolvedOnly = null,
        DateTime? fromDate = null,
        DateTime? toDate = null,
        bool? fixedOnly = null)
    {
        var query = ApplyErrorEventFilters(
            _context.ErrorEvents, minSeverity, source, category,
            unresolvedOnly, fromDate, toDate, fixedOnly);

        return await query.CountAsync();
    }

    public async Task<int> GetErrorEventCountAsync(
        bool? unresolvedOnly = null,
        ErrorSeverity? minSeverity = null)
    {
        IQueryable<ErrorEvent> query = _context.ErrorEvents;

        if (unresolvedOnly == true)
            query = query.Where(e => !e.IsResolved);

        if (minSeverity.HasValue)
            query = query.Where(e => e.Severity >= minSeverity.Value);

        return await query.CountAsync();
    }

    public async Task<ErrorEvent?> GetErrorEventByIdAsync(Guid id)
    {
        return await _context.ErrorEvents.FindAsync(id);
    }

    public async Task UpdateErrorEventAsync(ErrorEvent errorEvent)
    {
        _context.ErrorEvents.Update(errorEvent);
        await _context.SaveChangesAsync();
    }

    public async Task<IReadOnlyList<ErrorEvent>> GetErrorEventsForTrendsAsync(int days)
    {
        var from = DateTime.UtcNow.AddDays(-days);
        return await _context.ErrorEvents
            .Where(e => e.CreatedAt >= from)
            .OrderBy(e => e.CreatedAt)
            .ToListAsync();
    }

    /// <summary>
    /// All error events for whole-backlog analytics (e.g. per-group time-to-fix).
    /// Reads the PostgreSQL mirror — the authoritative source for resolution state
    /// including <see cref="ErrorEvent.FixedAt"/>. No tracking: read-only projection.
    /// </summary>
    public async Task<IReadOnlyList<ErrorEvent>> GetAllErrorEventsForTriageAsync()
    {
        return await _context.ErrorEvents
            .AsNoTracking()
            .ToListAsync();
    }
}

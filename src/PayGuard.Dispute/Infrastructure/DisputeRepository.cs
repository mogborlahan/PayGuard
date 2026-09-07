using Microsoft.EntityFrameworkCore;
using PayGuard.Dispute.Domain;
using PayGuard.Shared.Enums;

namespace PayGuard.Dispute.Infrastructure;

using Dispute = PayGuard.Dispute.Domain.Dispute;

public class DisputeRepository
{
    private readonly DisputeDbContext _context;

    public DisputeRepository(DisputeDbContext context)
    {
        _context = context;
    }

    public async Task<Dispute?> GetByIdAsync(Guid id) =>
        await _context.Disputes
            .Include(d => d.Evidence)
            .Include(d => d.Messages)
            .FirstOrDefaultAsync(d => d.Id == id);

    public async Task<IReadOnlyList<Dispute>> GetByUserAsync(Guid userId) =>
        await _context.Disputes
            .Include(d => d.Evidence)
            .Include(d => d.Messages)
            .Where(d => d.OpenedBy == userId)
            .OrderByDescending(d => d.CreatedAt)
            .ToListAsync();

    public async Task<IReadOnlyList<Dispute>> GetByTransactionAsync(Guid transactionId) =>
        await _context.Disputes
            .Include(d => d.Evidence)
            .Include(d => d.Messages)
            .Where(d => d.TransactionId == transactionId)
            .OrderByDescending(d => d.CreatedAt)
            .ToListAsync();

    public async Task<IReadOnlyList<Dispute>> GetByTransactionIdsAsync(IReadOnlyList<Guid> transactionIds)
    {
        if (transactionIds.Count == 0)
            return Array.Empty<Dispute>();

        return await _context.Disputes
            .Include(d => d.Evidence)
            .Include(d => d.Messages)
            .Where(d => transactionIds.Contains(d.TransactionId))
            .OrderByDescending(d => d.CreatedAt)
            .ToListAsync();
    }

    public virtual async Task<IReadOnlyList<Dispute>> GetByStatusAsync(DisputeStatus status) =>
        await _context.Disputes
            .Include(d => d.Evidence)
            .Include(d => d.Messages)
            .Where(d => d.Status == status)
            .OrderByDescending(d => d.CreatedAt)
            .ToListAsync();

    public async Task AddAsync(Dispute dispute)
    {
        await _context.Disputes.AddAsync(dispute);
        await _context.SaveChangesAsync();
    }

    public async Task<IReadOnlyList<DisputeMessage>> GetMessagesAsync(Guid disputeId,
        DateTimeOffset? before = null, int? limit = null)
    {
        var query = _context.DisputeMessages
            .Where(m => m.DisputeId == disputeId);
        if (before.HasValue)
            query = query.Where(m => m.CreatedAt < before.Value);

        var items = await query
            .OrderByDescending(m => m.CreatedAt)
            .Take(Math.Min(limit ?? 100, 100))
            .ToListAsync();
        return items.OrderBy(m => m.CreatedAt).ToList();
    }

    public async Task AddMessageAsync(DisputeMessage message)
    {
        await _context.DisputeMessages.AddAsync(message);
        await _context.SaveChangesAsync();
    }

    public virtual async Task UpdateAsync(Dispute dispute)
    {
        // Deterministic state management — do NOT use graph Update() and do NOT let
        // implicit DetectChanges run while orchestrating states: both mark a brand-new
        // child that carries a client-set key (e.g. freshly added DisputeEvidence) as
        // Modified, emitting an UPDATE against the append-only evidence/messages tables
        // (blocked by the DB triggers, surfaced as a bogus concurrency failure).
        // Plan: root Modified, children loaded by GetByIdAsync stay Unchanged, only
        // genuinely new (Detached) children are promoted to Added → pure INSERTs.
        _context.ChangeTracker.AutoDetectChangesEnabled = false;
        try
        {
            var root = _context.Entry(dispute);
            var newEvidence = dispute.Evidence
                .Where(e => _context.Entry(e).State == EntityState.Detached).ToList();
            var newMessages = dispute.Messages
                .Where(m => _context.Entry(m).State == EntityState.Detached).ToList();

            if (root.State == EntityState.Detached)
                _context.Disputes.Attach(dispute);
            root.State = EntityState.Modified;

            foreach (var evidence in newEvidence)
                _context.Entry(evidence).State = EntityState.Added;
            foreach (var message in newMessages)
                _context.Entry(message).State = EntityState.Added;
        }
        finally
        {
            _context.ChangeTracker.AutoDetectChangesEnabled = true;
        }

        await _context.SaveChangesAsync();
    }

    /// <summary>Open or UnderReview disputes whose admin SLA has elapsed — for the SLA watchdog.</summary>
    public virtual async Task<IReadOnlyList<Dispute>> GetSlaOverdueAsync(DateTime cutoff)
    {
        return await _context.Disputes
            .Include(d => d.Evidence)
            .Include(d => d.Messages)
            .Where(d => (d.Status == DisputeStatus.Open || d.Status == DisputeStatus.UnderReview)
                        && d.SlaDeadline.HasValue && d.SlaDeadline.Value <= cutoff)
            .OrderBy(d => d.SlaDeadline)
            .ToListAsync();
    }

    /// <summary>Resolved or Dismissed disputes past their appeal window — for the appeal-expiry watchdog.</summary>
    public virtual async Task<IReadOnlyList<Dispute>> GetAppealExpiredAsync(DateTime cutoff)
    {
        return await _context.Disputes
            .Include(d => d.Evidence)
            .Include(d => d.Messages)
            .Where(d => (d.Status == DisputeStatus.Resolved || d.Status == DisputeStatus.Dismissed)
                        && d.AppealDeadline.HasValue && d.AppealDeadline.Value <= cutoff)
            .OrderBy(d => d.AppealDeadline)
            .ToListAsync();
    }

    public async Task AddFaultLinkAsync(DisputeFaultLink faultLink)
    {
        await _context.DisputeFaultLinks.AddAsync(faultLink);
        await _context.SaveChangesAsync();
    }

    public async Task<DisputeFaultLink?> GetFaultLinkByDisputeAsync(Guid disputeId) =>
        await _context.DisputeFaultLinks
            .FirstOrDefaultAsync(f => f.DisputeId == disputeId);

    // ── Dispute resolution proposals (DB-enforced dual control) ────────

    public async Task AddProposalAsync(DisputeResolutionProposal proposal)
    {
        await _context.DisputeResolutionProposals.AddAsync(proposal);
        await _context.SaveChangesAsync();
    }

    public async Task<DisputeResolutionProposal?> GetProposalWithApprovalsAsync(Guid proposalId) =>
        await _context.DisputeResolutionProposals
            .Include(p => p.Approvals)
            .FirstOrDefaultAsync(p => p.Id == proposalId);

    /// <summary>Latest pending (neither executed nor rejected) proposal for a dispute, if any.</summary>
    public async Task<DisputeResolutionProposal?> GetPendingProposalAsync(Guid disputeId) =>
        await _context.DisputeResolutionProposals
            .Include(p => p.Approvals)
            .Where(p => p.DisputeId == disputeId && !p.Executed && !p.Rejected)
            .OrderByDescending(p => p.CreatedAt)
            .FirstOrDefaultAsync();

    /// <summary>
    /// All unresolved proposals awaiting a second admin's approval (spec §11 F).
    /// Returns newest-first across all disputes, with approvals eagerly loaded so
    /// the controller can compute quorum status without extra queries.
    /// </summary>
    public async Task<IReadOnlyList<DisputeResolutionProposal>> GetAllPendingProposalsAsync() =>
        await _context.DisputeResolutionProposals
            .Include(p => p.Approvals)
            .Where(p => !p.Executed && !p.Rejected)
            .OrderByDescending(p => p.CreatedAt)
            .ToListAsync();

    /// <summary>A single proposal with its approvals loaded.</summary>
    public async Task<DisputeResolutionProposal?> GetProposalByIdAsync(Guid proposalId) =>
        await _context.DisputeResolutionProposals
            .Include(p => p.Approvals)
            .FirstOrDefaultAsync(p => p.Id == proposalId);

    public async Task<IReadOnlyList<DisputeResolutionProposal>> GetProposalsByDisputeAsync(Guid disputeId) =>
        await _context.DisputeResolutionProposals
            .Include(p => p.Approvals)
            .Where(p => p.DisputeId == disputeId)
            .OrderByDescending(p => p.CreatedAt)
            .ToListAsync();

    /// <summary>
    /// The most recent executed proposal for a dispute, if any. Used to settle the dispute's bond
    /// (spec §9.1): the losing party's bps from the executed ruling decides whether the bond is
    /// slashed or released.
    /// </summary>
    public async Task<DisputeResolutionProposal?> GetExecutedProposalAsync(Guid disputeId) =>
        await _context.DisputeResolutionProposals
            .Where(p => p.DisputeId == disputeId && p.Executed)
            .OrderByDescending(p => p.CreatedAt)
            .FirstOrDefaultAsync();


    public async Task UpdateProposalAsync(DisputeResolutionProposal proposal)
    {
        // Deterministic state management — mirror DisputeRepository.UpdateAsync: the root is
        // Modified, and only genuinely new (Detached) approvals are promoted to Added so the
        // append-only approvals table sees pure INSERTs.
        _context.ChangeTracker.AutoDetectChangesEnabled = false;
        try
        {
            var root = _context.Entry(proposal);
            var newApprovals = proposal.Approvals
                .Where(a => _context.Entry(a).State == EntityState.Detached).ToList();

            if (root.State == EntityState.Detached)
                _context.DisputeResolutionProposals.Attach(proposal);
            root.State = EntityState.Modified;

            foreach (var approval in newApprovals)
                _context.Entry(approval).State = EntityState.Added;
        }
        finally
        {
            _context.ChangeTracker.AutoDetectChangesEnabled = true;
        }

        await _context.SaveChangesAsync();
    }

    // ── Admin accounts (senior escalation tier) ─────────────────────────

    public async Task<AdminAccount?> GetAdminAccountAsync(Guid userId) =>
        await _context.AdminAccounts.FirstOrDefaultAsync(a => a.UserId == userId);

    /// <summary>Adds the account if the user has none, otherwise updates active/senior flags.</summary>
    public async Task UpsertAdminAccountAsync(Guid userId, bool active, bool isSenior)
    {
        var existing = await _context.AdminAccounts.FirstOrDefaultAsync(a => a.UserId == userId);
        if (existing is null)
        {
            _context.AdminAccounts.Add(new AdminAccount
            {
                UserId = userId,
                Active = active,
                IsSenior = isSenior
            });
        }
        else
        {
            existing.Active = active;
            existing.IsSenior = isSenior;
        }
        await _context.SaveChangesAsync();
    }
}

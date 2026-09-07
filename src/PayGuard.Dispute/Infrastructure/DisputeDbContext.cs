using Microsoft.EntityFrameworkCore;
using PayGuard.Dispute.Domain;
using PayGuard.Shared.Enums;

namespace PayGuard.Dispute.Infrastructure;

using Dispute = PayGuard.Dispute.Domain.Dispute;

public class DisputeDbContext : DbContext
{
    public DbSet<Dispute> Disputes => Set<Dispute>();
    public DbSet<DisputeEvidence> DisputeEvidence => Set<DisputeEvidence>();
    public DbSet<DisputeMessage> DisputeMessages => Set<DisputeMessage>();
    public DbSet<DisputeFaultLink> DisputeFaultLinks => Set<DisputeFaultLink>();
    public DbSet<DisputeResolutionProposal> DisputeResolutionProposals => Set<DisputeResolutionProposal>();
    public DbSet<DisputeResolutionApproval> DisputeResolutionApprovals => Set<DisputeResolutionApproval>();
    public DbSet<AdminAccount> AdminAccounts => Set<AdminAccount>();

    public DisputeDbContext(DbContextOptions<DisputeDbContext> options) : base(options) { }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        builder.HasDefaultSchema("dispute");

        builder.Entity<Dispute>(entity =>
        {
            entity.ToTable("disputes");

            entity.HasKey(d => d.Id);
            entity.Property<uint>("xmin").IsRowVersion().HasColumnName("xmin");
            entity.Property(d => d.Reason).HasMaxLength(1000).IsRequired();
            entity.Property(d => d.Status).HasConversion<int>().IsRequired();
            entity.Property(d => d.Resolution).HasMaxLength(500);
            entity.Property(d => d.AdminNotes).HasMaxLength(2000);
            entity.Property(d => d.EvidenceMerkleRoot).HasMaxLength(64);
            entity.HasIndex(d => d.TransactionId);
            entity.HasIndex(d => d.OpenedBy);
            entity.HasIndex(d => d.Status);
            entity.HasIndex(d => d.AssignedAdminId);
            entity.HasIndex(d => d.SlaDeadline);

            entity.HasMany(d => d.Evidence)
                  .WithOne()
                  .HasForeignKey(e => e.DisputeId)
                  .OnDelete(DeleteBehavior.Cascade);

            entity.HasMany(d => d.Messages)
                  .WithOne()
                  .HasForeignKey(m => m.DisputeId)
                  .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<DisputeMessage>(entity =>
        {
            entity.ToTable("dispute_messages");

            entity.HasKey(m => m.Id);
            entity.Property(m => m.Message).HasMaxLength(5000).IsRequired();
            entity.Property(m => m.SenderRole).HasMaxLength(16).HasDefaultValue("USER");
            entity.Property(m => m.FlaggedReason).HasMaxLength(500);
            entity.HasIndex(m => m.DisputeId);
            entity.HasIndex(m => m.SenderId);
            entity.HasIndex(m => m.Flagged);
        });

        builder.Entity<DisputeEvidence>(entity =>
        {
            entity.ToTable("dispute_evidence");

            entity.HasKey(e => e.Id);
            entity.Property(e => e.FileUrl).HasMaxLength(2048).IsRequired();
            entity.Property(e => e.Description).HasMaxLength(500);
            entity.Property(e => e.FileHash).HasMaxLength(64);
            entity.HasIndex(e => e.DisputeId);
        });

        builder.Entity<DisputeFaultLink>(entity =>
        {
            entity.ToTable("dispute_fault_links");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.FaultParty).HasConversion<int>().IsRequired();
            entity.Property(e => e.Severity).HasConversion<int>().IsRequired();
            entity.HasOne(e => e.Dispute)
                .WithMany()
                .HasForeignKey(e => e.DisputeId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasIndex(e => e.DisputeId).IsUnique();
            entity.HasIndex(e => e.UserId);
            entity.HasIndex(e => e.AppliedToScore);
        });

        builder.Entity<DisputeResolutionProposal>(entity =>
        {
            entity.ToTable("dispute_resolution_proposals");
            entity.HasKey(p => p.Id);
            entity.Property(p => p.Notes).HasMaxLength(2000).IsRequired();
            entity.Property(p => p.EvidenceMerkleRootAtProposal).HasMaxLength(64);
            entity.HasIndex(p => p.DisputeId);
            entity.HasIndex(p => p.ProposedByAdminId);
            // Proposal -> approvals is append-only and non-deletable: a proposal keeps
            // its permanent approval record, and no cascade removes an approval.
            entity.HasMany(p => p.Approvals)
                  .WithOne(a => a.Proposal!)
                  .HasForeignKey(a => a.ProposalId)
                  .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<DisputeResolutionApproval>(entity =>
        {
            entity.ToTable("dispute_resolution_approvals");
            entity.HasKey(a => a.Id);
            // A given admin can approve a given proposal at most once (non-deletable quorum vote).
            entity.HasIndex(a => new { a.ProposalId, a.AdminId }).IsUnique();
            entity.HasIndex(a => a.AdminId);
            entity.HasOne(a => a.Proposal)
                  .WithMany(p => p.Approvals)
                  .HasForeignKey(a => a.ProposalId)
                  .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<AdminAccount>(entity =>
        {
            entity.ToTable("admin_accounts");
            entity.HasKey(a => a.Id);
            entity.HasIndex(a => a.UserId).IsUnique();
            entity.Property(a => a.Active).IsRequired();
            entity.Property(a => a.IsSenior).IsRequired();
        });
    }
}

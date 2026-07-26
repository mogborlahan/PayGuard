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

    public DisputeDbContext(DbContextOptions<DisputeDbContext> options) : base(options) { }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        builder.HasDefaultSchema("dispute");

        builder.Entity<Dispute>(entity =>
        {
            entity.ToTable("disputes");

            entity.HasKey(d => d.Id);
            entity.Property(d => d.Reason).HasMaxLength(1000).IsRequired();
            entity.Property(d => d.Status).HasConversion<int>().IsRequired();
            entity.Property(d => d.Resolution).HasMaxLength(200);
            entity.Property(d => d.AdminNotes).HasMaxLength(2000);
            entity.HasIndex(d => d.TransactionId);
            entity.HasIndex(d => d.OpenedBy);
            entity.HasIndex(d => d.Status);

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
            entity.HasIndex(m => m.DisputeId);
            entity.HasIndex(m => m.SenderId);
        });

        builder.Entity<DisputeEvidence>(entity =>
        {
            entity.ToTable("dispute_evidence");

            entity.HasKey(e => e.Id);
            entity.Property(e => e.FileUrl).HasMaxLength(2048).IsRequired();
            entity.Property(e => e.Description).HasMaxLength(500);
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
    }
}

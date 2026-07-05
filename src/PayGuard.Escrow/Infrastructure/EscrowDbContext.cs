using Microsoft.EntityFrameworkCore;
using PayGuard.Escrow.Domain;

namespace PayGuard.Escrow.Infrastructure;

public class EscrowDbContext : DbContext
{
    public DbSet<Transaction> Transactions => Set<Transaction>();
    public DbSet<TransactionEvent> TransactionEvents => Set<TransactionEvent>();

    public EscrowDbContext(DbContextOptions<EscrowDbContext> options) : base(options) { }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        builder.HasDefaultSchema("escrow");

        builder.Entity<Transaction>(entity =>
        {
            entity.ToTable("transactions");

            entity.HasKey(t => t.Id);
            entity.Property(t => t.Reference).HasMaxLength(20).IsRequired();
            entity.HasIndex(t => t.Reference).IsUnique();
            entity.Property(t => t.Amount).HasPrecision(18, 2).IsRequired();
            entity.Property(t => t.Currency).HasMaxLength(3).IsRequired();
            entity.Property(t => t.Description).HasMaxLength(500).IsRequired();
            entity.Property(t => t.Status).HasConversion<int>().IsRequired();
            entity.HasIndex(t => t.BuyerId);
            entity.HasIndex(t => t.SellerId);
            entity.HasIndex(t => t.Status);

            entity.HasMany(t => t.Events)
                  .WithOne()
                  .HasForeignKey(e => e.TransactionId)
                  .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<TransactionEvent>(entity =>
        {
            entity.ToTable("transaction_events");

            entity.HasKey(e => e.Id);
            entity.Property(e => e.FromStatus).HasConversion<int>().IsRequired();
            entity.Property(e => e.ToStatus).HasConversion<int>().IsRequired();
            entity.Property(e => e.Reason).HasMaxLength(500);
            entity.Property(e => e.FraudLevel).HasMaxLength(20);
            entity.Property(e => e.FraudAction).HasMaxLength(40);
            entity.HasIndex(e => e.TransactionId);
        });
    }
}

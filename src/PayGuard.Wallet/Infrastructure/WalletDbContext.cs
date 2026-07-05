using Microsoft.EntityFrameworkCore;
using PayGuard.Shared.Enums;
using PayGuard.Wallet.Domain;

namespace PayGuard.Wallet.Infrastructure;

public class WalletDbContext : DbContext
{
    public DbSet<Domain.Wallet> Wallets => Set<Domain.Wallet>();
    public DbSet<WalletTransaction> WalletTransactions => Set<WalletTransaction>();

    public WalletDbContext(DbContextOptions<WalletDbContext> options) : base(options) { }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        builder.HasDefaultSchema("wallet");

        builder.Entity<Domain.Wallet>(entity =>
        {
            entity.ToTable("wallets");

            entity.HasKey(w => w.Id);
            entity.Property(w => w.UserId).IsRequired();
            entity.HasIndex(w => w.UserId).IsUnique();
            entity.Property(w => w.Balance).HasPrecision(18, 2).IsRequired();
            entity.Property(w => w.Currency).HasMaxLength(3).IsRequired();
            entity.Property(w => w.Status).HasConversion<int>().IsRequired();

            entity.HasMany(w => w.Transactions)
                  .WithOne()
                  .HasForeignKey(t => t.WalletId)
                  .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<WalletTransaction>(entity =>
        {
            entity.ToTable("wallet_transactions");

            entity.HasKey(t => t.Id);
            entity.Property(t => t.Type).HasConversion<int>().IsRequired();
            entity.Property(t => t.Amount).HasPrecision(18, 2).IsRequired();
            entity.Property(t => t.BalanceBefore).HasPrecision(18, 2).IsRequired();
            entity.Property(t => t.BalanceAfter).HasPrecision(18, 2).IsRequired();
            entity.Property(t => t.Reference).HasMaxLength(50).IsRequired();
            entity.HasIndex(t => t.Reference).IsUnique();
            entity.Property(t => t.Description).HasMaxLength(500);
            entity.HasIndex(t => t.WalletId);
        });
    }
}

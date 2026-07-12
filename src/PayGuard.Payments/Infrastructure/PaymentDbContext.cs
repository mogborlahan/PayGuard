using Microsoft.EntityFrameworkCore;
using PayGuard.Payments.Domain;

namespace PayGuard.Payments.Infrastructure;

public class PaymentDbContext : DbContext
{
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<VirtualAccount> VirtualAccounts => Set<VirtualAccount>();
    public DbSet<PaymentLink> PaymentLinks => Set<PaymentLink>();

    public PaymentDbContext(DbContextOptions<PaymentDbContext> options) : base(options) { }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        builder.HasDefaultSchema("payments");

        builder.Entity<Payment>(entity =>
        {
            entity.ToTable("payments");

            entity.HasKey(p => p.Id);
            entity.Property(p => p.Amount).HasPrecision(18, 2).IsRequired();
            entity.Property(p => p.Currency).HasMaxLength(3).IsRequired();
            entity.Property(p => p.Status).HasConversion<int>().IsRequired();
            entity.Property(p => p.PaystackReference).HasMaxLength(100);
            entity.HasIndex(p => p.PaystackReference).IsUnique();
            entity.Property(p => p.PaystackAccessCode).HasMaxLength(100);
            entity.Property(p => p.PaystackAuthorizationUrl).HasMaxLength(500);
            entity.Property(p => p.FailureReason).HasMaxLength(500);
            entity.HasIndex(p => p.TransactionId);
        });

        builder.Entity<VirtualAccount>(entity =>
        {
            entity.ToTable("virtual_accounts");

            entity.HasKey(v => v.Id);
            entity.Property(v => v.CustomerCode).HasMaxLength(50).IsRequired();
            entity.HasIndex(v => v.CustomerCode).IsUnique();
            entity.Property(v => v.AccountNumber).HasMaxLength(20).IsRequired();
            entity.HasIndex(v => v.AccountNumber).IsUnique();
            entity.Property(v => v.AccountName).HasMaxLength(200).IsRequired();
            entity.Property(v => v.BankName).HasMaxLength(100).IsRequired();
            entity.Property(v => v.BankSlug).HasMaxLength(50).IsRequired();
            entity.HasIndex(v => v.UserId);
        });

        builder.Entity<PaymentLink>(entity =>
        {
            entity.ToTable("payment_links");

            entity.HasKey(p => p.Id);
            entity.Property(p => p.Description).HasMaxLength(500).IsRequired();
            entity.Property(p => p.DetailedDescription).HasMaxLength(2000).IsRequired();
            entity.Property(p => p.Category).HasMaxLength(50).IsRequired();
            entity.Property(p => p.InspectionWindowHours).IsRequired();
            entity.Property(p => p.Quantity).IsRequired();
            entity.Property(p => p.UnitPrice).HasPrecision(18, 2).IsRequired();
            entity.Property(p => p.TotalPrice).HasPrecision(18, 2).IsRequired();
            entity.Property(p => p.Currency).HasMaxLength(3).IsRequired();
            entity.Property(p => p.Status).HasConversion<int>().IsRequired();
            entity.Property(p => p.Token).HasMaxLength(64).IsRequired();
            entity.HasIndex(p => p.Token).IsUnique();
            entity.Property(p => p.ViewCount).IsRequired();
            entity.HasIndex(p => p.SellerUserId);
            entity.HasIndex(p => p.Status);
        });
    }
}

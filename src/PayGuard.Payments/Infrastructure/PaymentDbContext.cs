using Microsoft.EntityFrameworkCore;
using PayGuard.Payments.Domain;

namespace PayGuard.Payments.Infrastructure;

public class PaymentDbContext : DbContext
{
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<VirtualAccount> VirtualAccounts => Set<VirtualAccount>();
    public DbSet<PaymentLink> PaymentLinks => Set<PaymentLink>();
    public DbSet<PayoutAccount> PayoutAccounts => Set<PayoutAccount>();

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

        builder.Entity<PayoutAccount>(entity =>
        {
            entity.ToTable("payout_accounts");

            entity.HasKey(p => p.Id);
            entity.Property(p => p.BankName).HasMaxLength(100).IsRequired();
            entity.Property(p => p.BankCode).HasMaxLength(10).IsRequired();
            entity.Property(p => p.AccountNumber).HasMaxLength(20).IsRequired();
            entity.Property(p => p.AccountName).HasMaxLength(200).IsRequired();
            entity.Property(p => p.RecipientCode).HasMaxLength(50);
            entity.HasIndex(p => p.UserId);
            entity.HasIndex(p => p.RecipientCode).IsUnique().HasFilter("\"RecipientCode\" IS NOT NULL");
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

            // Hashed redemption credential — unique constant-time lookup key (spec §6.2)
            entity.Property(p => p.TokenHash).HasMaxLength(64).IsRequired();
            entity.HasIndex(p => p.TokenHash).IsUnique();

            // Explicit link classification (spec §5.3): 0 = Directed, 1 = Open
            entity.Property(p => p.LinkType).HasConversion<int>().IsRequired().HasDefaultValue(EscrowLinkType.Directed);
            entity.HasIndex(p => p.LinkType);

            // Creator's credentialVersion at creation (spec §7.2)
            entity.Property(p => p.AuthorizationVersion).IsRequired().HasDefaultValue(1);
            entity.HasIndex(p => p.AuthorizationVersion);

            entity.Property(p => p.ViewCount).IsRequired();
            entity.HasIndex(p => p.SellerUserId);
            entity.HasIndex(p => p.Status);

            // Delivery Fee (exempt from platform fee)
            entity.Property(p => p.DeliveryFee).HasPrecision(18, 2).HasDefaultValue(0);

            // Fee rates in basis points, snapshotted from the config registry at creation
            entity.Property(p => p.BuyerFeeBps).HasDefaultValue(100);
            entity.Property(p => p.SellerFeeBps).HasDefaultValue(100);

            // Intended buyer for DIRECTED links (spec §5.2 intendedBuyerId); null for OPEN
            entity.Property(p => p.LockedBuyerId);
            entity.HasIndex(p => p.LockedBuyerId);

            // Reputation sponsorship (spec §17–§19, roadmap D-3/D-4): the delegation
            // revocation cascade revokes un-redeemed sponsored links by DelegationId.
            entity.Property(p => p.SponsorUserId);
            entity.Property(p => p.DelegationId);
            entity.HasIndex(p => p.DelegationId);
        });
    }
}

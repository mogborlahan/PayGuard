using Microsoft.EntityFrameworkCore;
using PayGuard.KYC.Domain;
using PayGuard.Shared.Enums;

namespace PayGuard.KYC.Infrastructure;

public class KYCDbContext : DbContext
{
    public DbSet<KYCDocument> KYCDocuments => Set<KYCDocument>();

    public KYCDbContext(DbContextOptions<KYCDbContext> options) : base(options) { }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        builder.HasDefaultSchema("kyc");

        builder.Entity<KYCDocument>(entity =>
        {
            entity.ToTable("kyc_documents");

            entity.HasKey(d => d.Id);
            entity.Property(d => d.UserId).IsRequired();
            entity.Property(d => d.DocumentType).HasConversion<int>().IsRequired();
            entity.Property(d => d.FileUrl).HasMaxLength(2048).IsRequired();
            entity.Property(d => d.Status).HasConversion<int>().IsRequired();
            entity.Property(d => d.RejectionReason).HasMaxLength(500);
            entity.Property(d => d.Notes).HasMaxLength(1000);
            entity.Property(d => d.ExpiresAt);
            entity.Property(d => d.ExpiredAt);
            entity.Property(d => d.PreviousVersionId);
            entity.HasIndex(d => d.UserId);
            entity.HasIndex(d => d.Status);
            entity.HasIndex(d => d.ExpiresAt).HasFilter("\"ExpiresAt\" IS NOT NULL");
            entity.HasIndex(d => d.PreviousVersionId);
        });
    }
}

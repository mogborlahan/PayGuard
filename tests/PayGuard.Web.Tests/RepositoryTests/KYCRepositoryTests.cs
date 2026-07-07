using Microsoft.EntityFrameworkCore;
using PayGuard.KYC.Domain;
using PayGuard.KYC.Infrastructure;
using PayGuard.Shared.Enums;

namespace PayGuard.Web.Tests.RepositoryTests;

public class KYCRepositoryTests
{
    private static KYCDbContext CreateDbContext(string dbName)
    {
        var options = new DbContextOptionsBuilder<KYCDbContext>()
            .UseInMemoryDatabase(databaseName: dbName)
            .Options;
        return new KYCDbContext(options);
    }

    [Fact]
    public async Task AddAsync_PersistsKYCDocument()
    {
        using var ctx = CreateDbContext(nameof(AddAsync_PersistsKYCDocument));
        var repo = new KYCRepository(ctx);
        var doc = new KYCDocument(Guid.NewGuid(), DocumentType.NationalId, "https://files.url/nin.jpg");

        await repo.AddAsync(doc);
        await ctx.SaveChangesAsync();

        var saved = await ctx.KYCDocuments.FindAsync(doc.Id);
        Assert.NotNull(saved);
        Assert.Equal(DocumentType.NationalId, saved!.DocumentType);
        Assert.Equal(KYCStatus.Pending, saved.Status);
    }

    [Fact]
    public async Task GetByUserIdAsync_ReturnsUserDocuments()
    {
        using var ctx = CreateDbContext(nameof(GetByUserIdAsync_ReturnsUserDocuments));
        var repo = new KYCRepository(ctx);
        var userId = Guid.NewGuid();

        ctx.KYCDocuments.Add(new KYCDocument(userId, DocumentType.Passport, "https://files.url/passport.jpg"));
        ctx.KYCDocuments.Add(new KYCDocument(userId, DocumentType.UtilityBill, "https://files.url/bill.jpg"));
        ctx.KYCDocuments.Add(new KYCDocument(Guid.NewGuid(), DocumentType.NationalId, "https://files.url/other.jpg"));
        await ctx.SaveChangesAsync();

        var results = await repo.GetByUserIdAsync(userId);

        Assert.Equal(2, results.Count);
        Assert.All(results, d => Assert.Equal(userId, d.UserId));
    }

    [Fact]
    public async Task GetByStatusAsync_ReturnsPendingDocuments()
    {
        using var ctx = CreateDbContext(nameof(GetByStatusAsync_ReturnsPendingDocuments));
        var repo = new KYCRepository(ctx);
        var adminId = Guid.NewGuid();

        var pending = new KYCDocument(Guid.NewGuid(), DocumentType.NationalId, "https://files.url/nin.jpg");
        var verified = new KYCDocument(Guid.NewGuid(), DocumentType.Passport, "https://files.url/passport.jpg");
        verified.Approve(adminId);
        ctx.KYCDocuments.Add(pending);
        ctx.KYCDocuments.Add(verified);
        await ctx.SaveChangesAsync();

        var pendingResults = await repo.GetByStatusAsync(KYCStatus.Pending);
        Assert.Single(pendingResults);

        var verifiedResults = await repo.GetByStatusAsync(KYCStatus.Verified);
        Assert.Single(verifiedResults);
    }

    [Fact]
    public async Task GetByIdAsync_ReturnsDocument()
    {
        using var ctx = CreateDbContext(nameof(GetByIdAsync_ReturnsDocument));
        var repo = new KYCRepository(ctx);
        var doc = new KYCDocument(Guid.NewGuid(), DocumentType.BusinessRegistration, "https://files.url/biz.pdf");
        ctx.KYCDocuments.Add(doc);
        await ctx.SaveChangesAsync();

        var result = await repo.GetByIdAsync(doc.Id);

        Assert.NotNull(result);
        Assert.Equal(DocumentType.BusinessRegistration, result!.DocumentType);
    }

    [Fact]
    public async Task Update_SavesChanges()
    {
        using var ctx = CreateDbContext(nameof(Update_SavesChanges));
        var repo = new KYCRepository(ctx);
        var reviewerId = Guid.NewGuid();
        var doc = new KYCDocument(Guid.NewGuid(), DocumentType.NationalId, "https://files.url/nin.jpg");
        ctx.KYCDocuments.Add(doc);
        await ctx.SaveChangesAsync();

        doc.Approve(reviewerId, "Document is valid");
        await ctx.SaveChangesAsync();

        var updated = await repo.GetByIdAsync(doc.Id);
        Assert.NotNull(updated);
        Assert.Equal(KYCStatus.Verified, updated!.Status);
        Assert.Equal(reviewerId, updated.ReviewedBy);
        Assert.NotNull(updated.ReviewedAt);
    }
}

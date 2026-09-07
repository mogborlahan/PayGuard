using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace PayGuard.Dispute.Infrastructure;

/// <summary>
/// Design-time factory for EF Core migrations. Required because the Web/AdminApi
/// startup projects have scoped-service registration issues that prevent
/// the tool from resolving DisputeDbContext via the default DI container.
/// </summary>
public class DisputeDbContextFactory : IDesignTimeDbContextFactory<DisputeDbContext>
{
    public DisputeDbContext CreateDbContext(string[] args)
    {
        var optionsBuilder = new DbContextOptionsBuilder<DisputeDbContext>();

        // Read connection string from environment variable or use a default
        var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__Default")
            ?? "Host=localhost;Port=5432;Database=payguard;Username=payguard;Password=payguard";

        optionsBuilder.UseNpgsql(connectionString);

        return new DisputeDbContext(optionsBuilder.Options);
    }
}
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace PayGuard.Escrow.Infrastructure;

/// <summary>
/// Design-time factory for EF Core migrations. Required because the AdminApi
/// startup project has scoped-service registration issues that prevent
/// the tool from resolving EscrowDbContext via the default DI container.
/// </summary>
public class EscrowDbContextFactory : IDesignTimeDbContextFactory<EscrowDbContext>
{
    public EscrowDbContext CreateDbContext(string[] args)
    {
        var optionsBuilder = new DbContextOptionsBuilder<EscrowDbContext>();

        // Read connection string from environment variable or use a default
        var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__Default")
            ?? "Host=localhost;Port=5432;Database=payguard;Username=payguard;Password=payguard";

        optionsBuilder.UseNpgsql(connectionString,
            o => o.UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery));

        return new EscrowDbContext(optionsBuilder.Options);
    }
}

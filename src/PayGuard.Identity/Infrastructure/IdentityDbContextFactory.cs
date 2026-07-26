using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace PayGuard.Identity.Infrastructure;

/// <summary>
/// Design-time factory for EF Core migrations of the Identity DbContext.
/// Required because the PayGuard.Web startup project has complex DI registrations
/// that prevent the ef tool from resolving IdentityDbContext on its own.
/// </summary>
public class IdentityDbContextFactory : IDesignTimeDbContextFactory<IdentityDbContext>
{
    public IdentityDbContext CreateDbContext(string[] args)
    {
        var optionsBuilder = new DbContextOptionsBuilder<IdentityDbContext>();

        var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__Default")
            ?? "Host=localhost;Port=5432;Database=payguard;Username=payguard;Password=payguard";

        optionsBuilder.UseNpgsql(connectionString,
            o => o.UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery));

        return new IdentityDbContext(optionsBuilder.Options);
    }
}

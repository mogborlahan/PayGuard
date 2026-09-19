using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using PayGuard.Admin.Infrastructure;

namespace PayGuard.AdminApi.Infrastructure;

/// <summary>
/// Design-time factory for EF Core migrations of the Admin DbContext.
///
/// It lives in the API host (which already references
/// Microsoft.EntityFrameworkCore.Design) rather than in PayGuard.Admin, so generating
/// admin migrations does not add a package reference to a library that the
/// container images restore offline.
///
/// Usage: dotnet ef migrations add &lt;Name&gt; --project src/PayGuard.Admin --startup-project src/PayGuard.AdminApi
/// </summary>
public class AdminDbContextFactory : IDesignTimeDbContextFactory<AdminDbContext>
{
    public AdminDbContext CreateDbContext(string[] args)
    {
        var optionsBuilder = new DbContextOptionsBuilder<AdminDbContext>();

        var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__Default")
            ?? "Host=localhost;Port=5432;Database=payguard;Username=payguard;Password=payguard";

        optionsBuilder.UseNpgsql(connectionString,
            o => o.UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery));

        return new AdminDbContext(optionsBuilder.Options);
    }
}

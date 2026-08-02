using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace PayGuard.Payments.Infrastructure;

/// <summary>
/// Design-time factory for EF Core migrations. Required because the Payments
/// module is a library and the migration tool needs a resolvable DbContext.
/// Mirrors the EscrowDbContextFactory pattern used by PayGuard.Escrow.
/// </summary>
public class PaymentDbContextFactory : IDesignTimeDbContextFactory<PaymentDbContext>
{
    public PaymentDbContext CreateDbContext(string[] args)
    {
        var optionsBuilder = new DbContextOptionsBuilder<PaymentDbContext>();

        // Read connection string from environment variable or use a default
        var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__Default")
            ?? "Host=localhost;Port=5432;Database=payguard;Username=payguard;Password=payguard";

        optionsBuilder.UseNpgsql(connectionString,
            o => o.UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery));

        return new PaymentDbContext(optionsBuilder.Options);
    }
}

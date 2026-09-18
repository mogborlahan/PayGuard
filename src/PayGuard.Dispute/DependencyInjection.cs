using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PayGuard.Dispute.Application;
using PayGuard.Dispute.Domain;
using PayGuard.Dispute.Infrastructure;

namespace PayGuard.Dispute;

public static class DependencyInjection
{
    public static IServiceCollection AddDisputeModule(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        // Pooled: contexts are stateless (single options ctor) — see Identity DI note.
        services.AddDbContextPool<DisputeDbContext>(options =>
            options.UseNpgsql(configuration.GetConnectionString("Default"),
                    o => o.UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery))
                .AddInterceptors(new PayGuard.Shared.Infrastructure.NullByteSanitizingInterceptor())
                .ConfigureWarnings(w => w.Ignore(
                    Microsoft.EntityFrameworkCore.Diagnostics.RelationalEventId.PendingModelChangesWarning)));

        services.AddScoped<DisputeRepository>();
        services.AddScoped<DisputeService>();
        services.AddScoped<DisputeResolutionService>();
        services.AddSingleton<IModerationService, ModerationService>();

        services.AddHostedService<DisputeAutoEscalationService>();
        services.AddHostedService<AppealWindowExpiryService>();

        return services;
    }
}

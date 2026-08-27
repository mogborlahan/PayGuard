using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PayGuard.Admin.Application;
using PayGuard.Admin.Domain;
using PayGuard.Admin.Infrastructure;
using PayGuard.Shared.Abstractions;

namespace PayGuard.Admin;

public static class DependencyInjection
{
    public static IServiceCollection AddAdminModule(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        // Pooled: contexts are stateless (single options ctor) — see Identity DI note.
        services.AddDbContextPool<AdminDbContext>(options =>
            options.UseNpgsql(configuration.GetConnectionString("Default"),
                    o => o.UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery))
                .ConfigureWarnings(w => w.Ignore(
                    Microsoft.EntityFrameworkCore.Diagnostics.RelationalEventId.PendingModelChangesWarning)));

        services.AddScoped<AdminRepository>();
        services.AddScoped<AdminService>();
        services.AddScoped<ApprovalService>();
        services.AddScoped<ConfigValidationService>();
        services.AddScoped<ConfigurationService>();
        services.AddScoped<IKillSwitchCheck, KillSwitchCheck>();
        services.AddScoped<BreakGlassService>();
        services.AddScoped<ErrorEventsService>();
        // SINGLETON: the session token is cached per-instance, so scoped registration
        // would re-run session open + CREATE TABLE on every request.
        // ImmuDbAuditService is hosted by the dedicated PayGuard.AuditWorker process.
        // APIs only persist audit rows and enqueue immutable delivery work.
        services.AddScoped<AuditExportService>();

        // Register the AdapterConfigurationProvider as a singleton global service.
        // It reads adapter provider configs from the SystemConfiguration table via a delegate
        // that resolves ConfigurationService at runtime (scoped).
        services.AddSingleton<AdapterConfigurationProvider>(sp =>
        {
            var logger = sp.GetRequiredService<ILogger<AdapterConfigurationProvider>>();

            return new AdapterConfigurationProvider(async key =>
            {
                // Resolve ConfigurationService from the current scope
                var scope = sp.GetRequiredService<IServiceScopeFactory>();
                using var scopeInstance = scope.CreateScope();
                var configService = scopeInstance.ServiceProvider.GetRequiredService<ConfigurationService>();
                var result = await configService.GetConfigurationAsync(key);
                return result.IsSuccess ? result.Value?.Value : null;
            });
        });

        return services;
    }
}

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PayGuard.Notifications.Application;
using PayGuard.Notifications.Domain;
using PayGuard.Notifications.Infrastructure;

namespace PayGuard.Notifications;

public static class DependencyInjection
{
    public static IServiceCollection AddNotificationsModule(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        // Pooled: contexts are stateless (single options ctor) — see Identity DI note.
        services.AddDbContextPool<NotificationDbContext>(options =>
            options.UseNpgsql(configuration.GetConnectionString("Default"),
                    o => o.UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery))
                .AddInterceptors(new PayGuard.Shared.Infrastructure.NullByteSanitizingInterceptor())
                .ConfigureWarnings(w => w.Ignore(
                    Microsoft.EntityFrameworkCore.Diagnostics.RelationalEventId.PendingModelChangesWarning)));

        services.AddScoped<NotificationRepository>();
        services.AddScoped<NotificationPreferenceRepository>();
        services.AddScoped<DeviceTokenRepository>();
        services.AddScoped<NotificationService>();
        services.AddScoped<FirebasePushService>();
        services.AddScoped<NotificationDigestService>();
        services.AddHostedService<NotificationDigestBackgroundService>();

        // Firebase Cloud Messaging options
        var firebaseSection = configuration.GetSection("Firebase");
        services.Configure<FirebaseOptions>(options => firebaseSection.Bind(options));

        return services;
    }
}

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Minio;
using PayGuard.KYC.Application;
using PayGuard.KYC.Domain;
using PayGuard.KYC.Infrastructure;
using PayGuard.Shared.Abstractions;

namespace PayGuard.KYC;

public static class DependencyInjection
{
    public static IServiceCollection AddKYCModule(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddDbContext<KYCDbContext>(options =>
            options.UseNpgsql(configuration.GetConnectionString("Default")));

        services.AddScoped<KYCRepository>();
        services.AddScoped<KYCService>();

        // KYC document expiry options (configurable via appsettings)
        services.Configure<KycExpiryOptions>(options =>
        {
            var kycSection = configuration.GetSection("KYC");
            if (int.TryParse(kycSection["ExpiryCheckIntervalHours"], out var checkIntervalHours))
                options.CheckInterval = TimeSpan.FromHours(checkIntervalHours);

            if (int.TryParse(kycSection["DocumentExpiryDays"], out var expiryDays))
                options.DocumentExpiryPeriod = TimeSpan.FromDays(expiryDays);
        });

        // MinIO S3-compatible object storage (for KYC document uploads)
        services.AddSingleton<IMinioClient>(sp =>
        {
            var endpoint = configuration["MinIO:Endpoint"] ?? "localhost:9000";
            var accessKey = configuration["MinIO:AccessKey"] ?? "payguard";
            var secretKey = configuration["MinIO:SecretKey"] ?? "payguard_dev";
            var useSsl = bool.TryParse(configuration["MinIO:UseSSL"], out var ssl) && ssl;

            return new MinioClient()
                .WithEndpoint(endpoint)
                .WithCredentials(accessKey, secretKey)
                .WithSSL(useSsl)
                .Build();
        });
        services.AddScoped<MinioObjectStorageService>();

        return services;
    }
}

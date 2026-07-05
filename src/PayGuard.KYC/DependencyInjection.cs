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

        services.AddScoped<IKYCRepository, KYCRepository>();
        services.AddScoped<IKYCService, KYCService>();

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
        services.AddScoped<IObjectStorageService, MinioObjectStorageService>();

        return services;
    }
}

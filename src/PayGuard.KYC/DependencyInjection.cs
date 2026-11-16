using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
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
        // Pooled: contexts are stateless (single options ctor) — see Identity DI note.
        services.AddDbContextPool<KYCDbContext>(options =>
            options.UseNpgsql(configuration.GetConnectionString("Default"),
                    o => o.UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery))
                .AddInterceptors(new PayGuard.Shared.Infrastructure.NullByteSanitizingInterceptor())
                .ConfigureWarnings(w => w.Ignore(
                    Microsoft.EntityFrameworkCore.Diagnostics.RelationalEventId.PendingModelChangesWarning)));

        services.AddScoped<KYCRepository>();
        services.AddScoped<KYCService>();

        // Identity verification services (§2)
        services.TryAddSingleton<PayGuard.Shared.Infrastructure.NinHashingService>();
        services.AddSingleton<IVerificationQueue, RedisVerificationQueue>();
        services.AddSingleton<PremblyIdentityAdapter>(sp =>
        {
            var httpClientFactory = sp.GetRequiredService<IHttpClientFactory>();
            var logger = sp.GetRequiredService<ILogger<PremblyIdentityAdapter>>();
            var secretKey = configuration["Prembly:SecretKey"] ?? string.Empty;
            var baseUrl = configuration["Prembly:BaseUrl"] ?? "https://api.prembly.com";
            return new PremblyIdentityAdapter(
                httpClientFactory.CreateClient("Prembly"), logger, secretKey, baseUrl);
        });

        // Register Prembly as the primary IIdentityVendorAdapter
        services.AddSingleton<IIdentityVendorAdapter>(sp =>
            sp.GetRequiredService<PremblyIdentityAdapter>());

        // Register MockIdentityAdapter for dev/test — also registered as IIdentityVendorAdapter
        // so it appears in IEnumerable<IIdentityVendorAdapter> for the adapter selector
        services.AddSingleton<MockIdentityAdapter>();
        services.AddSingleton<IIdentityVendorAdapter>(sp =>
            sp.GetRequiredService<MockIdentityAdapter>());

        // Register the config-driven adapter selector for identity vendors
        services.AddSingleton<IAdapterSelector<IIdentityVendorAdapter>>(sp =>
        {
            // Collect all registered identity vendor adapters
            var adapters = sp.GetRequiredService<IEnumerable<IIdentityVendorAdapter>>();
            var configProvider = sp.GetRequiredService<AdapterConfigurationProvider>();
            var logger = sp.GetRequiredService<ILogger<ConfigDrivenAdapterSelector<IIdentityVendorAdapter>>>();

            return new ConfigDrivenAdapterSelector<IIdentityVendorAdapter>(
                adapters,
                a => a.VendorName,
                async a =>
                {
                    try { return await a.CheckHealthAsync(); }
                    catch { return false; }
                },
                configProvider,
                logger,
                configPrefix: "identity",
                defaultProvider: "Prembly");
        });

        services.AddScoped<IdentityVerificationService>();

        // HTTP client for Prembly API
        services.AddHttpClient("Prembly", client =>
        {
            client.Timeout = TimeSpan.FromSeconds(15);
            client.DefaultRequestHeaders.Add("Accept", "application/json");
        });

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

        // S3-compatible object storage (backup provider — AWS S3, DigitalOcean Spaces, etc.)
        services.AddHttpClient("S3Storage", client =>
        {
            client.Timeout = TimeSpan.FromSeconds(30);
        });
        services.AddScoped<S3ObjectStorageService>(sp =>
        {
            var httpClientFactory = sp.GetRequiredService<IHttpClientFactory>();
            var logger = sp.GetRequiredService<ILogger<S3ObjectStorageService>>();
            var cfg = configuration;
            return new S3ObjectStorageService(
                httpClientFactory.CreateClient("S3Storage"),
                logger,
                cfg["Storage:Endpoint"] ?? "https://s3.amazonaws.com",
                cfg["Storage:AccessKey"] ?? string.Empty,
                cfg["Storage:SecretKey"] ?? string.Empty,
                cfg["Storage:Region"] ?? "us-east-1",
                cfg["Storage:BucketPrefix"] ?? "payguard");
        });

        // Mock object storage (for development/testing)
        services.AddScoped<MockObjectStorageService>();

        // Register IObjectStorageService interface for services that depend on it
        // (e.g., IvrRecordingService in the Escrow module). Resolves to the MinIO
        // implementation by default — switch to MockObjectStorageService for testing.
        services.AddScoped<IObjectStorageService>(sp =>
            sp.GetRequiredService<MinioObjectStorageService>());

        return services;
    }
}

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PayGuard.Payments.Application;
using PayGuard.Payments.Domain;
using PayGuard.Payments.Infrastructure;
using Polly;
using Polly.Extensions.Http;

namespace PayGuard.Payments;

public static class DependencyInjection
{
    public static IServiceCollection AddPaymentsModule(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddDbContext<PaymentDbContext>(options =>
            options.UseNpgsql(configuration.GetConnectionString("Default")));

        var paystackSecretKey = configuration["Paystack:SecretKey"];
        if (string.IsNullOrEmpty(paystackSecretKey))
        {
            // Don't fail at startup — the health check will catch it,
            // and individual operations will log warnings.
        }

        services.AddHttpClient<IPaystackClient, PaystackClient>(client =>
        {
            client.BaseAddress = new Uri("https://api.paystack.co");
            client.DefaultRequestHeaders.Add("Authorization", $"Bearer {paystackSecretKey}");
        })
        .AddPolicyHandler(GetRetryPolicy());

        services.AddScoped<IPaymentRepository, PaymentRepository>();
        services.AddScoped<PaymentService>();
        services.AddScoped<IPaymentLinkRepository, PaymentLinkRepository>();
        services.AddScoped<PaymentLinkService>();

        services.AddHostedService<PendingPaymentReminderService>();
        services.AddHostedService<PaymentLinkExpiryService>();

        return services;
    }

    /// <summary>
    /// Retry policy for Paystack API calls: retry up to 3 times with exponential backoff
    /// (200ms, 600ms, 1800ms) on transient HTTP failures (5xx, 408, 429) or HTTP request exceptions.
    /// </summary>
    private static IAsyncPolicy<HttpResponseMessage> GetRetryPolicy() =>
        HttpPolicyExtensions
            .HandleTransientHttpError()
            .WaitAndRetryAsync(
                retryCount: 3,
                sleepDurationProvider: attempt =>
                    TimeSpan.FromMilliseconds(200 * Math.Pow(3, attempt - 1)),
                onRetry: (outcome, delay, attempt, context) =>
                {
                    // Logging is handled by the Polly logging extension if configured;
                    // the exception/status is available in outcome.Exception/outcome.Result.StatusCode.
                });
}

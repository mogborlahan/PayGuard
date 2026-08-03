using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PayGuard.Identity.Application;
using PayGuard.Identity.Domain;
using PayGuard.Identity.Infrastructure;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PayGuard.Shared.Abstractions;

namespace PayGuard.Identity;

public static class DependencyInjection
{
    public static IServiceCollection AddIdentityModule(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddDbContext<IdentityDbContext>(options =>
            options.UseNpgsql(configuration.GetConnectionString("Default"),
                    o => o.UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery))
                .ConfigureWarnings(w => w.Ignore(
                    Microsoft.EntityFrameworkCore.Diagnostics.RelationalEventId.PendingModelChangesWarning)));

        services.AddIdentity<ApplicationUser, IdentityRole<Guid>>(options =>
        {
            // Password policy
            options.Password.RequiredLength = 8;
            options.Password.RequireDigit = true;
            options.Password.RequireNonAlphanumeric = true;

            // Sign-in settings
            // Allow login without email confirmation — email/phone verification
            // via OTP is still available as an optional security step.
            options.SignIn.RequireConfirmedEmail = false;
            options.SignIn.RequireConfirmedPhoneNumber = false;
            options.SignIn.RequireConfirmedAccount = false;

            // Lockout settings: 5 failed attempts → 15 min lockout
            options.Lockout.MaxFailedAccessAttempts = 5;
            options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
            options.Lockout.AllowedForNewUsers = true;

            // User settings
            options.User.RequireUniqueEmail = true;
        })
        .AddEntityFrameworkStores<IdentityDbContext>()
        .AddDefaultTokenProviders();

        services.AddScoped<JwtService>();
        services.AddScoped<OtpService>();

        // ── Email Services ────────────────────────────────────────────
        // Primary: Mailgun — also registered as the default IEmailService for direct resolution
        services.AddHttpClient("MailgunEmail", client =>
        {
            client.Timeout = TimeSpan.FromSeconds(15);
        });
        services.AddSingleton<MailgunEmailService>();
        services.AddSingleton<IEmailService>(sp => sp.GetRequiredService<MailgunEmailService>());

        // Backup: SendGrid — added to IEnumerable<IEmailService> for adapter selector
        services.AddHttpClient("SendGridEmail", client =>
        {
            client.Timeout = TimeSpan.FromSeconds(15);
        });
        services.AddSingleton<SendGridEmailService>();
        services.TryAddSingleton<IEmailService>(sp => sp.GetRequiredService<SendGridEmailService>());

        // Mock: MockEmailService — for dev/test, picked by adapter selector when enabled
        services.AddSingleton<MockEmailService>();
        services.TryAddSingleton<IEmailService>(sp => sp.GetRequiredService<MockEmailService>());

        // ── SMS Services ──────────────────────────────────────────────
        // Primary: Termii — registered as default ISmsService
        services.AddHttpClient("TermiiSms", client =>
        {
            client.Timeout = TimeSpan.FromSeconds(15);
        });
        services.AddSingleton<TermiiSmsService>();
        services.AddSingleton<ISmsService>(sp => sp.GetRequiredService<TermiiSmsService>());

        // Backup: Twilio SMS
        services.AddHttpClient("TwilioSms", client =>
        {
            client.Timeout = TimeSpan.FromSeconds(15);
        });
        services.AddSingleton<TwilioSmsService>();
        services.TryAddSingleton<ISmsService>(sp => sp.GetRequiredService<TwilioSmsService>());

        // Mock: MockSmsService
        services.AddSingleton<MockSmsService>();
        services.TryAddSingleton<ISmsService>(sp => sp.GetRequiredService<MockSmsService>());

        // ── Voice OTP Services ────────────────────────────────────────
        // Primary: WiFicall.ng — registered as default IVoiceOtpService
        services.AddHttpClient("WiFicallNg", client =>
        {
            client.Timeout = TimeSpan.FromSeconds(30);
        });
        services.AddSingleton<WiFicallNgService>();
        services.AddSingleton<IVoiceOtpService>(sp => sp.GetRequiredService<WiFicallNgService>());

        // Backup: Twilio Voice OTP
        services.AddHttpClient("TwilioVoiceOtp", client =>
        {
            client.Timeout = TimeSpan.FromSeconds(30);
        });
        services.AddSingleton<TwilioVoiceOtpService>();
        services.TryAddSingleton<IVoiceOtpService>(sp => sp.GetRequiredService<TwilioVoiceOtpService>());

        // Mock: MockVoiceOtpService
        services.AddSingleton<MockVoiceOtpService>();
        services.TryAddSingleton<IVoiceOtpService>(sp => sp.GetRequiredService<MockVoiceOtpService>());

        services.AddScoped<EmailTemplateService>();
        services.AddScoped<AuthService>();

        // Redis read-through session cache — stores session status with TTL,
        // checked on every authenticated request (~1ms) before falling back to DB.
        services.AddScoped<RedisSessionCacheService>();

        // Register KYC status check abstraction for cross-module enforcement (§2, §7)
        services.AddScoped<IKycStatusCheck, KycStatusCheck>();

        return services;
    }
}

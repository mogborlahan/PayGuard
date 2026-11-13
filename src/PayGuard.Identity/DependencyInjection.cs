using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PayGuard.Identity.Application;
using PayGuard.Identity.Domain;
using PayGuard.Identity.Infrastructure;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PayGuard.Shared.Abstractions;
using PayGuard.Shared.Infrastructure;

namespace PayGuard.Identity;

public static class DependencyInjection
{
    public static IServiceCollection AddIdentityModule(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        // Pooled: contexts are stateless (single options ctor) — reusing instances
        // cuts allocation + connection churn under load (7 module contexts share one DB).
        services.AddDbContextPool<IdentityDbContext>(options =>
            options.UseNpgsql(configuration.GetConnectionString("Default"),
                    o => o.UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery))
                .AddInterceptors(new PayGuard.Shared.Infrastructure.NullByteSanitizingInterceptor())
                .ConfigureWarnings(w => w.Ignore(
                    Microsoft.EntityFrameworkCore.Diagnostics.RelationalEventId.PendingModelChangesWarning)));

        services.AddIdentity<ApplicationUser, IdentityRole<Guid>>(options =>
        {
            // Password policy — strengthened for financial platform
            options.Password.RequiredLength = 12;
            options.Password.RequireDigit = true;
            options.Password.RequireNonAlphanumeric = true;
            options.Password.RequireLowercase = true;
            options.Password.RequireUppercase = true;
            options.Password.RequiredUniqueChars = 4;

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
        // Every provider is registered individually AND surfaced as
        // IEnumerable<IEmailService> so the email adapter selector (registered at the
        // composition root with configPrefix "email") can switch between them at runtime
        // from the Admin → Adapters UI.
        services.AddHttpClient("MailgunEmail", client =>
        {
            client.Timeout = TimeSpan.FromSeconds(15);
        });
        services.AddSingleton<MailgunEmailService>();

        // Backup: SendGrid
        services.AddHttpClient("SendGridEmail", client =>
        {
            client.Timeout = TimeSpan.FromSeconds(15);
        });
        services.AddSingleton<SendGridEmailService>();

        // Mock: MockEmailService — logs instead of sending (dev/test)
        services.AddSingleton<MockEmailService>();

        // Mailpit: local SMTP capture (docker) for email testing — provider name "mailpit"
        services.AddSingleton<MailpitEmailService>();

        services.AddSingleton<IEnumerable<IEmailService>>(sp => new IEmailService[]
        {
            sp.GetRequiredService<MailgunEmailService>(),
            sp.GetRequiredService<SendGridEmailService>(),
            sp.GetRequiredService<MockEmailService>(),
            sp.GetRequiredService<MailpitEmailService>(),
        });

        // Default IEmailService routes through the adapter selector (active provider),
        // so switching to Mailpit for dev email testing takes effect immediately.
        services.AddSingleton<IEmailService>(sp => new SelectorRoutingEmailService(sp));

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

        // PII encryption service — encrypts BVN, bank account at rest
        services.AddSingleton<PiiEncryptionService>();

        // Deterministic HMAC-SHA256 NIN hashing (raw NIN is never persisted)
        services.TryAddSingleton<NinHashingService>();

        // Redis read-through session cache — stores session status with TTL,
        // checked on every authenticated request (~1ms) before falling back to DB.
        services.AddScoped<RedisSessionCacheService>();

        // Register KYC status check abstraction for cross-module enforcement (§2, §7)
        services.AddScoped<IKycStatusCheck, KycStatusCheck>();

        // Delegation persistence (EscrowID_Hardening §10/§31, roadmap D-0) —
        // validation chain (D-2), issuance (D-1), and cascade revocation (D-5) build on this.
        services.AddScoped<DelegationRepository>();

        // Delegation issuance (roadmap D-1, spec §11/§12/§16): authenticated delegator-only
        // creation with expiry ceiling, concurrent-active cap, and delegator notification.
        services.Configure<DelegationIssuanceOptions>(configuration.GetSection(DelegationIssuanceOptions.SectionName));
        services.AddScoped<DelegationService>();

        return services;
    }
}

using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PayGuard.Identity.Application;
using PayGuard.Identity.Domain;
using PayGuard.Identity.Infrastructure;
using PayGuard.Shared.Abstractions;

namespace PayGuard.Identity;

public static class DependencyInjection
{
    public static IServiceCollection AddIdentityModule(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddDbContext<IdentityDbContext>(options =>
            options.UseNpgsql(configuration.GetConnectionString("Default")));

        services.AddIdentity<ApplicationUser, IdentityRole<Guid>>(options =>
        {
            // Password policy
            options.Password.RequiredLength = 8;
            options.Password.RequireDigit = true;
            options.Password.RequireNonAlphanumeric = true;

            // Sign-in settings
            options.SignIn.RequireConfirmedEmail = true;

            // Lockout settings: 5 failed attempts → 15 min lockout
            options.Lockout.MaxFailedAccessAttempts = 5;
            options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
            options.Lockout.AllowedForNewUsers = true;

            // User settings
            options.User.RequireUniqueEmail = true;
        })
        .AddEntityFrameworkStores<IdentityDbContext>()
        .AddDefaultTokenProviders();

        services.AddScoped<IJwtService, JwtService>();
        services.AddScoped<IOtpService, OtpService>();

        // Email service: Mailgun when API key is configured, falls back to logging
        services.AddHttpClient<IEmailService, MailgunEmailService>(client =>
        {
            client.Timeout = TimeSpan.FromSeconds(15);
        });

        // SMS service: Termii when API key is configured, falls back to logging
        services.AddHttpClient<ISmsService, TermiiSmsService>(client =>
        {
            client.Timeout = TimeSpan.FromSeconds(15);
        });

        // Voice OTP service: WiFicall.ng when API key is configured, falls back to logging
        services.AddHttpClient<IVoiceOtpService, WiFicallNgService>(client =>
        {
            client.Timeout = TimeSpan.FromSeconds(30);
        });

        services.AddScoped<EmailTemplateService>();
        services.AddScoped<IAuthService, AuthService>();

        return services;
    }
}

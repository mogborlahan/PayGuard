using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PayGuard.Wallet.Application;
using PayGuard.Wallet.Domain;
using PayGuard.Wallet.Infrastructure;

namespace PayGuard.Wallet;

public static class DependencyInjection
{
    public static IServiceCollection AddWalletModule(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddDbContext<WalletDbContext>(options =>
            options.UseNpgsql(configuration.GetConnectionString("Default")));

        services.AddScoped<IWalletRepository, WalletRepository>();
        services.AddScoped<IWalletService, WalletService>();
        services.AddScoped<WalletService>(); // Concrete type for controllers

        return services;
    }
}

using Microsoft.Extensions.Logging;
using PayGuard.Maui.Services;

namespace PayGuard.Maui;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        builder
            .UseMauiApp<App>()
            .ConfigureFonts(fonts =>
            {
                fonts.AddFont("Ubuntu-Regular.ttf", "UbuntuRegular");
                fonts.AddFont("Ubuntu-Medium.ttf", "UbuntuMedium");
                fonts.AddFont("Ubuntu-Bold.ttf", "UbuntuBold");
            });

        builder.Services.AddMauiBlazorWebView();

        // Infrastructure
        builder.Services.AddSingleton<ISecureStorageService, SecureStorageService>();
        builder.Services.AddSingleton<IAuthService, AuthService>();

        // HttpClient — BaseUrl configurable via Preferences
        builder.Services.AddSingleton(sp =>
        {
            var baseUrl = Preferences.Get("api_base_url", "https://localhost:5001");
            return new HttpClient { BaseAddress = new Uri(baseUrl), Timeout = TimeSpan.FromSeconds(30) };
        });

        builder.Services.AddScoped<ApiClient>();

        // Domain services
        builder.Services.AddScoped<IEscrowService, EscrowService>();
        builder.Services.AddScoped<IWalletService, WalletService>();
        builder.Services.AddScoped<IKycService, KycService>();
        builder.Services.AddScoped<IDisputeService, DisputeService>();
        builder.Services.AddScoped<INotificationService, NotificationService>();
        builder.Services.AddScoped<IPaymentLinkService, PaymentLinkService>();

        // Admin + Real-time + UI services
        builder.Services.AddScoped<IAdminService, AdminService>();
        builder.Services.AddSingleton<IToastService, ToastService>();
        builder.Services.AddSingleton<ISignalRService>(sp =>
        {
            return new SignalRService(() => Preferences.Get("api_base_url", "https://localhost:5001"));
        });

#if DEBUG
        builder.Services.AddBlazorWebViewDeveloperTools();
        builder.Logging.AddDebug();
#endif

        return builder.Build();
    }
}

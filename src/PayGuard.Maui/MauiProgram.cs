using Microsoft.Extensions.Logging;
using PayGuard.Maui.Services;

namespace PayGuard.Maui;

public static class MauiProgram
{
    /// <summary>
    /// Returns the default API base URL, taking platform-specific differences
    /// into account (e.g. Android emulator needs 10.0.2.2 instead of localhost).
    /// </summary>
    internal static string GetDefaultApiBaseUrl()
    {
#if ANDROID
        // Android emulator maps 10.0.2.2 to the host machine's localhost
        return "http://10.0.2.2:5001";
#else
        return "http://localhost:5001";
#endif
    }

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

        // HttpClient — BaseUrl configurable via Preferences (or Settings page).
        // Falls back to a platform-appropriate URL (http://10.0.2.2:5001 on Android,
        // http://localhost:5001 on Windows/iOS/macOS) since the backend uses HTTP.
        builder.Services.AddSingleton(sp =>
        {
            var defaultUrl = GetDefaultApiBaseUrl();
            var baseUrl = Preferences.Get("api_base_url", defaultUrl);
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

        // Real-time + UI services
        builder.Services.AddSingleton<IToastService, ToastService>();
        builder.Services.AddSingleton<ISignalRService>(sp =>
        {
            var defaultUrl = GetDefaultApiBaseUrl();
            return new SignalRService(() => Preferences.Get("api_base_url", defaultUrl));
        });

#if DEBUG
        builder.Services.AddBlazorWebViewDeveloperTools();
        builder.Logging.AddDebug();
#endif

        return builder.Build();
    }
}

using FirebaseAdmin;
using FirebaseAdmin.Messaging;
using Google.Apis.Auth.OAuth2;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace PayGuard.Notifications.Infrastructure;

/// <summary>
/// Sends push notifications via Firebase Cloud Messaging (FCM) using the Firebase Admin SDK.
/// Configured via <see cref="FirebaseOptions"/>; falls back gracefully if no credentials are provided.
/// </summary>
public class FirebasePushService
{
    private readonly ILogger<FirebasePushService> _logger;
    private readonly DeviceTokenRepository _tokenRepository;
    private readonly FirebaseOptions _options;
    private readonly Lazy<Task> _initializeLazy;

    public FirebasePushService(
        IOptions<FirebaseOptions> options,
        DeviceTokenRepository tokenRepository,
        ILogger<FirebasePushService> logger)
    {
        _options = options.Value;
        _tokenRepository = tokenRepository;
        _logger = logger;
        _initializeLazy = new Lazy<Task>(InitializeAsync, LazyThreadSafetyMode.ExecutionAndPublication);
    }

    /// <summary>
    /// Ensures the Firebase Admin SDK is initialized exactly once (thread-safe via Lazy).
    /// </summary>
    private async Task EnsureInitializedAsync()
    {
        try
        {
            await _initializeLazy.Value;
        }
        catch
        {
            // Initialization failure is already logged by InitializeAsync
        }
    }

    private async Task InitializeAsync()
    {
        if (string.IsNullOrWhiteSpace(_options.CredentialFilePath) &&
            string.IsNullOrWhiteSpace(_options.CredentialJson))
        {
            _logger.LogWarning("Firebase not configured — no CredentialFilePath or CredentialJson provided. Push notifications will be logged only.");
            return;
        }

        try
        {
            // Firebase Admin SDK standard initialization pattern (see: https://firebase.google.com/docs/admin/setup)
#pragma warning disable CS0618 // GoogleCredential.FromJson/FromFile are the documented Firebase init methods; CredentialFactory alternatives require async init flows incompatible with FirebaseApp.Create
            GoogleCredential credential;
            if (!string.IsNullOrWhiteSpace(_options.CredentialJson))
            {
                credential = GoogleCredential.FromJson(_options.CredentialJson);
            }
            else
            {
                credential = GoogleCredential.FromFile(_options.CredentialFilePath!);
            }
#pragma warning restore CS0618

            FirebaseApp.Create(new AppOptions
            {
                Credential = credential,
            });

            _logger.LogInformation("Firebase Admin SDK initialized successfully");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to initialize Firebase Admin SDK. Push notifications will not be sent.");
            throw; // Let Lazy cache the failure rather than retrying
        }
    }

    /// <summary>
    /// Sends a push notification to all active devices for the given user.
    /// Returns the number of successfully sent notifications.
    /// </summary>
    public async Task<int> SendToUserAsync(Guid userId, string title, string body)
    {
        await EnsureInitializedAsync();

        var tokens = await _tokenRepository.GetActiveByUserAsync(userId);
        if (tokens.Count == 0)
        {
            _logger.LogDebug("No active device tokens for user {UserId}", userId);
            return 0;
        }

        int sent = 0;
        foreach (var deviceToken in tokens)
        {
            try
            {
#pragma warning disable CS0618 // Message.Token is the standard FCM targeting API; Fid requires Firebase Installation ID setup which is not configured
                var message = new Message
                {
                    Token = deviceToken.Token,
                    Notification = new FirebaseAdmin.Messaging.Notification
                    {
                        Title = title,
                        Body = body,
                    },
                };
#pragma warning restore CS0618

                var response = await FirebaseMessaging.DefaultInstance.SendAsync(message);
                deviceToken.MarkUsed();
                _logger.LogDebug("Push sent to device {Platform} for user {UserId}: {Response}",
                    deviceToken.Platform, userId, response);
                sent++;
            }
            catch (FirebaseMessagingException ex) when (ex.ErrorCode == ErrorCode.Unavailable)
            {
                _logger.LogWarning(ex, "FCM temporarily unavailable for token {Token}", MaskToken(deviceToken.Token));
            }
            catch (FirebaseMessagingException ex) when (ex.MessagingErrorCode == MessagingErrorCode.Unregistered)
            {
                _logger.LogInformation("Device token {Token} is no longer registered — deactivating", MaskToken(deviceToken.Token));
                deviceToken.Deactivate();
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to send push to token {Token}", MaskToken(deviceToken.Token));
            }
        }

        return sent;
    }

    /// <summary>Sends a data-only push to all active devices for the given user.</summary>
    public async Task<int> SendDataToUserAsync(Guid userId, IReadOnlyDictionary<string, string> data)
    {
        await EnsureInitializedAsync();

        var tokens = await _tokenRepository.GetActiveByUserAsync(userId);
        if (tokens.Count == 0) return 0;

        int sent = 0;
        foreach (var deviceToken in tokens)
        {
            try
            {
#pragma warning disable CS0618 // Message.Token is the standard FCM targeting API; Fid requires Firebase Installation ID setup which is not configured
                var message = new Message
                {
                    Token = deviceToken.Token,
                    Data = new Dictionary<string, string>(data),
                };
#pragma warning restore CS0618

                await FirebaseMessaging.DefaultInstance.SendAsync(message);
                deviceToken.MarkUsed();
                sent++;
            }
            catch (FirebaseMessagingException ex) when (ex.MessagingErrorCode == MessagingErrorCode.Unregistered)
            {
                deviceToken.Deactivate();
            }
            catch { /* skip individual token failures */ }
        }

        return sent;
    }

    private static string MaskToken(string token) =>
        token.Length > 10 ? token[..6] + "..." + token[^4..] : token;
}

/// <summary>Configuration options for Firebase Cloud Messaging.</summary>
public class FirebaseOptions
{
    /// <summary>
    /// Path to a Firebase service account JSON key file.
    /// Set via Firebase:CredentialFilePath configuration key.
    /// </summary>
    public string? CredentialFilePath { get; set; }

    /// <summary>
    /// The full Firebase service account JSON as a string.
    /// Set via Firebase:CredentialJson configuration key.
    /// Alternative to CredentialFilePath for env-var-based config.
    /// </summary>
    public string? CredentialJson { get; set; }
}

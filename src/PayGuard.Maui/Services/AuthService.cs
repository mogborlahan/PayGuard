using System.IdentityModel.Tokens.Jwt;
using System.Net.Http.Json;
using System.Text.Json;
using PayGuard.Shared.DTOs;

namespace PayGuard.Maui.Services;

public interface IAuthService
{
    bool IsLoggedIn { get; }
    AuthResponse? CurrentUser { get; }
    event Action? AuthStateChanged;
    Task<(AuthResponse? Response, string? Error)> LoginAsync(string email, string password);
    Task<(AuthResponse? Response, string? Error)> RegisterAsync(RegisterRequest request);
    Task<bool> RefreshTokenAsync();
    Task LogoutAsync();
    Task<string?> GetAccessTokenAsync();
    Task<bool> HasRefreshTokenAsync();
}

public class AuthService : IAuthService
{
    private readonly HttpClient _http;
    private readonly ISecureStorageService _secureStorage;
    private readonly JsonSerializerOptions _json = new() { PropertyNameCaseInsensitive = true };

    private AuthResponse? _currentUser;
    private string? _accessToken;

    public bool IsLoggedIn => _currentUser is not null;
    public AuthResponse? CurrentUser => _currentUser;
    public event Action? AuthStateChanged;

    public AuthService(HttpClient http, ISecureStorageService secureStorage)
    {
        _http = http;
        _secureStorage = secureStorage;
    }

    public async Task<(AuthResponse? Response, string? Error)> LoginAsync(string email, string password)
    {
        try
        {
            var response = await _http.PostAsJsonAsync("api/v1/auth/login",
                new LoginRequest(email, password), _json);

            if (!response.IsSuccessStatusCode)
            {
                var error = await ParseErrorAsync(response);
                return (null, error);
            }

            var auth = await response.Content.ReadFromJsonAsync<AuthResponse>(_json);
            if (auth is not null) await SetSessionAsync(auth);
            return (auth, null);
        }
        catch (HttpRequestException)
        {
            return (null, "Unable to connect to server. Please check your connection. Make sure the backend is running on http://localhost:5001.");
        }
        catch (TaskCanceledException)
        {
            return (null, "Connection timed out. Make sure the backend is running on http://localhost:5001.");
        }
        catch
        {
            return (null, "Unable to connect to server. Please check your connection.");
        }
    }

    public async Task<(AuthResponse? Response, string? Error)> RegisterAsync(RegisterRequest request)
    {
        try
        {
            var response = await _http.PostAsJsonAsync("api/v1/auth/register", request, _json);

            if (!response.IsSuccessStatusCode)
            {
                var error = await ParseErrorAsync(response);
                return (null, error);
            }

            var auth = await response.Content.ReadFromJsonAsync<AuthResponse>(_json);
            if (auth is not null) await SetSessionAsync(auth);
            return (auth, null);
        }
        catch (HttpRequestException)
        {
            return (null, "Unable to connect to server. Please check your connection. Make sure the backend is running on http://localhost:5001.");
        }
        catch (TaskCanceledException)
        {
            return (null, "Connection timed out. Make sure the backend is running on http://localhost:5001.");
        }
        catch
        {
            return (null, "Unable to connect to server. Please check your connection.");
        }
    }

    private static async Task<string?> ParseErrorAsync(HttpResponseMessage response)
    {
        try
        {
            var body = await response.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("message", out var msg))
                return msg.GetString();
            if (doc.RootElement.TryGetProperty("error", out var err))
                return err.GetString();
            if (doc.RootElement.TryGetProperty("title", out var title))
                return title.GetString();
        }
        catch { }
        return response.StatusCode switch
        {
            System.Net.HttpStatusCode.TooManyRequests => "Too many attempts. Please wait a moment and try again.",
            System.Net.HttpStatusCode.Unauthorized => "Invalid email or password.",
            _ => "Registration failed. Please check your details and try again."
        };
    }

    public async Task<bool> RefreshTokenAsync()
    {
        try
        {
            var refreshToken = await _secureStorage.GetAsync("refresh_token");
            if (string.IsNullOrEmpty(refreshToken)) return false;

            var response = await _http.PostAsJsonAsync("api/v1/auth/refresh",
                new RefreshTokenRequest(refreshToken), _json);

            if (!response.IsSuccessStatusCode) return false;

            var auth = await response.Content.ReadFromJsonAsync<AuthResponse>(_json);
            if (auth is not null)
            {
                await SetSessionAsync(auth);
                return true;
            }
            return false;
        }
        catch
        {
            return false;
        }
    }

    public async Task LogoutAsync()
    {
        try
        {
            if (_currentUser?.AccessToken is not null)
            {
                using var req = new HttpRequestMessage(HttpMethod.Post, "api/v1/auth/logout-all");
                req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", _currentUser.AccessToken);
                await _http.SendAsync(req);
            }
        }
        catch { /* best-effort logout */ }

        _currentUser = null;
        _accessToken = null;
        await _secureStorage.RemoveAsync("access_token");
        await _secureStorage.RemoveAsync("refresh_token");
        AuthStateChanged?.Invoke();
    }

    public Task<string?> GetAccessTokenAsync() => Task.FromResult(_accessToken);
    public Task<bool> HasRefreshTokenAsync() => Task.FromResult(!string.IsNullOrEmpty(_accessToken));

    public async Task RestoreSessionAsync()
    {
        var token = await _secureStorage.GetAsync("access_token");
        var refreshToken = await _secureStorage.GetAsync("refresh_token");

        if (string.IsNullOrEmpty(token) || string.IsNullOrEmpty(refreshToken))
            return;

        // Check if access token is still valid
        var handler = new JwtSecurityTokenHandler();
        if (handler.CanReadToken(token))
        {
            var jwt = handler.ReadJwtToken(token);
            if (jwt.ValidTo > DateTime.UtcNow)
            {
                _accessToken = token;
                var roles = jwt.Claims.Where(c => c.Type == "role").Select(c => c.Value).ToList();
                _currentUser = new AuthResponse(
                    token, refreshToken, jwt.ValidTo,
                    Guid.Parse(jwt.Claims.First(c => c.Type == "sub").Value),
                    jwt.Claims.FirstOrDefault(c => c.Type == "email")?.Value ?? "",
                    jwt.Claims.FirstOrDefault(c => c.Type == "name")?.Value?.Split(' ').FirstOrDefault() ?? "",
                    jwt.Claims.FirstOrDefault(c => c.Type == "name")?.Value?.Split(' ').Skip(1).FirstOrDefault() ?? "",
                    roles);
                AuthStateChanged?.Invoke();
                return;
            }
        }

        // Token expired — try refresh
        await RefreshTokenAsync();
    }

    private async Task SetSessionAsync(AuthResponse auth)
    {
        _currentUser = auth;
        _accessToken = auth.AccessToken;
        await _secureStorage.SetAsync("access_token", auth.AccessToken);
        await _secureStorage.SetAsync("refresh_token", auth.RefreshToken);
        AuthStateChanged?.Invoke();
    }
}

using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using PayGuard.Shared.DTOs;

namespace PayGuard.Maui.Services;

public class ApiClient
{
    private readonly HttpClient _http;
    private readonly IAuthService _authService;
    private readonly JsonSerializerOptions _json = new() { PropertyNameCaseInsensitive = true };

    private static readonly Dictionary<Type, string> _getEndpoints = new()
    {
        [typeof(AuthResponse)] = "api/v1/auth/profile",
    };

    public ApiClient(HttpClient http, IAuthService authService)
    {
        _http = http;
        _authService = authService;
    }

    public async Task<T?> GetAsync<T>(string endpoint)
    {
        var response = await SendWithAuthAsync(HttpMethod.Get, endpoint);
        return await HandleResponseAsync<T>(response);
    }

    public async Task<T?> PostAsync<T>(string endpoint, object? body = null)
    {
        var response = await SendWithAuthAsync(HttpMethod.Post, endpoint, body);
        return await HandleResponseAsync<T>(response);
    }

    public async Task<T?> UploadAsync<T>(string endpoint, MultipartFormDataContent content)
    {
        var token = await _authService.GetAccessTokenAsync();
        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
        if (!string.IsNullOrEmpty(token))
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        request.Content = content;

        var response = await _http.SendAsync(request);

        if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized && await _authService.HasRefreshTokenAsync())
        {
            var refreshed = await _authService.RefreshTokenAsync();
            if (refreshed)
            {
                token = await _authService.GetAccessTokenAsync();
                using var retry = new HttpRequestMessage(HttpMethod.Post, endpoint);
                if (!string.IsNullOrEmpty(token))
                    retry.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
                retry.Content = content;
                response = await _http.SendAsync(retry);
            }
            else await _authService.LogoutAsync();
        }

        return await HandleResponseAsync<T>(response);
    }

    public async Task<T?> PutAsync<T>(string endpoint, object? body = null)
    {
        var response = await SendWithAuthAsync(HttpMethod.Put, endpoint, body);
        return await HandleResponseAsync<T>(response);
    }

    public async Task<T?> DeleteAsync<T>(string endpoint)
    {
        var response = await SendWithAuthAsync(HttpMethod.Delete, endpoint);
        return await HandleResponseAsync<T>(response);
    }

    public async Task PostAsync(string endpoint, object? body = null)
    {
        var response = await SendWithAuthAsync(HttpMethod.Post, endpoint, body);
        response.EnsureSuccessStatusCode();
    }

    private async Task<HttpResponseMessage> SendWithAuthAsync(HttpMethod method, string endpoint, object? body = null)
    {
        // Attach JWT if available
        var token = await _authService.GetAccessTokenAsync();
        using var request = new HttpRequestMessage(method, endpoint);

        if (!string.IsNullOrEmpty(token))
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);

        if (body is not null)
            request.Content = JsonContent.Create(body, options: _json);

        var response = await _http.SendAsync(request);

        // If 401 and we have a refresh token, try refresh once
        if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized && await _authService.HasRefreshTokenAsync())
        {
            var refreshed = await _authService.RefreshTokenAsync();
            if (refreshed)
            {
                token = await _authService.GetAccessTokenAsync();
                using var retry = new HttpRequestMessage(method, endpoint);
                if (!string.IsNullOrEmpty(token))
                    retry.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
                if (body is not null)
                    retry.Content = JsonContent.Create(body, options: _json);
                response = await _http.SendAsync(retry);
            }
            else
            {
                await _authService.LogoutAsync();
            }
        }

        return response;
    }

    private async Task<T?> HandleResponseAsync<T>(HttpResponseMessage response)
    {
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<T>(_json);
    }
}

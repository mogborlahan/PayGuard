using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;

namespace PayGuard.AdminApi.Tests.IntegrationTests;

public abstract class IntegrationTestBase : IClassFixture<CustomWebApplicationFactory>, IDisposable
{
    protected readonly CustomWebApplicationFactory Factory;
    protected readonly HttpClient AdminClient;
    protected readonly HttpClient AnonymousClient;

    protected static readonly Guid AdminId = Guid.Parse("A1111111-1111-1111-1111-111111111111");
    protected static readonly Guid SuperAdminId = Guid.Parse("A2222222-2222-2222-2222-222222222222");

    protected static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    protected IntegrationTestBase(CustomWebApplicationFactory factory)
    {
        Factory = factory;
        AdminClient = CreateAuthenticatedClient(AdminId, "Admin");
        AnonymousClient = Factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });
    }

    protected HttpClient CreateAuthenticatedClient(Guid userId, string role)
    {
        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });

        var claims = new TestAuthClaims
        {
            UserId = userId,
            Role = role,
            Claims = []
        };

        var json = JsonSerializer.Serialize(claims, JsonOptions);
        var base64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(json));

        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue(TestAuthHandler.SchemeName, base64);

        return client;
    }

    protected static StringContent ToJson(object value) =>
        new(JsonSerializer.Serialize(value, JsonOptions), Encoding.UTF8, "application/json");

    protected static async Task<T?> ReadAsAsync<T>(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        return JsonSerializer.Deserialize<T>(body, JsonOptions);
    }

    protected static async Task<(T? Data, ErrorResponse? Error)> ReadResponse<T>(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        if (response.IsSuccessStatusCode && !string.IsNullOrEmpty(body))
            return (JsonSerializer.Deserialize<T>(body, JsonOptions), null);

        if (!string.IsNullOrEmpty(body))
        {
            try
            {
                var error = JsonSerializer.Deserialize<ErrorResponse>(body, JsonOptions);
                return (default, error);
            }
            catch { }
        }

        return (default, new ErrorResponse($"HTTP {response.StatusCode}", (int)response.StatusCode));
    }

    public virtual void Dispose()
    {
        AdminClient.Dispose();
        AnonymousClient.Dispose();
    }
}

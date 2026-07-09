namespace PayGuard.Web.Tests.IntegrationTests;

public class NotificationsControllerTests : IntegrationTestBase
{
    public NotificationsControllerTests(CustomWebApplicationFactory factory) : base(factory) { }

    [Fact]
    public async Task List_WithAuth_ReturnsOk()
    {
        var response = await BuyerClient.GetAsync("/api/v1/notifications");
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadAsStringAsync();
        Assert.NotNull(body);
    }

    [Fact]
    public async Task List_WithoutAuth_ReturnsUnauthorized()
    {
        var result = await AnonymousClient.GetAsync("/api/v1/notifications");
        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, result.StatusCode);
    }

    [Fact]
    public async Task GetUnreadCount_WithAuth_ReturnsOk()
    {
        var response = await BuyerClient.GetAsync("/api/v1/notifications/unread-count");
        response.EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task GetUnreadCount_WithoutAuth_ReturnsUnauthorized()
    {
        var result = await AnonymousClient.GetAsync("/api/v1/notifications/unread-count");
        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, result.StatusCode);
    }

    [Fact]
    public async Task GetPreferences_WithAuth_ReturnsOk()
    {
        var response = await BuyerClient.GetAsync("/api/v1/notifications/preferences");
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadAsStringAsync();
        Assert.NotNull(body);
        // Should return a JSON array
        Assert.StartsWith("[", body.Trim());
    }

    [Fact]
    public async Task SetPreference_WithValidData_ReturnsOk()
    {
        var request = new { eventType = "dispute.opened", channel = "in-app", isEnabled = false };
        var response = await BuyerClient.PutAsync("/api/v1/notifications/preferences", ToJson(request));
        response.EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task SetPreference_WithInvalidChannel_Returns400()
    {
        var request = new { eventType = "dispute.opened", channel = "invalid", isEnabled = false };
        var response = await BuyerClient.PutAsync("/api/v1/notifications/preferences", ToJson(request));
        await AssertBadRequest(response);
    }

    [Fact]
    public async Task GetDigest_WithAuth_ReturnsOk()
    {
        var response = await BuyerClient.GetAsync("/api/v1/notifications/digest");
        response.EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task MarkAsRead_NotFound_Returns404()
    {
        var response = await BuyerClient.PostAsync($"/api/v1/notifications/{Guid.NewGuid()}/read", null);
        await AssertNotFound(response);
    }

    [Fact]
    public async Task RegisterDevice_WithAuth_ReturnsOk()
    {
        var request = new { token = "test-fcm-token-123", platform = "web" };
        var response = await BuyerClient.PostAsync("/api/v1/notifications/devices", ToJson(request));
        response.EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task RegisterDevice_WithInvalidPlatform_Returns400()
    {
        var request = new { token = "test-token", platform = "unknown" };
        var response = await BuyerClient.PostAsync("/api/v1/notifications/devices", ToJson(request));
        await AssertBadRequest(response);
    }

    [Fact]
    public async Task UnregisterDevice_WithAuth_ReturnsOk()
    {
        var response = await BuyerClient.DeleteAsync("/api/v1/notifications/devices/test-token");
        response.EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task UnregisterAllDevices_WithAuth_ReturnsOk()
    {
        var response = await BuyerClient.DeleteAsync("/api/v1/notifications/devices");
        response.EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task MarkAsRead_WithoutAuth_ReturnsUnauthorized()
    {
        var response = await AnonymousClient.PostAsync($"/api/v1/notifications/{Guid.NewGuid()}/read", null);
        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task SetPreference_WithoutAuth_ReturnsUnauthorized()
    {
        var request = new { eventType = "test", channel = "email", isEnabled = true };
        var response = await AnonymousClient.PutAsync("/api/v1/notifications/preferences", ToJson(request));
        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task GetDigest_WithoutAuth_ReturnsUnauthorized()
    {
        var response = await AnonymousClient.GetAsync("/api/v1/notifications/digest");
        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task RegisterDevice_WithoutAuth_ReturnsUnauthorized()
    {
        var request = new { token = "test", platform = "web" };
        var response = await AnonymousClient.PostAsync("/api/v1/notifications/devices", ToJson(request));
        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, response.StatusCode);
    }
}

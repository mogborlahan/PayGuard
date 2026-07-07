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
}

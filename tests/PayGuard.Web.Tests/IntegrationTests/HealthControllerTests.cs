namespace PayGuard.Web.Tests.IntegrationTests;

public class HealthControllerTests : IntegrationTestBase
{
    public HealthControllerTests(CustomWebApplicationFactory factory) : base(factory) { }

    /// <summary>
    /// The /api/v1/health endpoint is served by the HealthController
    /// and returns a simple 200 OK without any dependency checks.
    /// </summary>
    [Fact]
    public async Task Health_ReturnsOk()
    {
        var response = await AnonymousClient.GetAsync("/api/health");
        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);

        var body = await response.Content.ReadAsStringAsync();
        Assert.NotNull(body);
        Assert.NotEmpty(body);
    }


}

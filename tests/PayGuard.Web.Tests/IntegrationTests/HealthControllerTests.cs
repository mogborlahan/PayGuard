namespace PayGuard.Web.Tests.IntegrationTests;

public class HealthControllerTests : IntegrationTestBase
{
    public HealthControllerTests(CustomWebApplicationFactory factory) : base(factory) { }

    /// <summary>
    /// The health ready endpoint (/api/health/ready) runs real health checks
    /// including PostgreSQL connectivity. Without a real database, it returns
    /// 503 (Service Unavailable). This test confirms the endpoint responds
    /// and the application doesn't crash.
    /// </summary>
    [Fact]
    public async Task HealthReady_Responds()
    {
        var response = await AnonymousClient.GetAsync("/api/health/ready");

        // The endpoint should respond with either:
        // - 200 (Healthy) — if all health checks pass
        // - 503 (Service Unavailable) — if PostgreSQL isn't running
        Assert.True(response.StatusCode == System.Net.HttpStatusCode.OK
                  || response.StatusCode == System.Net.HttpStatusCode.ServiceUnavailable);

        var body = await response.Content.ReadAsStringAsync();
        Assert.NotNull(body);
        Assert.NotEmpty(body);
    }
}

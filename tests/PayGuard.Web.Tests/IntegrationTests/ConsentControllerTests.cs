using System.Net;
using System.Text.Json;

namespace PayGuard.Web.Tests.IntegrationTests;

public class ConsentControllerTests : IntegrationTestBase
{
    public ConsentControllerTests(CustomWebApplicationFactory factory) : base(factory) { }

    [Fact]
    public async Task GetCurrent_IsPublicAndReturnsCurrentContract()
    {
        var response = await AnonymousClient.GetAsync("/api/v1/consent/current");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = json.RootElement;
        Assert.Equal("Acceptance and Usage Contract", root.GetProperty("title").GetString());
        Assert.Equal("v1.0", root.GetProperty("version").GetString());
        Assert.Equal(80, root.GetProperty("faceMatchMinimumPercent").GetInt32());
        Assert.True(root.GetProperty("sections").GetArrayLength() >= 7);
    }
}

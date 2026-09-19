namespace PayGuard.Web.Tests.IntegrationTests;

/// <summary>
/// Unknown /api/** paths must answer a JSON 404, never the SPA shell.
///
/// The shell is a 200 with an HTML body, so an API client cannot tell it apart from a real
/// answer: the mobile lockdown banner hit a server that predated the status endpoint, received
/// the fallback page, and reported "no lockdown active". Client-side routes must keep getting
/// the shell — this pins both halves.
/// </summary>
public class ApiNotFoundTests : IntegrationTestBase
{
    public ApiNotFoundTests(CustomWebApplicationFactory factory) : base(factory) { }

    [Theory]
    [InlineData("/api/v1/definitely-not-a-route")]
    [InlineData("/api/v1/system/lockdown/extra/segments")]
    [InlineData("/api/not-a-real-controller")]
    public async Task UnknownApiPath_ReturnsJson404(string path)
    {
        var response = await AnonymousClient.GetAsync(path);

        Assert.Equal(System.Net.HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);

        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("<html", body, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("API_ENDPOINT_NOT_FOUND", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UnknownClientRoute_StillServesTheSpaShell()
    {
        var response = await AnonymousClient.GetAsync("/dashboard/anything");

        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);

        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("<html", body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task LivenessProbe_StillAnswers()
    {
        var response = await AnonymousClient.GetAsync("/api/health");

        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
    }
}

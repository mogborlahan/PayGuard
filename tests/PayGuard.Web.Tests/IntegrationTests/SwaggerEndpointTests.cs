using System.Reflection;
using Microsoft.AspNetCore.Mvc;

namespace PayGuard.Web.Tests.IntegrationTests;

/// <summary>
/// Tests that verify the Swagger/OpenAPI endpoint is reachable and returns
/// valid schema metadata. Because the test environment is "Test" (not "Development"),
/// Swagger is disabled — but the swagger.json endpoint should return 404
/// instead of throwing an exception.
/// </summary>
public class SwaggerEndpointTests : IntegrationTestBase
{
    public SwaggerEndpointTests(CustomWebApplicationFactory factory) : base(factory) { }

    [Fact]
    public async Task SwaggerJson_Returns404_InTestEnvironment()
    {
        // Swagger is only enabled in Development mode.
        // In the Test environment, the middleware isn't configured,
        // so we expect a 404 from the ASP.NET Core pipeline.
        var response = await AnonymousClient.GetAsync("/swagger/v1/swagger.json");
        Assert.Equal(System.Net.HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task SwaggerUI_Returns404_InTestEnvironment()
    {
        var response = await AnonymousClient.GetAsync("/swagger");
        Assert.Equal(System.Net.HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public void AllControllerActions_HaveProducesResponseTypeAnnotations()
    {
        var controllers = typeof(Program).Assembly.GetTypes()
            .Where(t => t.IsSubclassOf(typeof(ControllerBase)) && !t.IsAbstract);

        var missing = new List<string>();

        foreach (var controller in controllers)
        {
            foreach (var method in controller.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            {
                // Only check methods that are actions (have HTTP method attributes)
                var hasHttpAttribute = method.GetCustomAttributes().Any(a =>
                    a is HttpGetAttribute or HttpPostAttribute or HttpPutAttribute or
                       HttpDeleteAttribute or HttpPatchAttribute);

                if (!hasHttpAttribute)
                    continue;

                var hasResponseType = method.GetCustomAttributes<ProducesResponseTypeAttribute>().Any();

                if (!hasResponseType)
                    missing.Add($"{controller.Name}.{method.Name}");
            }
        }

        Assert.Empty(missing);
    }

    [Fact]
    public async Task HealthEndpoint_IsReachable()
    {
        // The health check endpoint should work regardless of environment
        var response = await AnonymousClient.GetAsync("/api/health/ready");
        Assert.True(response.IsSuccessStatusCode
            || response.StatusCode == System.Net.HttpStatusCode.ServiceUnavailable);
    }
}

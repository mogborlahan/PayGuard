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
    public async Task SwaggerJson_Returns200_WhenEnabled()
    {
        // Swagger is always enabled in PayGuard.Web (no environment check).
        // Verify the swagger.json endpoint returns valid OpenAPI metadata.
        var response = await AnonymousClient.GetAsync("/swagger/v1/swagger.json");
        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("openapi", body);
        Assert.Contains("PayGuard API", body);
    }

    [Fact]
    public async Task SwaggerUI_Redirects_WhenEnabled()
    {
        // Swagger UI redirects /swagger to /swagger/index.html
        var response = await AnonymousClient.GetAsync("/swagger");
        Assert.True(response.StatusCode is System.Net.HttpStatusCode.OK
                    or System.Net.HttpStatusCode.Redirect
                    or System.Net.HttpStatusCode.MovedPermanently,
            $"Expected 200, 302, or 301, got {response.StatusCode}");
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

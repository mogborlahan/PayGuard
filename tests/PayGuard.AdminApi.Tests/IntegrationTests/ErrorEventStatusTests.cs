using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using PayGuard.Admin.Application;
using PayGuard.Admin.Domain;
using PayGuard.Admin.Infrastructure;

namespace PayGuard.AdminApi.Tests.IntegrationTests;

/// <summary>
/// Tests for the error-event status endpoint (POST /api/v1/admin/error-events/{id}/status),
/// which appends a status change (Open → Fixed) to an error event. "Fixed" may only be
/// recorded when an admin confirms the fix; the confirming admin is captured server-side.
/// </summary>
public class ErrorEventStatusTests : IntegrationTestBase
{
    public ErrorEventStatusTests(CustomWebApplicationFactory factory) : base(factory) { }

    /// <summary>The status endpoint requires SystemConfigEdit — granted to SuperAdmin only.</summary>
    private HttpClient SuperAdminClient => CreateAuthenticatedClient(SuperAdminId, "SuperAdmin");

    private async Task<ErrorEvent> SeedErrorEventAsync(string message = "Mobile payment failure")
    {
        var scope = Factory.Services.CreateScope();
        try
        {
            var db = scope.ServiceProvider.GetRequiredService<AdminDbContext>();
            var evt = new ErrorEvent(
                ErrorSource.Mobile,
                ErrorCategory.Payment,
                ErrorSeverity.Error,
                message,
                correlationId: "corr-" + Guid.NewGuid().ToString("N")[..8]);
            db.ErrorEvents.Add(evt);
            await db.SaveChangesAsync();
            return evt;
        }
        finally
        {
            scope.Dispose();
        }
    }

    [Fact]
    public async Task SetErrorEventStatus_Fixed_ReturnsStatusFixedAndResolved()
    {
        var evt = await SeedErrorEventAsync();

        var response = await SuperAdminClient.PostAsync(
            $"/api/v1/admin/error-events/{evt.Id}/status",
            ToJson(new { status = "Fixed", note = "Confirmed fixed in release v1.2.3" }));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await ReadAsAsync<ErrorEventResult>(response);
        Assert.NotNull(result);
        Assert.Equal("Fixed", result!.Status);
        Assert.True(result.IsResolved);
        Assert.Equal(evt.Id, result.Id);
    }

    [Fact]
    public async Task SetErrorEventStatus_Fixed_ThenListShowsFixed()
    {
        var evt = await SeedErrorEventAsync();

        await SuperAdminClient.PostAsync(
            $"/api/v1/admin/error-events/{evt.Id}/status",
            ToJson(new { status = "Fixed" }));

        var listResponse = await SuperAdminClient.GetAsync("/api/v1/admin/error-events?page=1&pageSize=50");
        Assert.Equal(HttpStatusCode.OK, listResponse.StatusCode);
        var json = await listResponse.Content.ReadAsStringAsync();
        Assert.Contains("Fixed", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SetErrorEventStatus_InvalidStatus_ReturnsBadRequest()
    {
        var evt = await SeedErrorEventAsync();

        var response = await SuperAdminClient.PostAsync(
            $"/api/v1/admin/error-events/{evt.Id}/status",
            ToJson(new { status = "WontFix" }));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task SetErrorEventStatus_MissingEvent_ReturnsNotFound()
    {
        var response = await SuperAdminClient.PostAsync(
            $"/api/v1/admin/error-events/{Guid.NewGuid()}/status",
            ToJson(new { status = "Fixed" }));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task SetErrorEventStatus_WithoutAuth_ReturnsUnauthorized()
    {
        var evt = await SeedErrorEventAsync();

        var response = await AnonymousClient.PostAsync(
            $"/api/v1/admin/error-events/{evt.Id}/status",
            ToJson(new { status = "Fixed" }));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task SetErrorEventStatus_AdminRole_IsForbidden()
    {
        var evt = await SeedErrorEventAsync();

        // "Admin" is a legacy role WITHOUT SystemConfigEdit — confirming a fix is
        // SuperAdmin-only, matching the previous resolve endpoint's authorization.
        var response = await AdminClient.PostAsync(
            $"/api/v1/admin/error-events/{evt.Id}/status",
            ToJson(new { status = "Fixed" }));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }
}
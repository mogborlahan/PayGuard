using System.Net;
using System.Text.Json;
using PayGuard.Admin.Domain;
using PayGuard.Admin.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace PayGuard.AdminApi.Tests.IntegrationTests;

/// <summary>
/// Tests for the error-events list endpoint's pagination metadata and source filter:
/// totalCount must reflect ALL events matching the filters (across pages), not the
/// page size, so the admin UI can page through every event — including Fixed and
/// older events that would otherwise be unreachable.
/// </summary>
public class ErrorEventListTests : IntegrationTestBase
{
    public ErrorEventListTests(CustomWebApplicationFactory factory) : base(factory) { }

    private HttpClient SuperAdminClient => CreateAuthenticatedClient(SuperAdminId, "SuperAdmin");

    private async Task SeedEventsAsync()
    {
        var scope = Factory.Services.CreateScope();
        try
        {
            var db = scope.ServiceProvider.GetRequiredService<AdminDbContext>();
            db.ErrorEvents.RemoveRange(db.ErrorEvents);
            await db.SaveChangesAsync();

            for (var i = 0; i < 5; i++)
            {
                db.ErrorEvents.Add(new ErrorEvent(
                    ErrorSource.WebApi, ErrorCategory.Escrow, ErrorSeverity.Error,
                    $"web event {i}", httpStatusCode: 500));
            }
            db.ErrorEvents.Add(new ErrorEvent(
                ErrorSource.Mobile, ErrorCategory.Payment, ErrorSeverity.Error,
                "mobile event", httpStatusCode: 500));
            db.ErrorEvents.Add(new ErrorEvent(
                ErrorSource.AdminApi, ErrorCategory.Configuration, ErrorSeverity.Critical,
                "admin event", httpStatusCode: 500));
            await db.SaveChangesAsync();
        }
        finally
        {
            scope.Dispose();
        }
    }

    [Fact]
    public async Task GetErrorEventList_TotalCount_ReflectsAllPages_NotPageSize()
    {
        await SeedEventsAsync();

        // 7 seeded events, page size 3 → page 1 has 3 rows but totalCount must be 7.
        var response = await SuperAdminClient.GetAsync("/api/v1/admin/error-events?page=1&pageSize=3");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var items = doc.RootElement.GetProperty("items").EnumerateArray().ToList();
        Assert.Equal(3, items.Count);
        Assert.Equal(7, doc.RootElement.GetProperty("totalCount").GetInt32());
    }

    [Fact]
    public async Task GetErrorEventList_LastPage_TotalCountStillAccurate()
    {
        await SeedEventsAsync();

        var response = await SuperAdminClient.GetAsync("/api/v1/admin/error-events?page=3&pageSize=3");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var items = doc.RootElement.GetProperty("items").EnumerateArray().ToList();
        Assert.Single(items); // 7 events → page 3 of size 3 holds 1
        Assert.Equal(7, doc.RootElement.GetProperty("totalCount").GetInt32());
    }

    [Fact]
    public async Task GetErrorEventList_SourceFilter_ReturnsOnlyThatSource_WithAccurateTotal()
    {
        await SeedEventsAsync();

        var response = await SuperAdminClient.GetAsync("/api/v1/admin/error-events?page=1&pageSize=50&source=Mobile");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var items = doc.RootElement.GetProperty("items").EnumerateArray().ToList();
        Assert.Single(items);
        Assert.Equal(1, doc.RootElement.GetProperty("totalCount").GetInt32());
        Assert.Equal("Mobile", items[0].GetProperty("source").GetString());
    }

    [Fact]
    public async Task GetErrorEventList_SourceFilterWebApi_ReturnsAllWebEvents()
    {
        await SeedEventsAsync();

        var response = await SuperAdminClient.GetAsync("/api/v1/admin/error-events?page=1&pageSize=50&source=WebApi");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var items = doc.RootElement.GetProperty("items").EnumerateArray().ToList();
        Assert.Equal(5, items.Count);
        Assert.Equal(5, doc.RootElement.GetProperty("totalCount").GetInt32());
    }
}

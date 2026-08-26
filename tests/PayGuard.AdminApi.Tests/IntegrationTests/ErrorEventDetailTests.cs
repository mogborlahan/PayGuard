using System.Net;
using System.Text.Json;
using PayGuard.Admin.Application;
using PayGuard.Admin.Domain;
using PayGuard.Admin.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace PayGuard.AdminApi.Tests.IntegrationTests;

/// <summary>
/// Tests for the error-event detail endpoint (GET /api/v1/admin/error-events/{id}),
/// which returns the full record including the stack trace (the list view omits it).
/// Also guards that the new {id:guid} route does NOT shadow the literal /trends route.
/// </summary>
public class ErrorEventDetailTests : IntegrationTestBase
{
    public ErrorEventDetailTests(CustomWebApplicationFactory factory) : base(factory) { }

    private async Task<ErrorEvent> SeedErrorEventAsync(string message = "Test escrow failure",
        string? stackTrace = "at PayGuard.Escrow.Services.EscrowService.Release() in EscrowService.cs:line 42")
    {
        var scope = Factory.Services.CreateScope();
        try
        {
            var db = scope.ServiceProvider.GetRequiredService<AdminDbContext>();
            var evt = new ErrorEvent(
                ErrorSource.BackgroundService,
                ErrorCategory.Escrow,
                ErrorSeverity.Error,
                message,
                exceptionType: "InvalidOperationException",
                stackTrace: stackTrace,
                correlationId: "corr-" + Guid.NewGuid().ToString("N")[..8],
                httpStatusCode: 500);
            db.ErrorEvents.Add(evt);
            await db.SaveChangesAsync();
            return evt;
        }
        finally
        {
            scope.Dispose();
        }
    }

    private async Task<ErrorEventDetailResult?> ReadDetailAsync(HttpResponseMessage response)
    {
        var json = await response.Content.ReadAsStringAsync();
        return JsonSerializer.Deserialize<ErrorEventDetailResult>(json, JsonOptions);
    }

    // ── Detail endpoint ──────────────────────────────────────────────

    [Fact]
    public async Task GetErrorEventDetail_WithAuth_ReturnsStackTrace()
    {
        var evt = await SeedErrorEventAsync(stackTrace: "at PayGuard.Escrow.Services.DeliveryService.Submit() in DeliveryService.cs:line 88");

        var response = await AdminClient.GetAsync($"/api/v1/admin/error-events/{evt.Id}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var detail = await ReadDetailAsync(response);
        Assert.NotNull(detail);
        Assert.Equal(evt.Id, detail!.Id);
        Assert.Equal("Error", detail.Severity);
        Assert.Equal("Escrow", detail.Category);
        Assert.Equal("InvalidOperationException", detail.ExceptionType);
        Assert.Equal("at PayGuard.Escrow.Services.DeliveryService.Submit() in DeliveryService.cs:line 88", detail.StackTrace);
        Assert.Equal(500, detail.HttpStatusCode);
        Assert.False(detail.IsResolved);
    }

    [Fact]
    public async Task GetErrorEventDetail_MissingId_ReturnsNotFound()
    {
        var missing = Guid.NewGuid();
        var response = await AdminClient.GetAsync($"/api/v1/admin/error-events/{missing}");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task GetErrorEventDetail_WithoutAuth_ReturnsUnauthorized()
    {
        var response = await AnonymousClient.GetAsync($"/api/v1/admin/error-events/{Guid.NewGuid()}");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // ── Route shadowing guard: {id:guid} must not capture /trends ──

    [Fact]
    public async Task GetErrorTrends_StillRoutesToTrends_NotShadowedByDetail()
    {
        var response = await AdminClient.GetAsync("/api/v1/admin/error-events/trends?days=7");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var json = await response.Content.ReadAsStringAsync();
        Assert.Contains("dailyTrends", json, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("totalErrors", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task GetErrorEventList_DoesNotExposeStackTrace()
    {
        await SeedErrorEventAsync(stackTrace: "sensitive internal frames must not leak into list payloads");

        var response = await AdminClient.GetAsync("/api/v1/admin/error-events?page=1&pageSize=50");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var json = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("stackTrace", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("sensitive internal frames", json, StringComparison.OrdinalIgnoreCase);
    }
}

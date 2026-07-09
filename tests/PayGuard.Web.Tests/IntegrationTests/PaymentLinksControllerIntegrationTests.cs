using System.Net;
using PayGuard.Payments.Application;

namespace PayGuard.Web.Tests.IntegrationTests;

public class PaymentLinksControllerIntegrationTests : IntegrationTestBase
{
    public PaymentLinksControllerIntegrationTests(CustomWebApplicationFactory factory) : base(factory) { }

    // ── Landing Page (public, no auth required) ─────────────────────────

    [Fact]
    public async Task LandingPage_WithUnknownToken_ReturnsErrorView()
    {
        // Act
        var response = await AnonymousClient.GetAsync("/pay/unknown-token-123");

        // Assert — returns 200 (it's a view, not an API endpoint)
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("Link Unavailable", body);
        Assert.Contains("Payment link not found", body);
    }

    [Fact]
    public async Task LandingPage_ReturnsHtmlContent()
    {
        // Act
        var response = await AnonymousClient.GetAsync("/pay/invalid-token");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
    }

    // ── Create Payment Link (seller only) ───────────────────────────────

    [Fact]
    public async Task CreateLink_WithoutAuth_ReturnsUnauthorized()
    {
        // Arrange
        var request = new { description = "Test Item", quantity = 1, unitPrice = 5000m, currency = "NGN" };

        // Act
        var response = await AnonymousClient.PostAsync("/api/v1/payment-links", ToJson(request));

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task CreateLink_AsBuyer_ReturnsForbidden()
    {
        // Arrange
        var request = new { description = "Test Item", quantity = 1, unitPrice = 5000m, currency = "NGN" };

        // Act
        var response = await BuyerClient.PostAsync("/api/v1/payment-links", ToJson(request));

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task CreateLink_AsSeller_CreatesLink()
    {
        // Arrange
        var request = new { description = "Premium Widget", quantity = 2, unitPrice = 5000m, currency = "NGN" };

        // Act
        var response = await SellerClient.PostAsync("/api/v1/payment-links", ToJson(request));

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var link = await ReadAsAsync<PaymentLinkResult>(response);
        Assert.NotNull(link);
        Assert.Equal("Premium Widget", link!.Description);
        Assert.Equal(2, link.Quantity);
        Assert.Equal(5000m, link.UnitPrice);
        Assert.Equal(10000m, link.EscrowAmount);
        Assert.Equal(100m, link.BuyerFee);
        Assert.Equal(10100m, link.TotalPrice);
        Assert.Equal("Active", link.Status);
        Assert.NotNull(link.ShareUrl);
        Assert.StartsWith("/pay/", link.ShareUrl);
    }

    // ── Get Payment Link (public) ──────────────────────────────────────

    [Fact]
    public async Task GetLink_WithUnknownToken_Returns404()
    {
        // Act
        var response = await AnonymousClient.GetAsync("/api/v1/payment-links/unknown-token");

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    // ── Get Seller Links (seller only) ─────────────────────────────────

    [Fact]
    public async Task GetSellerLinks_WithoutAuth_ReturnsUnauthorized()
    {
        // Act
        var response = await AnonymousClient.GetAsync("/api/v1/payment-links");

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task GetSellerLinks_AsSeller_ReturnsList()
    {
        // Act
        var response = await SellerClient.GetAsync("/api/v1/payment-links");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var links = await ReadAsAsync<List<PaymentLinkListItemResult>>(response);
        Assert.NotNull(links);
    }

    // ── Analytics (seller only) ────────────────────────────────────────

    [Fact]
    public async Task GetAnalytics_WithoutAuth_ReturnsUnauthorized()
    {
        // Act
        var response = await AnonymousClient.GetAsync("/api/v1/payment-links/analytics");

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task GetAnalytics_AsSeller_ReturnsAnalytics()
    {
        // Act
        var response = await SellerClient.GetAsync("/api/v1/payment-links/analytics");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var analytics = await ReadAsAsync<PaymentLinkAnalyticsResult>(response);
        Assert.NotNull(analytics);
    }

    // ── Redeem Link (authenticated, buyer) ─────────────────────────────

    [Fact]
    public async Task RedeemLink_WithoutAuth_ReturnsUnauthorized()
    {
        // Act
        var response = await AnonymousClient.PostAsync("/api/v1/payment-links/some-token/redeem", null);

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // ── Cancel Link (seller only) ──────────────────────────────────────

    [Fact]
    public async Task CancelLink_WithoutAuth_ReturnsUnauthorized()
    {
        // Act
        var response = await AnonymousClient.DeleteAsync($"/api/v1/payment-links/{Guid.NewGuid()}");

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // ── Dashboard (seller only) ────────────────────────────────────────

    [Fact]
    public async Task Dashboard_WithoutAuth_RedirectsOrUnauthorized()
    {
        // Act
        var response = await AnonymousClient.GetAsync("/seller/payment-links");

        // Assert
        Assert.True(response.StatusCode == HttpStatusCode.Unauthorized ||
                    response.StatusCode == HttpStatusCode.Redirect);
    }

    [Fact]
    public async Task Dashboard_AsBuyer_ReturnsForbidden()
    {
        // Act
        var response = await BuyerClient.GetAsync("/seller/payment-links");

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Dashboard_AsSeller_ReturnsHtmlPage()
    {
        // Act
        var response = await SellerClient.GetAsync("/seller/payment-links");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("Payment Link Dashboard", body);
        Assert.Contains("PayGuard", body);
        Assert.Contains("Seller Dashboard", body);
    }

    // ── Extend Link Expiry (seller only) ───────────────────────────────

    [Fact]
    public async Task ExtendLink_WithoutAuth_ReturnsUnauthorized()
    {
        // Act
        var response = await AnonymousClient.PatchAsync($"/api/v1/payment-links/{Guid.NewGuid()}/extend",
            ToJson(new { extensionDays = 7 }));

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}

using System.Net;
using PayGuard.Payments.Application;
using PayGuard.Shared.Extensions;
using PayGuard.Shared.Infrastructure;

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
    public async Task CreateLink_AsBuyerView_ReturnsForbidden()
    {
        // Arrange — payment links are the seller's escrow-creation path. A buyer
        // (role=Buyer) must be rejected with 403 before any KYC/link work runs.
        var request = new
        {
            description = "Premium Widget",
            detailedDescription = "Brand new premium widget with 1-year warranty and all accessories",
            category = "Electronics",
            quantity = 1,
            unitPrice = 5000m,
            currency = "NGN",
            inspectionWindowHours = 48,
            buyerPublicId = TestBuyerEscrowId
        };

        // Act
        var response = await BuyerClient.PostAsync("/api/v1/payment-links", ToJson(request));

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task CreateLink_AsSeller_CreatesLink()
    {
        // Arrange — seed the seller + buyer so KYC/escrow-id gating passes.
        await EnsureUserAsync(SellerId, "seller@payguard.test", "Seller", "User",
            Shared.Enums.KYCStatus.Verified, escrowId: TestSellerEscrowId);
        await EnsureUserAsync(BuyerId, "buyer@payguard.test", "Buyer", "User",
            Shared.Enums.KYCStatus.Verified, buyerEscrowId: TestBuyerEscrowId);

        var request = new
        {
            description = "Premium Widget",
            detailedDescription = "Brand new premium widget with 1-year warranty and all accessories",
            category = "Electronics",
            quantity = 2,
            unitPrice = 5000m,
            currency = "NGN",
            inspectionWindowHours = 48,
            buyerPublicId = TestBuyerEscrowId
        };

        // Act
        var response = await SellerClient.PostAsync("/api/v1/payment-links", ToJson(request));

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var link = await ReadAsAsync<PaymentLinkResult>(response);
        Assert.NotNull(link);
        Assert.Equal("Premium Widget", link!.Description);
        Assert.Equal("Brand new premium widget with 1-year warranty and all accessories", link.DetailedDescription);
        Assert.Equal("Electronics", link.Category);
        Assert.Equal(48, link.InspectionWindowHours);
        Assert.Equal(2, link.Quantity);
        Assert.Equal(5000m, link.UnitPrice);
        Assert.Equal(10000m, link.EscrowAmount);
        Assert.Equal(100m, link.BuyerFee);
        Assert.Equal(10100m, link.TotalPrice);
        Assert.Equal("Active", link.Status);
        Assert.NotNull(link.ShareUrl);
        Assert.StartsWith("/pay/", link.ShareUrl);
    }

    // ── Fee Preview (seller only) ─────────────────────────────────────

    [Fact]
    public async Task GetFeePreview_WithoutAuth_ReturnsUnauthorized()
    {
        // Act
        var response = await AnonymousClient.GetAsync("/api/v1/payment-links/fee-preview?unitPrice=5000&quantity=2");

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task GetFeePreview_AsBuyer_Succeeds()
    {
        // Act — any authenticated user can now view fee previews (role switching)
        var response = await BuyerClient.GetAsync("/api/v1/payment-links/fee-preview?unitPrice=5000&quantity=2");

        // Assert — any authenticated user can view fee previews
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task GetFeePreview_AsSeller_ReturnsFeeBreakdown()
    {
        // Act
        var response = await SellerClient.GetAsync("/api/v1/payment-links/fee-preview?unitPrice=5000&quantity=2&currency=NGN");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var preview = await ReadAsAsync<FeePreviewResult>(response);
        Assert.NotNull(preview);
        Assert.Equal(10000m, preview!.EscrowAmount);   // 5000 * 2
        Assert.Equal(100m, preview.BuyerFee);           // 10000 * 0.01
        Assert.Equal(10100m, preview.TotalPrice);       // 10000 * 1.01
        Assert.Equal(100m, preview.SellerFee);          // 10000 * 0.01
        Assert.Equal(9900m, preview.SellerPayout);      // 10000 * 0.99
        Assert.Equal(200m, preview.TotalFee);           // 100 + 100
        Assert.Equal("NGN", preview.Currency);
    }

    [Fact]
    public async Task GetFeePreview_AsSeller_WithZeroUnitPrice_ReturnsBadRequest()
    {
        // Act
        var response = await SellerClient.GetAsync("/api/v1/payment-links/fee-preview?unitPrice=0&quantity=1");

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task GetFeePreview_AsSeller_WithZeroQuantity_ReturnsBadRequest()
    {
        // Act
        var response = await SellerClient.GetAsync("/api/v1/payment-links/fee-preview?unitPrice=1000&quantity=0");

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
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

    // ── Create Link — Contract Creator Validation ───────────────────────

    [Fact]
    public async Task CreateLink_WithShortDetailedDescription_ReturnsBadRequest()
    {
        // Arrange — detailedDescription too short (< 10 chars)
        var request = new
        {
            description = "Test",
            detailedDescription = "Short",
            category = "Electronics",
            quantity = 1,
            unitPrice = 1000m,
            currency = "NGN",
            inspectionWindowHours = 48
        };

        // Act
        var response = await SellerClient.PostAsync("/api/v1/payment-links", ToJson(request));

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task CreateLink_WithInvalidCategory_ReturnsBadRequest()
    {
        // Arrange — category must be one of the valid enum values
        var request = new
        {
            description = "Test Item",
            detailedDescription = "A valid detailed description here",
            category = "InvalidCategory",
            quantity = 1,
            unitPrice = 1000m,
            currency = "NGN",
            inspectionWindowHours = 48
        };

        // Act
        var response = await SellerClient.PostAsync("/api/v1/payment-links", ToJson(request));

        // Assert — the regex validation on the shared DTO will reject invalid categories
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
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
    public async Task Dashboard_AsBuyer_Succeeds()
    {
        // Act — any authenticated user can now access the dashboard (role switching)
        var response = await BuyerClient.GetAsync("/seller/payment-links");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("PayGuard", body);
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

    // ── Decline Link (buyer cancel → seller sees Cancelled) ───────────
    //
    // NOTE: payment-link tokens are HMACs over (buyerId, sellerId, nonce),
    // where the nonce is random per link — so each link gets a UNIQUE token
    // even for the same buyer+seller pair (the Token column is a unique index).
    // The per-test unique buyer is still kept for hermetic isolation.

    [Fact]
    public async Task DeclineLink_WithoutAuth_ReturnsUnauthorized()
    {
        // Act
        var response = await AnonymousClient.PostAsync("/api/v1/payment-links/some-token/decline", null);

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task DeclineLink_AsSeller_ReturnsBadRequest()
    {
        // Arrange — a seller cannot decline their own link. Unique buyer so the
        // token is unique to this test.
        var buyerId = Guid.NewGuid();
        var buyerEscrowId = EscrowIdGenerator.Generate();
        await EnsureUserAsync(SellerId, "seller@payguard.test", "Seller", "User",
            Shared.Enums.KYCStatus.Verified, escrowId: TestSellerEscrowId);
        await EnsureUserAsync(buyerId, $"buyer-{buyerId:N}@payguard.test", "Buyer", "User",
            Shared.Enums.KYCStatus.Verified, buyerEscrowId: buyerEscrowId);

        var created = await SellerClient.PostAsync("/api/v1/payment-links", ToJson(new
        {
            description = "Decline Test Item",
            detailedDescription = "An item created to test the buyer decline flow",
            category = "Electronics",
            quantity = 1,
            unitPrice = 2500m,
            currency = "NGN",
            inspectionWindowHours = 48,
            buyerPublicId = buyerEscrowId
        }));
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        var link = await ReadAsAsync<PaymentLinkResult>(created);
        var token = link!.ShareUrl.Split('/').Last();

        // Act — seller (who created it) tries to decline
        var response = await SellerClient.PostAsync($"/api/v1/payment-links/{token}/decline", null);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task DeclineLink_AsLockedBuyer_MarksLinkCancelled()
    {
        // Arrange — create a link locked to a UNIQUE buyer (unique token)
        var buyerId = Guid.NewGuid();
        var buyerEscrowId = EscrowIdGenerator.Generate();
        await EnsureUserAsync(SellerId, "seller@payguard.test", "Seller", "User",
            Shared.Enums.KYCStatus.Verified, escrowId: TestSellerEscrowId);
        await EnsureUserAsync(buyerId, $"buyer-{buyerId:N}@payguard.test", "Buyer", "User",
            Shared.Enums.KYCStatus.Verified, buyerEscrowId: buyerEscrowId);
        var buyerClient = CreateAuthenticatedClient(buyerId, "Buyer", new[] { "escrow:fund" });

        var created = await SellerClient.PostAsync("/api/v1/payment-links", ToJson(new
        {
            description = "Decline Test Item",
            detailedDescription = "An item created to test the buyer decline flow",
            category = "Electronics",
            quantity = 1,
            unitPrice = 2500m,
            currency = "NGN",
            inspectionWindowHours = 48,
            buyerPublicId = buyerEscrowId
        }));
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        var link = await ReadAsAsync<PaymentLinkResult>(created);
        var token = link!.ShareUrl.Split('/').Last();

        // Act — the locked buyer declines
        var response = await buyerClient.PostAsync($"/api/v1/payment-links/{token}/decline", null);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        // The seller's list now shows the link as Cancelled
        var list = await SellerClient.GetAsync("/api/v1/payment-links");
        var links = await ReadAsAsync<IReadOnlyList<PaymentLinkListItemResult>>(list);
        Assert.NotNull(links);
        var declined = links!.Single(l => l.Id == link.Id);
        Assert.Equal("Cancelled", declined.Status);
    }

    [Fact]
    public async Task DeclineLink_AsNonLockedBuyer_ReturnsBadRequest()
    {
        // Arrange — a third-party user is NOT the locked buyer
        var sellerId = Guid.NewGuid();
        var sellerEscrowId = EscrowIdGenerator.Generate();
        await EnsureUserAsync(sellerId, $"seller-{sellerId:N}@payguard.test", "Seller", "User",
            Shared.Enums.KYCStatus.Verified, escrowId: sellerEscrowId);
        await EnsureUserAsync(BuyerId, "buyer@payguard.test", "Buyer", "User",
            Shared.Enums.KYCStatus.Verified, buyerEscrowId: TestBuyerEscrowId);
        var thirdPartySellerClient = CreateAuthenticatedClient(sellerId, "Seller", new[] { "escrow:release" });

        var created = await SellerClient.PostAsync("/api/v1/payment-links", ToJson(new
        {
            description = "Decline Test Item",
            detailedDescription = "An item created to test the buyer decline flow",
            category = "Electronics",
            quantity = 1,
            unitPrice = 2500m,
            currency = "NGN",
            inspectionWindowHours = 48,
            buyerPublicId = TestBuyerEscrowId
        }));
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        var link = await ReadAsAsync<PaymentLinkResult>(created);
        var token = link!.ShareUrl.Split('/').Last();

        // Act — a different authenticated user (not the locked buyer) declines
        var response = await thirdPartySellerClient.PostAsync($"/api/v1/payment-links/{token}/decline", null);

        // Assert — non-locked caller is rejected with 400 (lock check)
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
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

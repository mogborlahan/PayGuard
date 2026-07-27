using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PayGuard.Escrow.Domain;
using PayGuard.Escrow.Infrastructure;
using PayGuard.Payments.Application;
using PayGuard.Payments.Domain;
using PayGuard.Payments.Infrastructure;
using PayGuard.Shared.Enums;
using PayGuard.Web.DTOs;

namespace PayGuard.Web.Tests.IntegrationTests;

/// <summary>
/// Integration tests for the Paystack webhook endpoint at POST /api/payments/webhook.
/// Tests the payment-link.paid flow where a charge.success webhook marks a payment
/// link as paid via PaymentLinkService.MarkLinkAsPaidByTransactionAsync.
///
/// These tests seed data via repositories in one DI scope and verify results
/// in a separate scope, relying on the InMemory database sharing the same
/// database name across all scopes from the same test factory.
/// </summary>
public class PaystackWebhookControllerTests : IntegrationTestBase
{
    private const string TestSecretKey = "test_secret_key_paystack_hmac_2024";

    private static readonly Guid SellerUserId = Guid.Parse("D4444444-4444-4444-4444-444444444444");
    private static readonly Guid BuyerUserId = Guid.Parse("E5555555-5555-5555-5555-555555555555");

    public PaystackWebhookControllerTests(CustomWebApplicationFactory factory) : base(factory) { }

    /// <summary>
    /// Happy path: a charge.success webhook for a Pending payment that is linked
    /// to a redeemed payment link (Status = Used) should:
    /// 1. Mark the payment as Success
    /// 2. Call MarkLinkAsPaidByTransactionAsync which sets PaidAt on the link
    /// </summary>
    [Fact]
    public async Task Webhook_PaymentLinkPaid_WhenUsedLinkAndPaymentExists_MarksLinkAsPaid()
    {
        var transactionId = Guid.NewGuid();
        var reference = $"PG-INT-{Guid.NewGuid():N}"[..18];
        Guid paymentLinkId;

        // Seed: payment link (redeemed → Used) + payment (Pending)
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PaymentDbContext>();

            var link = new PaymentLink(
                SellerUserId, "Webhook integration test", "Webhook detailed desc", "Electronics",
                1, 5000m, "NGN",
                DateTime.UtcNow.AddDays(7), 48);
            link.MarkRedeemed(BuyerUserId, transactionId);
            db.PaymentLinks.Add(link);
            await db.SaveChangesAsync();
            paymentLinkId = link.Id;

            var payment = new Payment(transactionId, BuyerUserId, 5000m, "NGN", "buyer@example.com");
            payment.Initialize(reference, "access_code", "https://paystack.com/authorize/test");
            db.Payments.Add(payment);
            await db.SaveChangesAsync();
        }

        // Send webhook
        var rawPayload = BuildChargeSuccessPayload(reference, "evt_test_001");
        var signature = ComputeHmacSha256Signature(rawPayload);
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/payments/webhook");
        request.Content = new StringContent(rawPayload, Encoding.UTF8, "application/json");
        request.Headers.Add("x-paystack-signature", signature);
        var response = await AnonymousClient.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        // Verify: link was marked as paid + payment was marked as success
        using (var verifyScope = Factory.Services.CreateScope())
        {
            var db = verifyScope.ServiceProvider.GetRequiredService<PaymentDbContext>();

            var updatedLink = await db.PaymentLinks.FindAsync(paymentLinkId);
            Assert.NotNull(updatedLink);
            Assert.NotNull(updatedLink.PaidAt);

            var updatedPayment = await db.Payments.FirstOrDefaultAsync(p => p.PaystackReference == reference);
            Assert.NotNull(updatedPayment);
            Assert.Equal(PaymentStatus.Success, updatedPayment.Status);
        }
    }

    /// <summary>
    /// When the payment link has NOT been redeemed (Status = Active,
    /// TransactionId = null), MarkLinkAsPaidByTransactionAsync cannot find
    /// the link by transaction ID, so PaidAt should remain null.
    /// </summary>
    [Fact]
    public async Task Webhook_PaymentLinkPaid_WhenLinkNotUsed_DoesNotMarkPaid()
    {
        var transactionId = Guid.NewGuid();
        var reference = $"PG-INT-{Guid.NewGuid():N}"[..18];
        Guid paymentLinkId;

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PaymentDbContext>();

            var link = new PaymentLink(
                SellerUserId, "Not redeemed webhook test", "Not redeemed detailed desc", "Other",
                1, 3000m, "NGN",
                DateTime.UtcNow.AddDays(7), 48);
            // Do NOT call MarkRedeemed — link stays Active, TransactionId = null
            db.PaymentLinks.Add(link);
            await db.SaveChangesAsync();
            paymentLinkId = link.Id;

            var payment = new Payment(transactionId, BuyerUserId, 3000m, "NGN", "buyer@example.com");
            payment.Initialize(reference, "access_code", "https://paystack.com/authorize/test");
            db.Payments.Add(payment);
            await db.SaveChangesAsync();
        }

        var rawPayload = BuildChargeSuccessPayload(reference, "evt_test_002");
        var signature = ComputeHmacSha256Signature(rawPayload);
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/payments/webhook");
        request.Content = new StringContent(rawPayload, Encoding.UTF8, "application/json");
        request.Headers.Add("x-paystack-signature", signature);
        var response = await AnonymousClient.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        // Verify: link's PaidAt should remain null
        using (var verifyScope = Factory.Services.CreateScope())
        {
            var db = verifyScope.ServiceProvider.GetRequiredService<PaymentDbContext>();
            var updatedLink = await db.PaymentLinks.FindAsync(paymentLinkId);
            Assert.NotNull(updatedLink);
            Assert.Null(updatedLink.PaidAt);
        }
    }

    [Fact]
    public async Task Webhook_InvalidSignature_ReturnsBadRequest()
    {
        var rawPayload = BuildChargeSuccessPayload("ref_test", "evt_test");
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/payments/webhook");
        request.Content = new StringContent(rawPayload, Encoding.UTF8, "application/json");
        request.Headers.Add("x-paystack-signature", "invalid_signature_value");
        var response = await AnonymousClient.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var error = await ReadErrorAsync(response);
        Assert.NotNull(error);
        Assert.Contains("signature", error.Error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Webhook_MissingSignatureHeader_ReturnsBadRequest()
    {
        var rawPayload = BuildChargeSuccessPayload("ref_test", "evt_test");
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/payments/webhook");
        request.Content = new StringContent(rawPayload, Encoding.UTF8, "application/json");
        var response = await AnonymousClient.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var error = await ReadErrorAsync(response);
        Assert.NotNull(error);
        Assert.Contains("Missing webhook signature", error.Error);
    }

    // ── PaymentLink Expiry Integration Test ────────────────────────────

    /// <summary>
    /// Verifies that PaymentLinkService.ProcessExpiredLinksAsync marks active
    /// payment links with past ExpiresAt as Expired.
    /// This tests the expiry logic end-to-end through the service layer.
    /// </summary>
    [Fact]
    public async Task PaymentLinkExpiry_WhenLinkExpired_MarksAsExpired()
    {
        Guid linkId;

        // Seed: create a payment link that has already expired
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PaymentDbContext>();

            var link = new PaymentLink(
                SellerUserId, "Expired item", "Expired item detailed desc", "Other",
                2, 2500m, "NGN",
                DateTime.UtcNow.AddDays(-1), 48); // expired yesterday
            db.PaymentLinks.Add(link);
            await db.SaveChangesAsync();
            linkId = link.Id;
            Assert.Equal(PaymentLinkStatus.Active, link.Status); // sanity check
        }

        // Act: process expired links through the service
        using (var processScope = Factory.Services.CreateScope())
        {
            var linkService = processScope.ServiceProvider.GetRequiredService<PaymentLinkService>();
            await linkService.ProcessExpiredLinksAsync();
        }

        // Assert: link should now be Expired
        using (var verifyScope = Factory.Services.CreateScope())
        {
            var db = verifyScope.ServiceProvider.GetRequiredService<PaymentDbContext>();
            var updatedLink = await db.PaymentLinks.FindAsync(linkId);
            Assert.NotNull(updatedLink);
            Assert.Equal(PaymentLinkStatus.Expired, updatedLink.Status);
        }
    }

    /// <summary>
    /// Verifies that ProcessExpiredLinksAsync does NOT expire links that
    /// are still valid (ExpiresAt in the future).
    /// </summary>
    [Fact]
    public async Task PaymentLinkExpiry_WhenLinkStillValid_DoesNotExpire()
    {
        Guid linkId;

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PaymentDbContext>();

            var link = new PaymentLink(
                SellerUserId, "Still valid item", "Still valid detailed desc", "Electronics",
                1, 1000m, "NGN",
                DateTime.UtcNow.AddDays(30), 48); // valid for 30 more days
            db.PaymentLinks.Add(link);
            await db.SaveChangesAsync();
            linkId = link.Id;
        }

        using (var processScope = Factory.Services.CreateScope())
        {
            var linkService = processScope.ServiceProvider.GetRequiredService<PaymentLinkService>();
            await linkService.ProcessExpiredLinksAsync();
        }

        using (var verifyScope = Factory.Services.CreateScope())
        {
            var db = verifyScope.ServiceProvider.GetRequiredService<PaymentDbContext>();
            var updatedLink = await db.PaymentLinks.FindAsync(linkId);
            Assert.NotNull(updatedLink);
            Assert.Equal(PaymentLinkStatus.Active, updatedLink.Status);
        }
    }

    // ── Escrow Funding Integration Test ─────────────────────────────────

    /// <summary>
    /// Verifies that a charge.success webhook for a payment linked to an escrow
    /// transaction funds the transaction correctly.
    ///
    /// Flow:
    /// 1. Create an escrow Transaction in AwaitingFunding status
    /// 2. Create a Payment with the transaction's TxnId and a Paystack reference
    /// 3. Send a valid charge.success webhook with that reference
    /// 4. PaymentService marks payment as Success
    /// 5. Controller calls EscrowService.FundTransactionAsync which funds the txn
    /// </summary>
    [Fact]
    public async Task Webhook_EscrowFunding_WhenPaymentProcessed_FundsTransaction()
    {
        var buyerId = BuyerUserId;
        var sellerId = Guid.NewGuid();
        var reference = $"PG-ESCROW-{Guid.NewGuid():N}"[..18];
        Guid transactionId;

        // Seed: Transaction (AwaitingFunding) + Payment (Pending)
        using (var scope = Factory.Services.CreateScope())
        {
            // Create the escrow transaction
            var escrowDb = scope.ServiceProvider.GetRequiredService<EscrowDbContext>();
            var txn = new Transaction(buyerId, sellerId, 50000m, "NGN", "Escrow funding test", 7);
            escrowDb.Transactions.Add(txn);
            await escrowDb.SaveChangesAsync();
            transactionId = txn.Id;

            // Create the payment linked to this transaction
            var paymentDb = scope.ServiceProvider.GetRequiredService<PaymentDbContext>();
            var payment = new Payment(txn.Id, buyerId, 50000m, "NGN", "buyer@example.com");
            payment.Initialize(reference, "access_code", "https://paystack.com/authorize/test");
            paymentDb.Payments.Add(payment);
            await paymentDb.SaveChangesAsync();
        }

        // Send webhook
        var rawPayload = BuildChargeSuccessPayload(reference, "evt_escrow_001");
        var signature = ComputeHmacSha256Signature(rawPayload);
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/payments/webhook");
        request.Content = new StringContent(rawPayload, Encoding.UTF8, "application/json");
        request.Headers.Add("x-paystack-signature", signature);
        var response = await AnonymousClient.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        // Verify: payment marked as success + transaction funded
        using (var verifyScope = Factory.Services.CreateScope())
        {
            var paymentDb = verifyScope.ServiceProvider.GetRequiredService<PaymentDbContext>();
            var payment = await paymentDb.Payments.FirstOrDefaultAsync(p => p.PaystackReference == reference);
            Assert.NotNull(payment);
            Assert.Equal(PaymentStatus.Success, payment.Status);

            var escrowDb = verifyScope.ServiceProvider.GetRequiredService<EscrowDbContext>();
            var txn = await escrowDb.Transactions.FindAsync(transactionId);
            Assert.NotNull(txn);
            Assert.Equal(TransactionStatus.Funded, txn.Status);
            Assert.NotNull(txn.FundedAt);
        }
    }

    // ── Helpers ──────────────────────────────────────────────────────────

    private static string BuildChargeSuccessPayload(string reference, string eventId)
    {
        return "{" +
            "\"event\":\"charge.success\"," +
            "\"data\":{" +
                "\"id\":\"" + eventId + "\"," +
                "\"reference\":\"" + reference + "\"," +
                "\"status\":\"success\"," +
                "\"amount\":500000," +
                "\"currency\":\"NGN\"," +
                "\"channel\":\"card\"," +
                "\"customer\":{" +
                    "\"customer_code\":\"CUS_test_customer_code\"," +
                    "\"email\":\"buyer@example.com\"" +
                "}," +
                "\"authorization\":{" +
                    "\"authorization_code\":\"AUTH_test_auth_code\"," +
                    "\"channel\":\"card\"," +
                    "\"card_type\":\"visa\"" +
                "}" +
            "}" +
        "}";
    }

    private static string ComputeHmacSha256Signature(string rawBody)
    {
        var keyBytes = Encoding.UTF8.GetBytes(TestSecretKey);
        var bodyBytes = Encoding.UTF8.GetBytes(rawBody);
        var hash = HMACSHA256.HashData(keyBytes, bodyBytes);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }
}

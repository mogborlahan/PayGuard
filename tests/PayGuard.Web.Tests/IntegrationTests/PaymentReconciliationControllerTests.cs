using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PayGuard.Escrow.Infrastructure;

namespace PayGuard.Web.Tests.IntegrationTests;

/// <summary>
/// Integration tests for POST /api/reconciliation/provider-confirmation.
///
/// The endpoint is anonymous by necessity — the provider authenticates with an HMAC signature, not
/// a JWT — but it previously carried NO signature check despite its own documentation claiming one,
/// leaving an unauthenticated write path into the ledger-reconciliation anomaly table.
/// These tests pin the gate shut: an unproven caller must not reach the reconciler at all.
/// </summary>
public class PaymentReconciliationControllerTests : IntegrationTestBase
{
    private const string TestSecretKey = "test_secret_key_paystack_hmac_2024";
    // The versioning middleware makes the public path the /api/v1/ one (the controller's own route
    // template drops the version prefix).
    private const string Path = "/api/v1/reconciliation/provider-confirmation";

    public PaymentReconciliationControllerTests(CustomWebApplicationFactory factory) : base(factory) { }

    [Fact]
    public async Task MissingSignature_IsRejectedAndWritesNothing()
    {
        var payload = BuildPayload($"PG-NOSIG-{Guid.NewGuid():N}"[..24]);

        var response = await AnonymousClient.PostAsync(Path, Json(payload));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(0, await AnomalyCountAsync("UNKNOWN_PROVIDER_REFERENCE"));
    }

    [Fact]
    public async Task InvalidSignature_IsRejectedAndWritesNothing()
    {
        var payload = BuildPayload($"PG-BADSIG-{Guid.NewGuid():N}"[..24]);

        var request = new HttpRequestMessage(HttpMethod.Post, Path)
        {
            Content = Json(payload),
        };
        request.Headers.Add("x-paystack-signature", "deadbeef");

        var response = await AnonymousClient.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(0, await AnomalyCountAsync("UNKNOWN_PROVIDER_REFERENCE"));
    }

    [Fact]
    public async Task ASignatureOverADifferentBody_IsRejected()
    {
        // Proves the signature is verified against the exact bytes received, not just "a signature
        // is present": a valid signature for one payload must not authorize another.
        var signedPayload = BuildPayload($"PG-OTHER-{Guid.NewGuid():N}"[..24]);
        var sentPayload = BuildPayload($"PG-SENT-{Guid.NewGuid():N}"[..24]);

        var request = new HttpRequestMessage(HttpMethod.Post, Path)
        {
            Content = Json(sentPayload),
        };
        request.Headers.Add("x-paystack-signature", Signature(signedPayload));

        var response = await AnonymousClient.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task ASignedConfirmationForAnUnknownReference_IsAcceptedAndFlagged()
    {
        var reference = $"PG-OK-{Guid.NewGuid():N}"[..24];

        var response = await SendSignedAsync(BuildPayload(reference));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, await AnomalyCountAsync("UNKNOWN_PROVIDER_REFERENCE"));
    }

    [Fact]
    public async Task ASignedConfirmationWithAMalformedBody_IsRejected()
    {
        var request = new HttpRequestMessage(HttpMethod.Post, Path)
        {
            Content = new StringContent("{ not json", Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("x-paystack-signature", Signature("{ not json"));

        var response = await AnonymousClient.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    // ── Helpers ──────────────────────────────────────────────────────────

    private Task<HttpResponseMessage> SendSignedAsync(string rawPayload)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, Path)
        {
            Content = new StringContent(rawPayload, Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("x-paystack-signature", Signature(rawPayload));
        return AnonymousClient.SendAsync(request);
    }

    private static StringContent Json(string rawPayload) =>
        new(rawPayload, Encoding.UTF8, "application/json");

    private static string BuildPayload(string providerReference) =>
        "{" +
            "\"providerReference\":\"" + providerReference + "\"," +
            "\"eventType\":\"transfer.success\"," +
            "\"amountMinor\":500000" +
        "}";

    private static string Signature(string rawBody)
    {
        var keyBytes = Encoding.UTF8.GetBytes(TestSecretKey);
        var bodyBytes = Encoding.UTF8.GetBytes(rawBody);
        var hash = HMACSHA256.HashData(keyBytes, bodyBytes);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private async Task<int> AnomalyCountAsync(string anomalyType)
    {
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<EscrowDbContext>();
        return await db.LedgerReconciliationAnomalies.CountAsync(a => a.AnomalyType == anomalyType);
    }
}

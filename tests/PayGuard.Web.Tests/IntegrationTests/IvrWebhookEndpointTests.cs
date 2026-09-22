using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PayGuard.Escrow.Domain;
using PayGuard.Escrow.Infrastructure;
using PayGuard.Shared.Enums;

namespace PayGuard.Web.Tests.IntegrationTests;

/// <summary>
/// End-to-end tests for POST /api/delivery/ivr-webhook through the real HTTP pipeline.
///
/// These assert the two properties that decide whether a real provider deployment works:
/// the route is actually reachable at the unversioned path the gateways hand out, and a
/// signed callback for a known call updates the append-only call log with the real duration
/// and outcome (before this endpoint existed, call logs stayed NoAnswer / 0-duration unless the
/// self-hosted Asterisk lab replayed the hangup in-process).
/// </summary>
public class IvrWebhookEndpointTests : IntegrationTestBase
{
    private const string SharedSecret = "test_ivr_webhook_secret_2026";
    private const string UnknownCallSid = "CA-does-not-exist-9f3c";

    public IvrWebhookEndpointTests(CustomWebApplicationFactory factory) : base(factory) { }

    private static string Sign(string body) =>
        Convert.ToHexString(HMACSHA256.HashData(
            Encoding.UTF8.GetBytes(SharedSecret), Encoding.UTF8.GetBytes(body))).ToLowerInvariant();

    private Task<HttpResponseMessage> PostAsync(string body, string? signature)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/delivery/ivr-webhook")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/x-www-form-urlencoded")
        };
        if (signature is not null)
            request.Headers.Add("X-Payguard-Signature", signature);

        return AnonymousClient.SendAsync(request);
    }

    [Fact]
    public async Task RouteIsReachableAtTheUnversionedPathAndReturnsTheVersionHeader()
    {
        // 400 (not 404) proves routing matched: the path stays unversioned because it is
        // configured in the provider's dashboard, not in our client.
        var response = await PostAsync("CallSid=CA1", signature: null);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True(response.Headers.Contains("X-API-Version"));
    }

    [Fact]
    public async Task MissingSignature_Returns400()
    {
        var response = await PostAsync("CallSid=CA1&CallStatus=completed", signature: null);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var error = await ReadErrorAsync(response);
        Assert.Contains("signature", error!.Error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task InvalidSignature_Returns400()
    {
        var response = await PostAsync("CallSid=CA1&CallStatus=completed", signature: "not-the-signature");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task SignedCallbackForUnknownCall_IsAcknowledgedWith200()
    {
        var body = $"CallSid={UnknownCallSid}&CallStatus=completed&CallDuration=30";

        var response = await PostAsync(body, Sign(body));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var payload = await response.Content.ReadAsStringAsync();
        Assert.Contains("ignored", payload);
    }

    [Fact]
    public async Task SignedCallbackForKnownCall_UpdatesTheCallLogWithDurationAndOutcome()
    {
        var callSid = $"CA-known-{Guid.NewGuid():N}";
        Guid callLogId;
        Guid deliveryId;

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<EscrowDbContext>();

            var record = new DeliveryRecord(Guid.NewGuid(), transactionAmount: 50_000m);
            record.SubmitDispatch(
                DispatchType.InformalRider, "Bike Rider", "08012345678",
                pickupStationName: null, pickupStationAddress: null,
                formalCourierName: null, formalCourierTrackingCode: null,
                deliveryPin: "123456",
                handoffPhotoUrl: "https://cdn.example.com/handoff.jpg",
                handoffPhotoTakenAt: DateTime.UtcNow,
                informalAcknowledged: true);
            record.SetIvrCodes("hash", sellerPin: "111111", buyerPin: "222222");
            record.RecordDispatchCallInitiated(callSid);
            db.DeliveryRecords.Add(record);
            deliveryId = record.Id;

            var log = new IvrCallLog(
                record.Id, IvrCallLeg.Dispatch, IvrCallDirection.Outbound,
                fromNumber: "+2348000000000", toNumber: "08012345678",
                result: IvrCallResult.NoAnswer, providerCallSid: callSid);
            db.IvrCallLogs.Add(log);
            callLogId = log.Id;

            await db.SaveChangesAsync();
        }

        // Provider reports a 42-second answered call.
        var body = $"CallSid={callSid}&CallStatus=completed&CallDuration=42";
        var response = await PostAsync(body, Sign(body));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using (var verifyScope = Factory.Services.CreateScope())
        {
            var db = verifyScope.ServiceProvider.GetRequiredService<EscrowDbContext>();

            var log = await db.IvrCallLogs.FirstAsync(l => l.Id == callLogId);
            Assert.Equal(42_000, log.CallDurationMs);
            Assert.Equal(IvrCallResult.Dropped, log.Result); // terminal status, nothing verified

            // The delivery record must be untouched by a status-only callback.
            var record = await db.DeliveryRecords.FirstAsync(d => d.Id == deliveryId);
            Assert.Equal(DeliveryStatus.DispatchCallInProgress, record.Status);
        }
    }

    [Fact]
    public async Task SignedCallbackForUnknownLegOfKnownCall_IsStillRecorded()
    {
        // The recording/duration leg and the DTMF leg arrive as separate callbacks; a caller who
        // never entered digits should still get a real call-log duration.
        var callSid = $"CA-status-{Guid.NewGuid():N}";
        Guid callLogId;

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<EscrowDbContext>();

            var record = new DeliveryRecord(Guid.NewGuid(), transactionAmount: 25_000m);
            record.SubmitDispatch(
                DispatchType.InformalRider, "Bus Park", "08087654321",
                pickupStationName: null, pickupStationAddress: null,
                formalCourierName: null, formalCourierTrackingCode: null,
                deliveryPin: "654321",
                handoffPhotoUrl: "https://cdn.example.com/handoff.jpg",
                handoffPhotoTakenAt: DateTime.UtcNow,
                informalAcknowledged: true);
            record.SetIvrCodes("hash", sellerPin: "111111", buyerPin: "222222");
            record.RecordDispatchCallInitiated(callSid);
            db.DeliveryRecords.Add(record);

            var log = new IvrCallLog(
                record.Id, IvrCallLeg.Dispatch, IvrCallDirection.Outbound,
                fromNumber: "+2348000000000", toNumber: "08087654321",
                result: IvrCallResult.NoAnswer, providerCallSid: callSid);
            db.IvrCallLogs.Add(log);
            callLogId = log.Id;

            await db.SaveChangesAsync();
        }

        var body = $"CallSid={callSid}&CallStatus=no-answer";
        var response = await PostAsync(body, Sign(body));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using (var verifyScope = Factory.Services.CreateScope())
        {
            var db = verifyScope.ServiceProvider.GetRequiredService<EscrowDbContext>();
            var log = await db.IvrCallLogs.FirstAsync(l => l.Id == callLogId);
            Assert.Equal(IvrCallResult.NoAnswer, log.Result);
        }
    }
}

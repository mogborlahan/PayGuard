using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using PayGuard.Escrow.Application;
using PayGuard.Escrow.Domain;
using PayGuard.Escrow.Infrastructure;
using PayGuard.Payments.Infrastructure;
using PayGuard.Shared.Extensions;
using PayGuard.Web.Controllers;
using PayGuard.Web.Infrastructure;

namespace PayGuard.Web.Tests;

/// <summary>
/// Behavioural tests for the IVR webhook endpoint.
///
/// The endpoint is the piece that was missing entirely: the delivery service handed Twilio /
/// Africa's Talking <c>/api/delivery/ivr-webhook</c> as the callback URL and nothing served it, so
/// on a real provider deployment the phone-entered code leg could never complete. These tests pin
/// the two things that make it safe to expose anonymously — the signature gate (fail closed) and
/// the fact that DTMF is routed through the same verifier as the in-app flow rather than trusted
/// from the caller.
/// </summary>
public class IvrWebhookControllerTests
{
    private const string SharedSecret = "ivr_webhook_shared_secret_for_tests";
    private const string TwilioToken = "twilio_auth_token_for_tests";
    private const string PublicBaseUrl = "https://api.payguard.app";

    private readonly Mock<DeliveryService> _delivery = CreateDeliveryMock();

    private static Mock<DeliveryService> CreateDeliveryMock()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Delivery:UseFixedTestCodes"] = "false",
            ["Ivr:PublicBaseUrl"] = PublicBaseUrl
        }).Build();

        return new Mock<DeliveryService>(
            null!, null!, null!, null!, null!, null!,
            config, NullLogger<DeliveryService>.Instance);
    }

    private static IConfiguration Config(bool withSharedSecret = true, bool withTwilio = true)
    {
        var values = new Dictionary<string, string?>
        {
            ["Ivr:PublicBaseUrl"] = PublicBaseUrl
        };

        if (withSharedSecret) values["Ivr:WebhookSecret"] = SharedSecret;
        if (withTwilio) values["Twilio:AuthToken"] = TwilioToken;

        return new ConfigurationBuilder().AddInMemoryCollection(values).Build();
    }

    private IvrWebhookController CreateController(
        string body,
        string? genericSignature = null,
        string? twilioSignature = null,
        bool withSharedSecret = true,
        bool withTwilio = true)
    {
        var controller = new IvrWebhookController(
            _delivery.Object,
            new HmacWebhookSignatureVerifier(),
            Config(withSharedSecret, withTwilio),
            NullLogger<IvrWebhookController>.Instance);

        var context = new DefaultHttpContext();
        context.Request.Path = DeliveryService.IvrWebhookPath;
        context.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(body));
        context.Request.ContentType = "application/x-www-form-urlencoded";

        if (genericSignature is not null)
            context.Request.Headers[IvrWebhookSignature.GenericSignatureHeader] = genericSignature;
        if (twilioSignature is not null)
            context.Request.Headers[IvrWebhookSignature.TwilioSignatureHeader] = twilioSignature;

        controller.ControllerContext = new ControllerContext { HttpContext = context };
        return controller;
    }

    private static string Sign(string body)
    {
        var hash = System.Security.Cryptography.HMACSHA256.HashData(
            Encoding.UTF8.GetBytes(SharedSecret), Encoding.UTF8.GetBytes(body));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private void SetupProcessSuccess() =>
        _delivery
            .Setup(d => d.ProcessIvrWebhookAsync(
                It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<int?>(),
                It.IsAny<IvrCallResult?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success());

    private void SetupDtmf(Result<DtmfVerificationResult> result) =>
        _delivery
            .Setup(d => d.VerifyDtmfAsync(It.IsAny<VerifyIvrDtmfCommand>()))
            .ReturnsAsync(result);

    // ── Signature gate ───────────────────────────────────────────────────────

    [Fact]
    public async Task MissingSignature_Returns400AndNeverTouchesTheDelivery()
    {
        var response = await CreateController("CallSid=CA1&CallStatus=completed")
            .HandleIvrWebhook();

        Assert.IsType<BadRequestObjectResult>(response);
        _delivery.Verify(d => d.ProcessIvrWebhookAsync(
            It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<int?>(),
            It.IsAny<IvrCallResult?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task InvalidSignature_Returns400()
    {
        var response = await CreateController(
            "CallSid=CA1&CallStatus=completed", genericSignature: "deadbeef").HandleIvrWebhook();

        Assert.IsType<BadRequestObjectResult>(response);
    }

    [Fact]
    public async Task NoSecretConfigured_RefusesEveryCallback()
    {
        // Fail closed: with no configured secret an unsigned callback could confirm a delivery.
        var response = await CreateController(
            "CallSid=CA1&CallStatus=completed",
            withSharedSecret: false,
            withTwilio: false).HandleIvrWebhook();

        // StatusCode(503, body) yields an ObjectResult, not a StatusCodeResult.
        var result = Assert.IsType<ObjectResult>(response);
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, result.StatusCode);
    }

    [Fact]
    public async Task ValidSignature_ReachesTheDeliveryService()
    {
        SetupProcessSuccess();
        const string body = "CallSid=CA1&CallStatus=completed&CallDuration=30";

        var response = await CreateController(body, genericSignature: Sign(body)).HandleIvrWebhook();

        Assert.IsType<OkObjectResult>(response);
        _delivery.Verify(d => d.ProcessIvrWebhookAsync(
            "CA1", null, 30_000, IvrCallResult.Dropped, false, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ValidTwilioSignature_IsAccepted()
    {
        SetupProcessSuccess();
        const string body = "CallSid=CA-twilio&CallStatus=completed&CallDuration=30";
        var url = $"{PublicBaseUrl}/api/delivery/ivr-webhook";

        var builder = new StringBuilder(url);
        foreach (var (key, value) in IvrWebhookSignature.ParseFormParameters(body)
                     .OrderBy(p => p.Key, StringComparer.Ordinal))
            builder.Append(key).Append(value);

        var signature = Convert.ToBase64String(System.Security.Cryptography.HMACSHA1.HashData(
            Encoding.UTF8.GetBytes(TwilioToken), Encoding.UTF8.GetBytes(builder.ToString())));

        var response = await CreateController(body, twilioSignature: signature).HandleIvrWebhook();

        Assert.IsType<OkObjectResult>(response);
        _delivery.Verify(d => d.ProcessIvrWebhookAsync(
            "CA-twilio", null, 30_000, IvrCallResult.Dropped, false, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task InvalidTwilioSignature_Returns400()
    {
        var response = await CreateController(
            "CallSid=CA-twilio&CallStatus=completed", twilioSignature: "not-a-signature").HandleIvrWebhook();

        Assert.IsType<BadRequestObjectResult>(response);
    }

    // ── DTMF routing ─────────────────────────────────────────────────────────

    [Fact]
    public async Task Digits_AreVerifiedThroughTheServiceNotTrustedFromTheCaller()
    {
        SetupDtmf(Result.Success(new DtmfVerificationResult(true, false, "PIN verified.", 3)));
        SetupProcessSuccess();
        const string body = "CallSid=CA1&Digits=123456&CallStatus=completed";

        var response = await CreateController(body, genericSignature: Sign(body)).HandleIvrWebhook();

        Assert.IsType<OkObjectResult>(response);
        _delivery.Verify(d => d.VerifyDtmfAsync(
            It.Is<VerifyIvrDtmfCommand>(c => c.CallSid == "CA1" && c.DtmfDigits == "123456")), Times.Once);
    }

    [Fact]
    public async Task DtmfRejected_StillRecordsTheCallCompletion()
    {
        // A Gather callback for a leg that is no longer active must not throw away the duration
        // and recording that the same request carries.
        SetupDtmf(Result.Failure<DtmfVerificationResult>("Delivery record not found for this call."));
        SetupProcessSuccess();
        const string body = "CallSid=CA1&Digits=999999&CallStatus=completed&CallDuration=20";

        var response = await CreateController(body, genericSignature: Sign(body)).HandleIvrWebhook();

        Assert.IsType<OkObjectResult>(response);
        _delivery.Verify(d => d.ProcessIvrWebhookAsync(
            "CA1", null, 20_000, null, false, It.IsAny<CancellationToken>()), Times.Once);
    }

    // ── Acknowledgement semantics ────────────────────────────────────────────

    [Fact]
    public async Task UnknownCallSid_IsAcknowledgedNotRetried()
    {
        // Providers retry non-2xx; a callback for a call we do not know would be retried forever.
        // An unknown SID is the branch that also attempts the inbound ANI binding, so this stub
        // stands in for a call that matched no armed delivery.
        _delivery
            .Setup(d => d.ProcessIvrWebhookAsync(
                It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<int?>(),
                It.IsAny<IvrCallResult?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Failure(
                $"{DeliveryService.UnknownCallSidError}: CA-ghost"));
        _delivery
            .Setup(d => d.HandleInboundRiderCallAsync(It.IsAny<HandleInboundRiderCallCommand>()))
            .ReturnsAsync(InboundRiderCallResult.Rejected());
        const string body = "CallSid=CA-ghost&CallStatus=completed";

        var response = await CreateController(body, genericSignature: Sign(body)).HandleIvrWebhook();

        var ok = Assert.IsType<OkObjectResult>(response);
        Assert.Contains("ignored", ok.Value!.ToString());
    }

    [Fact]
    public async Task UnknownCallSid_WithAMatchingAni_BindsTheDeliveryAndAcknowledges()
    {
        // The inbound leg's happy path: a SID we do not know is a call the rider placed, and its
        // caller ID matched an armed delivery. The completion update is retried after the bind
        // because the bind is what creates the call-log row it writes to.
        _delivery
            .Setup(d => d.ProcessIvrWebhookAsync(
                It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<int?>(),
                It.IsAny<IvrCallResult?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Failure(
                $"{DeliveryService.UnknownCallSidError}: CA-inbound"));
        _delivery
            .Setup(d => d.HandleInboundRiderCallAsync(It.IsAny<HandleInboundRiderCallCommand>()))
            .ReturnsAsync(InboundRiderCallResult.BoundTo(Guid.NewGuid(), "CA-inbound", "789012"));
        const string body = "CallSid=CA-inbound&CallStatus=completed&From=08012345678";

        var controller = CreateController(body, genericSignature: Sign(body));
        var response = await controller.HandleIvrWebhook();

        var ok = Assert.IsType<OkObjectResult>(response);
        Assert.Contains("bound", ok.Value!.ToString());
        _delivery.Verify(d => d.HandleInboundRiderCallAsync(
            It.Is<HandleInboundRiderCallCommand>(c =>
                c.CallSid == "CA-inbound" && c.CallerNumber == "08012345678")), Times.Once);

        // The dialplan reads the buyer's half from this header, so a bound call must carry it.
        Assert.Equal(
            "789012",
            controller.Response.Headers[IvrWebhookController.AnnouncedCodeHeader].ToString());
    }

    [Fact]
    public async Task InboundHandoffCall_ThatIsNotBound_SendsNoAnnouncedCodeHeader()
    {
        // The header is the only channel the code can reach the dialplan on. If it leaked on the
        // rejected path, anyone who dialled the handoff number would be told a buyer's code and the
        // possession proof would be worth nothing.
        _delivery
            .Setup(d => d.ProcessIvrWebhookAsync(
                It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<int?>(),
                It.IsAny<IvrCallResult?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Failure(
                $"{DeliveryService.UnknownCallSidError}: CA-stranger"));
        _delivery
            .Setup(d => d.HandleInboundRiderCallAsync(It.IsAny<HandleInboundRiderCallCommand>()))
            .ReturnsAsync(InboundRiderCallResult.Rejected());
        const string body = "CallSid=CA-stranger&CallStatus=completed&From=08099999999";

        var controller = CreateController(body, genericSignature: Sign(body));
        var response = await controller.HandleIvrWebhook();

        var ok = Assert.IsType<OkObjectResult>(response);
        Assert.Contains("ignored", ok.Value!.ToString());
        Assert.False(
            controller.Response.Headers.ContainsKey(IvrWebhookController.AnnouncedCodeHeader),
            "a rejected caller must not receive a delivery code");
    }

    [Fact]
    public async Task InboundHandoffCall_WithoutACallerNumber_IsNeverAttemptedAsBound()
    {
        // A callback that carries no ANI cannot satisfy the possession proof. Treating "absent" as
        // "matches whatever is armed" would let anyone with the handoff number bind to any armed
        // delivery, so the service must be asked with a null number and the result ignored here.
        _delivery
            .Setup(d => d.ProcessIvrWebhookAsync(
                It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<int?>(),
                It.IsAny<IvrCallResult?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Failure(
                $"{DeliveryService.UnknownCallSidError}: CA-anon"));
        _delivery
            .Setup(d => d.HandleInboundRiderCallAsync(It.IsAny<HandleInboundRiderCallCommand>()))
            .ReturnsAsync(InboundRiderCallResult.Rejected());
        const string body = "CallSid=CA-anon&CallStatus=completed&From=anonymous";

        var response = await CreateController(body, genericSignature: Sign(body)).HandleIvrWebhook();

        var ok = Assert.IsType<OkObjectResult>(response);
        Assert.Contains("ignored", ok.Value!.ToString());
        _delivery.Verify(d => d.HandleInboundRiderCallAsync(
            It.Is<HandleInboundRiderCallCommand>(c => c.CallerNumber == null)), Times.Once);
    }

    [Fact]
    public async Task ProcessingFailure_Returns500SoTheProviderRetries()
    {
        _delivery
            .Setup(d => d.ProcessIvrWebhookAsync(
                It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<int?>(),
                It.IsAny<IvrCallResult?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Failure("Failed to process IVR webhook: database is unreachable"));
        const string body = "CallSid=CA1&CallStatus=completed";

        var response = await CreateController(body, genericSignature: Sign(body)).HandleIvrWebhook();

        var result = Assert.IsType<ObjectResult>(response);
        Assert.Equal(StatusCodes.Status500InternalServerError, result.StatusCode);
    }

    [Fact]
    public async Task BodyWithoutCallIdentifier_Returns400()
    {
        const string body = "CallStatus=completed&CallDuration=12";

        var response = await CreateController(body, genericSignature: Sign(body)).HandleIvrWebhook();

        Assert.IsType<BadRequestObjectResult>(response);
    }

    [Fact]
    public void CallbackUrlHandedToProviders_MatchesTheImplementedRoute()
    {
        // The gateways hand this URL to the provider; the controller serves it. If either side
        // drifts, the provider has nowhere to deliver the callback and the endpoint quietly becomes
        // dead code again — exactly how it went unnoticed the first time.
        Assert.Equal("api/delivery", IvrWebhookRoute.ControllerTemplate);
        Assert.Equal("ivr-webhook", IvrWebhookRoute.ActionTemplate);
        Assert.Equal(
            DeliveryService.IvrWebhookPath,
            $"/{IvrWebhookRoute.ControllerTemplate}/{IvrWebhookRoute.ActionTemplate}");
    }
}

/// <summary>Route declared on the controller, read without a host so the test cannot go stale.</summary>
internal static class IvrWebhookRoute
{
    internal static readonly string ControllerTemplate =
        typeof(PayGuard.Web.Controllers.IvrWebhookController)
            .GetCustomAttributes(typeof(Microsoft.AspNetCore.Mvc.RouteAttribute), inherit: false)
            .Cast<Microsoft.AspNetCore.Mvc.RouteAttribute>()
            .Single().Template!;

    internal static readonly string ActionTemplate =
        typeof(PayGuard.Web.Controllers.IvrWebhookController)
            .GetMethod(nameof(PayGuard.Web.Controllers.IvrWebhookController.HandleIvrWebhook))!
            .GetCustomAttributes(typeof(Microsoft.AspNetCore.Mvc.HttpPostAttribute), inherit: false)
            .Cast<Microsoft.AspNetCore.Mvc.HttpPostAttribute>()
            .Single().Template!;
}

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using PayGuard.Escrow.Application;
using PayGuard.Escrow.Infrastructure;
using PayGuard.Shared.Abstractions;
using PayGuard.Shared.DTOs;
using PayGuard.Web.Infrastructure;
using PayGuard.Web.Middleware;

namespace PayGuard.Web.Controllers;

/// <summary>
/// Receives telephony-provider callbacks for the IVR delivery flow.
///
/// This is the URL the gateways already hand to providers
/// (<c>callbackUrl = "/api/delivery/ivr-webhook"</c> in the dispatch call, the rider-arrival call
/// and the re-announce call). It was never served: the Asterisk lab worked around that by replaying
/// hangups in-process from the ARI monitor, and the mock gateway through
/// <c>/api/v1/delivery/mock-enter-dtmf</c> — but on a real Twilio / Africa's Talking deployment the
/// provider had nowhere to deliver the Gather result, so the DTMF leg could not complete and call
/// logs never received a real duration or recording.
///
/// Anonymous by necessity — telephony providers do not carry our JWTs. Authentication is the
/// provider signature, and it fails closed: with neither <c>Twilio:AuthToken</c> nor
/// <c>Ivr:WebhookSecret</c> configured the endpoint refuses every request (503) rather than
/// accepting unsigned callbacks that could mark a delivery confirmed.
///
/// The route deliberately stays unversioned (the controller is exempted from
/// <see cref="VersionPrefixConvention"/>) because it is configured in an external system: changing
/// it means re-configuring every provider.
/// </summary>
[ApiController]
[Route("api/delivery")]
[EnableRateLimiting("Webhook")]
[SkipSanitization]
[ApiExplorerSettings(IgnoreApi = true)]
public class IvrWebhookController : ControllerBase
{
    /// <summary>Config key holding the shared secret for the generic HMAC-SHA256 signature.</summary>
    public const string WebhookSecretConfigKey = "Ivr:WebhookSecret";

    /// <summary>
    /// Config key holding the externally visible base URL of this API. Twilio signs the absolute
    /// URL and both providers require an absolute <c>callBackUrl</c>, so a real deployment must set
    /// it; when unset the signature check falls back to the request's own scheme/host.
    /// </summary>
    public const string PublicBaseUrlConfigKey = "Ivr:PublicBaseUrl";

    private const string TwilioAuthTokenConfigKey = "Twilio:AuthToken";

    /// <summary>
    /// Response header carrying the buyer's 6-digit half to the inbound dialplan, and present only
    /// when a caller's number matched an armed delivery. Its presence is the bound signal.
    /// </summary>
    public const string AnnouncedCodeHeader = "X-Payguard-Announced-Code";

    private readonly DeliveryService _deliveryService;
    private readonly IWebhookSignatureVerifier _signatureVerifier;
    private readonly IConfiguration _configuration;
    private readonly ILogger<IvrWebhookController> _logger;

    public IvrWebhookController(
        DeliveryService deliveryService,
        IWebhookSignatureVerifier signatureVerifier,
        IConfiguration configuration,
        ILogger<IvrWebhookController> logger)
    {
        _deliveryService = deliveryService;
        _signatureVerifier = signatureVerifier;
        _configuration = configuration;
        _logger = logger;
    }

    /// <summary>
    /// Processes a provider callback: verifies the signature, stamps the call log with the outcome
    /// / duration / recording, and routes DTMF digits through the same verifier the in-app flow
    /// uses (so a match can never be asserted by a caller who does not own the call).
    ///
    /// Returns 200 for anything it has acknowledged, including a callback for a call SID it does
    /// not recognise — providers retry non-2xx responses, and an unknown SID would be retried until
    /// it aged out.
    /// </summary>
    /// <remarks>
    /// A call SID that is already known is a call we placed, and is only ever completed here. A SID
    /// we do not recognise is a call the rider dialled in, and is the single point at which the ANI
    /// is bound to the declared rider number (DEC-6) — see the unknown-SID branch below.
    /// </remarks>
    [AllowAnonymous]
    [HttpPost("ivr-webhook")]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    [ProducesResponseType(typeof(ErrorResponse), 503)]
    public async Task<IActionResult> HandleIvrWebhook()
    {
        string rawBody;
        using (var reader = new StreamReader(Request.Body, leaveOpen: false))
        {
            rawBody = await reader.ReadToEndAsync();
        }

        var verification = VerifySignature(rawBody);
        if (verification is not null)
            return verification;

        var payload = IvrWebhookParser.Parse(rawBody, Request.ContentType);
        if (payload is null)
        {
            _logger.LogWarning("IVR webhook received without a call identifier");
            return BadRequest(new ErrorResponse("Missing call identifier", 400));
        }

        // DTMF first: a Gather callback and a status callback can arrive as separate requests, and
        // the digits are what decide Match/Mismatch on the call log.
        if (payload.Digits is not null)
        {
            // IsDispatchLeg is deliberately false/unspecified: VerifyDtmfAsync derives the active
            // leg from the delivery record's status, which is the only trustworthy source — a
            // caller-supplied leg would let a dispatch-code callback claim the delivery leg.
            var dtmf = await _deliveryService.VerifyDtmfAsync(
                new VerifyIvrDtmfCommand(payload.CallSid, payload.Digits, IsDispatchLeg: false));

            if (dtmf.IsFailure)
            {
                // Not fatal: the call may not be on an active leg (already verified, expired, or a
                // status-only callback carrying stray digits). The call-completion update below
                // still applies, so log and continue rather than discarding the callback.
                _logger.LogWarning(
                    "IVR webhook DTMF verification failed for call {CallSid}: {Error}",
                    payload.CallSid, dtmf.Error);
            }
            else
            {
                _logger.LogInformation(
                    "IVR webhook DTMF processed for call {CallSid}: match={Match}, locked={Locked}",
                    payload.CallSid, dtmf.Value!.IsMatch, dtmf.Value.IsDeliveryLocked);
            }
        }

        var result = await _deliveryService.ProcessIvrWebhookAsync(
            payload.CallSid,
            payload.RecordingUrl,
            payload.DurationMs,
            payload.Result,
            payload.DisclosurePlayed);

        if (result.IsFailure)
        {
            if (result.Error?.StartsWith(DeliveryService.UnknownCallSidError, StringComparison.Ordinal) == true)
            {
                // A SID we do not recognise is a call we did not place — i.e. the rider dialling the
                // handoff number. It is the one moment the ANI binding is decided.
                //
                // The unknown-SID test is what makes this safe rather than a coincidence: an
                // outbound dispatch or handoff call records its SID at place time, so it can never
                // reach this branch. Testing "does the payload carry a caller number" instead
                // would be wrong on the dispatch leg, where `From` is the same rider's number —
                // a dispatch callback would bind the delivery and read the buyer's code aloud to
                // the seller.
                var inbound = await _deliveryService.HandleInboundRiderCallAsync(
                    new HandleInboundRiderCallCommand(payload.CallSid, payload.CallerNumber));

                if (inbound.Accepted)
                {
                    // The inbound bind created the call-log row, so the completion update that
                    // failed above now has something to write the duration and outcome to.
                    var afterBind = await _deliveryService.ProcessIvrWebhookAsync(
                        payload.CallSid,
                        payload.RecordingUrl,
                        payload.DurationMs,
                        payload.Result,
                        payload.DisclosurePlayed);

                    if (afterBind.IsFailure)
                    {
                        _logger.LogError(
                            "Inbound handoff call {CallSid} bound to delivery {DeliveryId} but its " +
                            "completion update failed: {Error}",
                            payload.CallSid, inbound.DeliveryRecordId, afterBind.Error);
                    }

                    // The dialplan reads the buyer's half from this header and announces it. It
                    // travels in a header rather than the body because Asterisk cannot parse JSON,
                    // and because the header's presence is then the single bound signal: a rejected
                    // caller gets no header, so no code, and an empty dialplan variable. Reaching
                    // this point means the ANI already matched the declared rider number, so the
                    // code is that caller's to hear.
                    if (!string.IsNullOrEmpty(inbound.AnnouncedCode))
                        Response.Headers[AnnouncedCodeHeader] = inbound.AnnouncedCode;

                    return Ok(new
                    {
                        status = "bound",
                        callSid = payload.CallSid,
                        deliveryRecordId = inbound.DeliveryRecordId
                    });
                }

                // Not bound, and deliberately indistinguishable from any other unknown call: the
                // response must not reveal whether a delivery exists or whose number it is bound
                // to. Acknowledged rather than rejected so providers stop retrying.
                _logger.LogWarning(
                    "IVR webhook for unknown call SID {CallSid} was not bound to an armed delivery; " +
                    "acknowledged without processing",
                    payload.CallSid);
                return Ok(new { status = "ignored", callSid = payload.CallSid, reason = "unknown_call_sid" });
            }

            _logger.LogError("IVR webhook processing failed for call {CallSid}: {Error}",
                payload.CallSid, result.Error);
            return StatusCode(StatusCodes.Status500InternalServerError,
                new ErrorResponse(result.Error!, 500));
        }

        return Ok(new
        {
            status = "success",
            callSid = payload.CallSid,
            durationMs = payload.DurationMs,
            outcome = payload.Result?.ToString()
        });
    }

    /// <summary>
    /// Verifies the callback signature. Returns a response to short-circuit with, or null when the
    /// request is authentic. Fails closed: no configured secret means no accepted callback.
    /// </summary>
    private IActionResult? VerifySignature(string rawBody)
    {
        var twilioSignature = Request.Headers[IvrWebhookSignature.TwilioSignatureHeader].FirstOrDefault();
        var twilioAuthToken = _configuration[TwilioAuthTokenConfigKey];

        if (!string.IsNullOrEmpty(twilioSignature))
        {
            if (string.IsNullOrWhiteSpace(twilioAuthToken))
            {
                _logger.LogError(
                    "IVR webhook carried {Header} but {ConfigKey} is not configured — refusing it",
                    IvrWebhookSignature.TwilioSignatureHeader, TwilioAuthTokenConfigKey);
                return StatusCode(StatusCodes.Status503ServiceUnavailable,
                    new ErrorResponse("IVR webhook verification is not configured", 503));
            }

            var parameters = IvrWebhookSignature.ParseFormParameters(rawBody);
            if (!IvrWebhookSignature.VerifyTwilio(
                    twilioAuthToken, RequestUrlForSignature(), parameters, twilioSignature))
            {
                _logger.LogWarning("IVR webhook received with an invalid Twilio signature");
                return BadRequest(new ErrorResponse("Invalid webhook signature", 400));
            }

            return null;
        }

        var sharedSecret = _configuration[WebhookSecretConfigKey];
        if (string.IsNullOrWhiteSpace(sharedSecret))
        {
            // Fail closed. An unsigned callback could mark a delivery confirmed, so an
            // unconfigured endpoint must not accept anything.
            _logger.LogError(
                "IVR webhook received but neither {Twilio} nor {Secret} is configured — refusing it",
                TwilioAuthTokenConfigKey, WebhookSecretConfigKey);
            return StatusCode(StatusCodes.Status503ServiceUnavailable,
                new ErrorResponse("IVR webhook verification is not configured", 503));
        }

        var signature = Request.Headers[IvrWebhookSignature.GenericSignatureHeader].FirstOrDefault();
        if (string.IsNullOrEmpty(signature))
        {
            _logger.LogWarning("IVR webhook received without a signature header");
            return BadRequest(new ErrorResponse("Missing webhook signature", 400));
        }

        if (!_signatureVerifier.Verify(rawBody, signature, sharedSecret))
        {
            _logger.LogWarning("IVR webhook received with an invalid signature");
            return BadRequest(new ErrorResponse("Invalid webhook signature", 400));
        }

        return null;
    }

    /// <summary>
    /// Reconstructs the absolute URL the provider signed. Prefers the configured public base URL
    /// (correct behind a load balancer / tunnel, where the request's own host is not what the
    /// provider was given) and falls back to the request's scheme + host.
    /// </summary>
    private string RequestUrlForSignature()
    {
        var path = Request.Path.Value ?? "/api/delivery/ivr-webhook";
        var configuredBase = _configuration[PublicBaseUrlConfigKey]?.TrimEnd('/');

        if (!string.IsNullOrWhiteSpace(configuredBase))
            return $"{configuredBase}{path}";

        return $"{Request.Scheme}://{Request.Host}{path}";
    }
}

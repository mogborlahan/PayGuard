using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PayGuard.Escrow.Application;
using PayGuard.Escrow.Services;
using PayGuard.Escrow.Infrastructure;
using PayGuard.Shared.DTOs;
using PayGuard.Shared.Extensions;
using PayGuard.Web.DTOs;
using PayGuard.Web.Middleware;
using PayGuard.Web.Infrastructure;

namespace PayGuard.Web.Controllers;

/// <summary>
/// Manages the physical delivery and return flow for escrow transactions:
/// IVR-based dispatch/delivery verification, legacy PIN confirmation, still-waiting pings,
/// return handling, and delivery reissue.
/// </summary>
[ApiController]
[Route("api/[controller]")]
[Authorize]
[EnableRateLimiting("Global")]
public class DeliveryController : BaseController
{
    private readonly DeliveryService _deliveryService;

    public DeliveryController(DeliveryService deliveryService)
    {
        _deliveryService = deliveryService;
    }

    // ── Dispatch Flow ──────────────────────────────────────────────

    /// <summary>
    /// Seller submits dispatch details for a funded escrow transaction.
    /// Generates both a legacy 6-digit PIN and IVR split codes.
    /// Requires handoff photo for informal/bus-park dispatch.
    /// </summary>
    [HttpPost("{transactionId:guid}/submit-dispatch")]
    [ProducesResponseType(typeof(DeliveryRecordDetailResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> SubmitDispatch(Guid transactionId, [FromBody] SubmitDispatchRequest request)
    {
        var userId = GetUserId();
        var command = new SubmitDispatchCommand(
            transactionId, userId, request.DispatchType,
            request.RiderOrBusName, request.RiderOrBusPhone,
            request.PickupStationName, request.PickupStationAddress,
            request.FormalCourierName, request.FormalCourierTrackingCode,
            request.HandoffPhotoUrl, request.HandoffPhotoTakenAt,
            request.InformalAcknowledged,
            request.WarningDisplayed);

        var result = await _deliveryService.SubmitDispatchAsync(command);
        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        return Ok(result.Value);
    }

    /// <summary>
    /// Seller triggers the outbound handoff call to the rider/bus for dispatch confirmation.
    /// The call announces the seller's first 6 split digits; the seller enters them in the app
    /// to confirm the dispatch. Returns the call SID and seller code for reference.
    /// </summary>
    [HttpPost("{transactionId:guid}/trigger-dispatch-call")]
    [ProducesResponseType(typeof(DispatchIvrResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> TriggerDispatchCall(Guid transactionId)
    {
        var userId = GetUserId();
        var command = new TriggerDispatchCallCommand(transactionId, userId);
        var result = await _deliveryService.TriggerDispatchCallAsync(command);
        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        return Ok(result.Value);
    }

    // ── Delivery IVR Flow ──────────────────────────────────────────

    /// <summary>
    /// Buyer acknowledges the rider has arrived ("Rider arrived"). The delivery service
    /// places an outbound call to the rider announcing the buyer's 6-digit delivery code,
    /// which the rider then reads to the buyer in person so they can confirm the handoff in-app.
    /// POST /api/v1/delivery/{transactionId}/rider-is-here
    /// </summary>
    [HttpPost("{transactionId:guid}/rider-is-here")]
    [ProducesResponseType(typeof(DeliveryIvrInitResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> RiderIsHere(Guid transactionId)
    {
        var userId = GetUserId();
        var command = new RiderIsHereCommand(transactionId, userId);
        var result = await _deliveryService.RiderIsHereAsync(command);
        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        return Ok(result.Value);
    }

    /// <summary>
    /// Buyer asks the system to re-call the rider and re-announce the delivery code
    /// (the rider missed the first call / the buyer didn't hear the code). The delivery
    /// stays in RiderArrived — this is a soft re-call, NOT a reissue.
    /// POST /api/v1/delivery/{transactionId}/re-announce-rider-code
    /// </summary>
    [HttpPost("{transactionId:guid}/re-announce-rider-code")]
    [ProducesResponseType(typeof(DeliveryIvrInitResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> ReAnnounceRiderCode(Guid transactionId)
    {
        var userId = GetUserId();
        var command = new ReAnnounceRiderCodeCommand(transactionId, userId);
        var result = await _deliveryService.ReAnnounceRiderCodeAsync(command);
        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        return Ok(result.Value);
    }

    /// <summary>
    /// Buyer initiates the delivery IVR verification (simulates rider calling in).
    /// In production, this would be triggered by an inbound webhook from the telco provider.
    /// Kept for backward compatibility — the primary buyer flow is now "Rider is Here"
    /// (POST /rider-is-here) which calls the rider outbound with the announced delivery code.
    /// </summary>
    [HttpPost("{transactionId:guid}/initiate-delivery-call")]
    [ProducesResponseType(typeof(DeliveryIvrInitResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> InitiateDeliveryCall(Guid transactionId)
    {
        var userId = GetUserId();
        var command = new TriggerDeliveryCallCommand(transactionId, userId);
        var result = await _deliveryService.InitiateDeliveryCallAsync(command);
        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        return Ok(result.Value);
    }

    // ── DTMF Verification (Mock/Webhook) ───────────────────────────

    /// <summary>
    /// Simulates DTMF entry for development/testing with the MockIvrGateway.
    /// In production, this endpoint would be replaced by a telephony provider webhook.
    /// Requires authentication and is gated to Development/Staging (or Mock:Enabled=true
    /// outside those environments) via [MockOnly]. Strictly rate-limited.
    /// POST /api/v1/delivery/mock-enter-dtmf
    /// Body: { "callSid": "...", "dtmfDigits": "1234" }
    /// </summary>
    [HttpPost("mock-enter-dtmf")]
    [MockOnly]
    [EnableRateLimiting("DtmfMock")]
    [ProducesResponseType(typeof(DtmfVerificationResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> MockEnterDtmf([FromBody] MockDtmfEntryRequest request)
    {
        var command = new VerifyIvrDtmfCommand(request.CallSid, request.DtmfDigits, request.IsDispatchLeg);
        var result = await _deliveryService.VerifyDtmfAsync(command);
        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        return Ok(result.Value);
    }

    // ── Reissue Flow ───────────────────────────────────────────────

    /// <summary>
    /// Reissues a locked delivery record with a new PIN code.
    /// Max 2 reissues allowed — on 3rd lockout, the transaction is escalated for admin review.
    /// </summary>
    [HttpPost("{transactionId:guid}/reissue-delivery")]
    [ProducesResponseType(typeof(ReissueDeliveryResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> ReissueDelivery(Guid transactionId)
    {
        var userId = GetUserId();
        var command = new ReissueDeliveryCommand(transactionId, userId);
        var result = await _deliveryService.ReissueDeliveryAsync(command);
        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        return Ok(result.Value);
    }

    // ── Two-Step Flow: Confirm Dispatch / Verify Delivery Code ──────

    /// <summary>
    /// Seller completes the dispatch after the dispatch code was verified (two-step flow).
    /// Step 1 verified the code (delivery → DispatchConfirmed); this endpoint moves the
    /// delivery to InTransit and notifies the buyer. Only visible to the seller once the
    /// delivery is in DispatchConfirmed.
    /// POST /api/v1/delivery/{transactionId}/confirm-dispatch
    /// </summary>
    [HttpPost("{transactionId:guid}/confirm-dispatch")]
    [ProducesResponseType(typeof(DeliveryRecordDetailResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> ConfirmDispatch(Guid transactionId)
    {
        var userId = GetUserId();
        var command = new ConfirmDispatchCommand(transactionId, userId);
        var result = await _deliveryService.ConfirmDispatchAsync(command);
        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        return Ok(result.Value);
    }

    /// <summary>
    /// Buyer verifies the rider-announced delivery code WITHOUT completing the delivery
    /// (two-step flow). A correct code moves the delivery to DeliveryConfirmed and reveals
    /// the "Package Received" button; the escrow is only released when the buyer then taps
    /// confirm-delivery. Accepts both the rider-announced code and the legacy PIN.
    /// POST /api/v1/delivery/{transactionId}/verify-delivery-code
    /// </summary>
    [HttpPost("{transactionId:guid}/verify-delivery-code")]
    [ProducesResponseType(typeof(DtmfVerificationResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> VerifyDeliveryCode(Guid transactionId, [FromBody] VerifyDeliveryCodeRequest request)
    {
        var userId = GetUserId();
        var command = new VerifyDeliveryCodeCommand(transactionId, userId, request.Code);
        var result = await _deliveryService.VerifyDeliveryCodeAsync(command);
        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        return Ok(result.Value);
    }

    // ── Legacy PIN Flow ────────────────────────────────────────────

    /// <summary>
    /// Buyer confirms delivery by entering the legacy 6-digit PIN provided by the rider.
    /// Kept for backward compatibility with the app-typed PIN flow.
    /// </summary>
    [HttpPost("{transactionId:guid}/confirm-delivery")]
    [ProducesResponseType(typeof(DeliveryRecordDetailResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> ConfirmDelivery(Guid transactionId, [FromBody] ConfirmDeliveryPinRequest request)
    {
        var userId = GetUserId();
        var command = new ConfirmDeliveryByPinCommand(transactionId, userId, request.Pin);
        var result = await _deliveryService.ConfirmDeliveryByPinAsync(command);
        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        return Ok(result.Value);
    }

    // ── Still Waiting ──────────────────────────────────────────────

    /// <summary>
    /// Buyer pings "still waiting" — extends the overdue timer without changing status.
    /// </summary>
    [HttpPost("{transactionId:guid}/still-waiting")]
    [ProducesResponseType(typeof(DeliveryRecordDetailResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> PingStillWaiting(Guid transactionId)
    {
        var userId = GetUserId();
        var command = new PingStillWaitingCommand(transactionId, userId);
        var result = await _deliveryService.PingStillWaitingAsync(command);
        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        return Ok(result.Value);
    }

    // ── Return Flow ────────────────────────────────────────────────

    /// <summary>
    /// Buyer submits return dispatch details. Photo is mandatory for all return types.
    /// </summary>
    [HttpPost("{transactionId:guid}/submit-return")]
    [ProducesResponseType(typeof(ReturnRecordResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> SubmitReturnDispatch(Guid transactionId, [FromBody] SubmitReturnDispatchRequest request)
    {
        var userId = GetUserId();
        var command = new SubmitReturnDispatchCommand(
            transactionId, userId,
            request.RiderOrBusName, request.RiderOrBusPhone,
            request.PickupStationName,
            request.HandoffPhotoUrl, request.HandoffPhotoTakenAt,
            request.WarningDisplayed);

        var result = await _deliveryService.SubmitReturnDispatchAsync(command);
        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        return Ok(result.Value);
    }

    /// <summary>
    /// Seller confirms receipt of returned item by entering the return PIN.
    /// </summary>
    [HttpPost("{transactionId:guid}/confirm-return")]
    [ProducesResponseType(typeof(ReturnRecordResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> ConfirmReturnReceipt(Guid transactionId, [FromBody] ConfirmReturnPinRequest request)
    {
        var userId = GetUserId();
        var command = new ConfirmReturnReceiptByPinCommand(transactionId, userId, request.Pin);
        var result = await _deliveryService.ConfirmReturnReceiptByPinAsync(command);
        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        return Ok(result.Value);
    }

    /// <summary>
    /// Seller disputes the condition of the returned item — re-opens into secondary review.
    /// </summary>
    [HttpPost("{transactionId:guid}/dispute-return")]
    [ProducesResponseType(typeof(ReturnRecordResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> DisputeReturnCondition(Guid transactionId)
    {
        var userId = GetUserId();
        var command = new DisputeReturnConditionCommand(transactionId, userId);
        var result = await _deliveryService.DisputeReturnConditionAsync(command);
        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        return Ok(result.Value);
    }

    // ── Query Endpoints ────────────────────────────────────────────

    /// <summary>
    /// Returns the delivery record for a transaction (if any).
    /// </summary>
    [HttpGet("{transactionId:guid}/delivery")]
    [ProducesResponseType(typeof(DeliveryRecordDetailResult), 200)]
    [ProducesResponseType(204)]
    public async Task<IActionResult> GetDelivery(Guid transactionId)
    {
        var result = await _deliveryService.GetDeliveryByTransactionAsync(transactionId);
        if (result is null)
            return NoContent();

        return Ok(result);
    }

    /// <summary>
    /// Returns the return record for a transaction (if any).
    /// </summary>
    [HttpGet("{transactionId:guid}/return")]
    [ProducesResponseType(typeof(ReturnRecordResult), 200)]
    [ProducesResponseType(204)]
    public async Task<IActionResult> GetReturn(Guid transactionId)
    {
        var result = await _deliveryService.GetReturnByTransactionAsync(transactionId);
        if (result is null)
            return NoContent();

        return Ok(result);
    }
}



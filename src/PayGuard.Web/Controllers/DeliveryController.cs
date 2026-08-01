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
            request.InformalAcknowledged);

        var result = await _deliveryService.SubmitDispatchAsync(command);
        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        return Ok(result.Value);
    }

    /// <summary>
    /// Seller triggers an outbound IVR call to the rider for dispatch confirmation.
    /// The rider must enter the seller's 4-digit PIN on their phone keypad.
    /// Returns the call SID and seller PIN for reference.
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
    /// Buyer initiates the delivery IVR verification (simulates rider calling in).
    /// In production, this would be triggered by an inbound webhook from the telco provider.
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
    /// POST /api/delivery/mock-enter-dtmf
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
            request.HandoffPhotoUrl, request.HandoffPhotoTakenAt);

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



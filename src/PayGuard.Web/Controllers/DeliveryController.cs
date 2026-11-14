using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using PayGuard.Web.Hubs;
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
    private readonly IHubContext<TransactionHub>? _hubContext;
    private readonly EscrowService? _escrowService;

    public DeliveryController(
        DeliveryService deliveryService,
        IHubContext<TransactionHub>? hubContext = null,
        EscrowService? escrowService = null)
    {
        _deliveryService = deliveryService;
        _hubContext = hubContext;
        _escrowService = escrowService;
    }

    private async Task BroadcastTransactionUpdateAsync(Guid transactionId, Guid actorId, string eventType)
    {
        if (_hubContext is null) return;
        try
        {
            object data = new { id = transactionId };
            TransactionDetailResult? txn = null;
            if (_escrowService is not null)
            {
                var txnRes = await _escrowService.GetTransactionAsync(transactionId);
                if (txnRes.IsSuccess && txnRes.Value is not null)
                {
                    txn = txnRes.Value;
                    data = txn;
                }
            }

            var payload = new { transactionId = transactionId.ToString(), eventType, data };
            await _hubContext.Clients.Group($"transaction:{transactionId}")
                .SendAsync("TransactionUpdated", payload);
            if (txn is not null)
            {
                if (txn.BuyerId != Guid.Empty)
                    await _hubContext.Clients.Group($"user:{txn.BuyerId}")
                        .SendAsync("TransactionUpdated", payload);
                if (txn.SellerId != Guid.Empty)
                    await _hubContext.Clients.Group($"user:{txn.SellerId}")
                        .SendAsync("TransactionUpdated", payload);
            }
        }
        catch
        {
            // Non-fatal: real-time push should never block delivery state transitions
        }
    }

    // ── Dispatch Flow ──────────────────────────────────────────────

    /// <summary>
    /// Opens the seller's dispatch form and returns their own half of the 12-digit split code.
    /// </summary>
    /// <remarks>
    /// The code is minted here rather than on submit so the seller can write it on a slip and
    /// include that slip in the handoff photo (DEC-5) — a code that only exists after the photo
    /// was taken cannot appear in it. Reopening within the TTL returns the same code; reopening
    /// after it replaces the stale one and charges the reissue cap.
    ///
    /// The response carries the seller's half only. The buyer's half is minted and stored but
    /// never returned to the seller.
    /// </remarks>
    [HttpPost("{transactionId:guid}/open-dispatch-form")]
    [ProducesResponseType(typeof(DispatchFormCodeResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> OpenDispatchForm(Guid transactionId)
    {
        var command = new OpenDispatchFormCommand(transactionId, GetUserId());
        var result = await _deliveryService.OpenDispatchFormAsync(command);
        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        return Ok(result.Value);
    }

    /// <summary>
    /// Seller submits dispatch details for a funded escrow transaction.
    /// Reuses the split minted when the form was opened, minting one only if it was not.
    /// Requires a handoff photo for every dispatch type.
    /// </summary>
    [HttpPost("{transactionId:guid}/submit-dispatch")]
    [ProducesResponseType(typeof(DeliveryRecordDetailResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> SubmitDispatch(Guid transactionId, [FromBody] SubmitDispatchRequest request)
    {
        var userId = GetUserId();
        var pickupStationName = !string.IsNullOrWhiteSpace(request.FormalCourierDropOffLocation)
            ? request.FormalCourierDropOffLocation
            : request.PickupStationName;

        var command = new SubmitDispatchCommand(
            transactionId, userId, request.DispatchType,
            request.RiderOrBusName ?? string.Empty,
            request.RiderOrBusPhone ?? string.Empty,
            pickupStationName,
            request.PickupStationAddress,
            request.FormalCourierName,
            request.FormalCourierTrackingCode,
            request.HandoffPhotoUrl,
            request.HandoffPhotoTakenAt,
            request.InformalAcknowledged,
            request.WarningDisplayed,
            request.FormalCourierDeliveryType);

        var result = await _deliveryService.SubmitDispatchAsync(command);
        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        if (string.Equals(request.DispatchType, "FormalCourier", StringComparison.OrdinalIgnoreCase))
            await BroadcastTransactionUpdateAsync(transactionId, userId, "dispatched");

        return Ok(result.Value);
    }

    /// <summary>
    /// Seller verifies the 6-digit informal dispatch code read out by the rider/driver
    /// and marks the item Dispatched (InTransit / InProgress) for both seller and buyer.
    /// POST /api/v1/delivery/{transactionId}/verify-dispatch-code
    /// </summary>
    [HttpPost("{transactionId:guid}/verify-dispatch-code")]
    [ProducesResponseType(typeof(DtmfVerificationResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> VerifyDispatchCode(Guid transactionId, [FromBody] VerifyDispatchCodeRequest request)
    {
        var userId = GetUserId();
        var command = new VerifySellerDispatchCodeCommand(transactionId, userId, request.Code);
        var result = await _deliveryService.VerifySellerDispatchCodeAsync(command);
        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        if (result.Value!.IsMatch)
            await BroadcastTransactionUpdateAsync(transactionId, userId, "dispatched");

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
    /// Buyer acknowledges the rider has arrived ("Rider is Here"). Arms the delivery leg so the
    /// rider can dial the handoff number. Places **no** call.
    /// </summary>
    /// <remarks>
    /// The delivery leg is inbound (rider to system, DEC-6) so the caller ID can be bound to the
    /// declared rider number as proof of possession at handoff. An outbound call proved only
    /// reachability, and announced the buyer's half to whoever answered the rider's phone.
    /// <para>
    /// This does not itself complete the handoff: the buyer's code entry stays locked until an
    /// ANI-matched inbound call arrives (see <c>HandleInboundRiderCallAsync</c>). Otherwise a buyer
    /// could confirm their own delivery with no rider present, and the possession proof would be
    /// decorative.
    /// </para>
    /// <para>POST /api/v1/delivery/{transactionId}/rider-is-here</para>
    /// </remarks>
    [HttpPost("{transactionId:guid}/rider-is-here")]
    [ProducesResponseType(typeof(DeliveryIvrInitResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> RiderIsHere(Guid transactionId)
    {
        var userId = GetUserId();
        var command = new TriggerRiderArrivalCallCommand(transactionId, userId);
        var result = await _deliveryService.TriggerRiderArrivalCallAsync(command);
        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        await BroadcastTransactionUpdateAsync(transactionId, userId, "rider_arrived");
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

        await BroadcastTransactionUpdateAsync(transactionId, userId, "dispatched");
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
        var command = new VerifyDeliveryCodeCommand(transactionId, userId, request.Code, CompleteDeliveryOnMatch: true);
        var result = await _deliveryService.VerifyDeliveryCodeAsync(command);
        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        if (result.Value!.IsMatch)
            await BroadcastTransactionUpdateAsync(transactionId, userId, "delivered");

        return Ok(result.Value);
    }

    // ── Legacy PIN Flow ────────────────────────────────────────────

    /// <summary>
    /// Buyer confirms delivery by entering the legacy 6-digit PIN provided by the rider.
    /// Kept for backward compatibility with the app-typed PIN flow.
    ///
    /// HARD GATE (DD-T10): this endpoint is the legacy one-shot path that verifies the code
    /// AND completes delivery in a single request. The modern two-step flow uses:
    /// 1. POST /verify-delivery-code (verifies only, moves to DeliveryConfirmed)
    /// 2. POST /confirm-delivery with empty pin (completes without a PIN)
    ///
    /// Any caller passing a non-empty pin is using the legacy one-shot path, which is
    /// explicitly disallowed to enforce the security invariant that verification and
    /// completion are separate, user-initiated steps. Returns 400 with a directive.
    /// </summary>
    [HttpPost("{transactionId:guid}/confirm-delivery")]
    [ProducesResponseType(typeof(DeliveryRecordDetailResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> ConfirmDelivery(Guid transactionId, [FromBody] ConfirmDeliveryPinRequest? request = null)
    {
        // Hard-gate the legacy one-shot path: non-empty pin means the caller is trying to
        // verify AND complete in one request. Reject and direct to the two-step flow.
        if (!string.IsNullOrWhiteSpace(request?.Pin))
        {
            return BadRequest(new ErrorResponse(
                "The one-shot confirm-delivery with a PIN is deprecated. Use the two-step flow: " +
                "POST /verify-delivery-code to verify, then POST /confirm-delivery with an empty pin to complete.",
                400));
        }

        var userId = GetUserId();
        var command = new ConfirmDeliveryByPinCommand(transactionId, userId, string.Empty);
        var result = await _deliveryService.ConfirmDeliveryByPinAsync(command);
        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        await BroadcastTransactionUpdateAsync(transactionId, userId, "delivered");
        return Ok(result.Value);
    }

    /// <summary>
    /// Buyer records explicit inspection notice agreement and/or uploads before-opening and after-opening
    /// package photos within the inspection countdown grace period.
    /// POST /api/v1/delivery/{transactionId}/inspection-photos
    /// </summary>
    [HttpPost("{transactionId:guid}/inspection-photos")]
    [ProducesResponseType(typeof(DeliveryRecordDetailResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> SubmitInspectionPhotos(Guid transactionId, [FromBody] SubmitInspectionPhotosRequest request)
    {
        var userId = GetUserId();
        var command = new SubmitInspectionPhotosCommand(
            transactionId,
            userId,
            request.BeforeOpeningPhotoUrl,
            request.AfterOpeningPhotoUrl,
            request.Agreed);

        var result = await _deliveryService.SubmitInspectionPhotosAsync(command);
        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        await BroadcastTransactionUpdateAsync(transactionId, userId, "inspection_photos_updated");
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

    /// <summary>
    /// Logs that the anti-phishing warning was displayed to the user on the PIN verification screen.
    /// Fire-and-forget audit evidence per Dispatch Architecture §5.4.
    /// POST /api/v1/delivery/{transactionId}/log-warning-displayed
    /// </summary>
    [HttpPost("{transactionId:guid}/log-warning-displayed")]
    [ProducesResponseType(typeof(DeliveryRecordDetailResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> LogWarningDisplayed(Guid transactionId, [FromBody] LogWarningDisplayedRequest request)
    {
        var userId = GetUserId();
        var command = new LogWarningDisplayedCommand(transactionId, userId, request.WarningType);
        var result = await _deliveryService.LogWarningDisplayedAsync(command);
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
    /// Returns the delivery record for a transaction (if any), scoped to the calling party:
    /// a seller receives only the seller half of the split code, a buyer only the buyer half.
    /// </summary>
    /// <remarks>
    /// The party is resolved server-side from the transaction, not read from anything the client
    /// sends, so a client cannot obtain the other party's half by claiming a role. A caller who
    /// is neither party gets 204 — the same response as "no delivery record" — which is
    /// intentional and documented on the service method.
    /// </remarks>
    [HttpGet("{transactionId:guid}/delivery")]
    [ProducesResponseType(typeof(DeliveryRecordDetailResult), 200)]
    [ProducesResponseType(204)]
    public async Task<IActionResult> GetDelivery(Guid transactionId)
    {
        var result = await _deliveryService.GetDeliveryForCallerAsync(transactionId, GetUserId());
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



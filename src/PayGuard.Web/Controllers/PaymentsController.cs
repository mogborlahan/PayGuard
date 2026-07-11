using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PayGuard.Escrow.Application;
using PayGuard.Escrow.Infrastructure;
using PayGuard.Payments.Application;
using PayGuard.Payments.Infrastructure;
using PayGuard.Shared.Extensions;
using PayGuard.Wallet.Application;
using PayGuard.Wallet.Infrastructure;
using PayGuard.Shared.DTOs;
using PayGuard.Web.DTOs;
using PayGuard.Web.Middleware;

namespace PayGuard.Web.Controllers;

/// <summary>
/// Handles payment processing via the Paystack gateway: initialize payments,
/// verify transactions, and retrieve payment records.
/// </summary>
[ApiController]
[Route("api/[controller]")]
[Authorize]
[EnableRateLimiting("Global")]
public class PaymentsController : BaseController
{
    private readonly PaymentService _paymentService;
    private readonly EscrowService _escrowService;
    private readonly WalletService _walletService;

    public PaymentsController(
        PaymentService paymentService,
        EscrowService escrowService,
        WalletService walletService)
    {
        _paymentService = paymentService;
        _escrowService = escrowService;
        _walletService = walletService;
    }

    [HttpPost("initialize")]
    [ProducesResponseType(typeof(PaymentResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    [ProducesResponseType(typeof(ErrorResponse), 404)]
    public async Task<IActionResult> Initialize([FromBody] InitializePaymentRequest request)
    {
        var userId = GetUserId();
        var transaction = await _escrowService.GetTransactionAsync(request.TransactionId);
        if (transaction.IsFailure)
            return NotFound(new ErrorResponse(transaction.Error!, 404));

        if (transaction.Value!.BuyerId != userId)
            return Forbid();

        if (transaction.Value.Amount != request.Amount || !string.Equals(transaction.Value.Currency, request.Currency, StringComparison.OrdinalIgnoreCase))
            return BadRequest(new ErrorResponse("Payment amount or currency does not match transaction", 400));

        var command = new InitializePaymentCommand(
            request.TransactionId, userId, request.Amount, request.Currency, request.Email, request.CallbackUrl);

        var result = await _paymentService.InitializePaymentAsync(command);

        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        return Ok(result.Value);
    }

    [HttpPost("verify")]
    [ProducesResponseType(typeof(PaymentResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> Verify([FromBody] VerifyPaymentRequest request)
    {
        var userId = GetUserId();
        var result = await _paymentService.VerifyPaymentAsync(new VerifyPaymentCommand(request.Reference, userId));

        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        var payment = result.Value!;

        if (payment.Status == "Success")
        {
            var fundCmd = new FundTransactionCommand(payment.TransactionId, payment.UserId);
            var fundResult = await _escrowService.FundTransactionAsync(fundCmd);

            if (fundResult.IsFailure)
                return Ok(new { payment, warning = $"Escrow funding failed: {fundResult.Error}" });
        }

        return Ok(payment);
    }

    [HttpGet("{transactionId:guid}")]
    [ProducesResponseType(typeof(PaymentResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 404)]
    [ProducesResponseType(typeof(ErrorResponse), 403)]
    public async Task<IActionResult> GetByTransaction(Guid transactionId)
    {
        var userId = GetUserId();
        var result = await _paymentService.GetPaymentByTransactionAsync(transactionId);

        if (result.IsFailure)
            return NotFound(new ErrorResponse(result.Error!, 404));

        if (result.Value!.UserId != userId)
            return Forbid();

        return Ok(result.Value);
    }

    [HttpGet("{transactionId:guid}/receipt")]
    [ProducesResponseType(typeof(PaymentReceiptResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    [ProducesResponseType(typeof(ErrorResponse), 404)]
    [ProducesResponseType(typeof(ErrorResponse), 403)]
    public async Task<IActionResult> GetReceipt(Guid transactionId)
    {
        var userId = GetUserId();

        var paymentResult = await _paymentService.GetPaymentByTransactionAsync(transactionId);
        if (paymentResult.IsFailure)
            return NotFound(new ErrorResponse(paymentResult.Error!, 404));

        if (paymentResult.Value!.UserId != userId)
            return Forbid();

        var receipt = await _paymentService.GenerateReceiptAsync(transactionId);
        if (receipt.IsFailure)
            return BadRequest(new ErrorResponse(receipt.Error!, 400));

        return Ok(receipt.Value);
    }

    // ── Virtual Accounts ────────────────────────────────────────────────

    /// <summary>
    /// Assigns a Paystack dedicated virtual account to the authenticated user
    /// so they can receive direct bank transfers to fund escrow transactions.
    /// If the user already has an active virtual account, returns the existing one.
    /// </summary>
    [HttpPost("virtual-account/assign")]
    [RequireScope("virtual-account:assign")]
    [ProducesResponseType(typeof(VirtualAccountResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> AssignVirtualAccount([FromBody] AssignVirtualAccountRequest request)
    {
        var userId = GetUserId();
        var command = new AssignVirtualAccountCommand(
            userId, request.Email, request.FirstName, request.LastName, request.Phone);

        var result = await _paymentService.AssignVirtualAccountAsync(command);

        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        return Ok(result.Value);
    }

    /// <summary>
    /// Returns the authenticated user's currently active virtual account details,
    /// including bank name, account number, and account name.
    /// </summary>
    [HttpGet("virtual-account")]
    [ProducesResponseType(typeof(VirtualAccountResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 404)]
    public async Task<IActionResult> GetVirtualAccount()
    {
        var userId = GetUserId();
        var result = await _paymentService.GetVirtualAccountAsync(userId);

        if (result.IsFailure)
            return NotFound(new ErrorResponse(result.Error!, 404));

        return Ok(result.Value);
    }

    /// <summary>
    /// Deactivates the authenticated user's current virtual account.
    /// The user can request a new assignment if needed.
    /// This is a high-risk operation and requires step-up verification.
    /// </summary>
    [HttpPost("virtual-account/deactivate")]
    [RequireScope("virtual-account:manage")]
    [RequireStepUp]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> DeactivateVirtualAccount()
    {
        var userId = GetUserId();
        var result = await _paymentService.DeactivateVirtualAccountAsync(userId);

        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        return Ok(new { message = "Virtual account deactivated successfully" });
    }
}


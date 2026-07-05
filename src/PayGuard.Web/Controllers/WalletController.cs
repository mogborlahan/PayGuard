using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PayGuard.Shared.Extensions;
using PayGuard.Wallet.Application;
using PayGuard.Shared.Constants;
using PayGuard.Web.DTOs;
using PayGuard.Web.Middleware;

namespace PayGuard.Web.Controllers;

/// <summary>
/// Manages user wallets: balance queries, transaction history, and transfers between users.
/// </summary>
[ApiController]
[Route("api/[controller]")]
[Authorize]
[EnableRateLimiting("Global")]
public class WalletController : BaseController
{
    private readonly IWalletService _walletService;

    public WalletController(IWalletService walletService)
    {
        _walletService = walletService;
    }

    [HttpGet("balance")]
    public async Task<IActionResult> GetBalance()
    {
        var userId = GetUserId();
        var result = await _walletService.GetWalletAsync(userId);

        if (result.IsFailure)
            return NotFound(new ErrorResponse(result.Error!, 404));

        return Ok(result.Value);
    }

    [HttpGet("transactions")]
    public async Task<IActionResult> GetTransactions([FromQuery] int page = 1, [FromQuery] int pageSize = 20)
    {
        var userId = GetUserId();
        var result = await _walletService.GetTransactionsAsync(userId, page, pageSize);

        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        return Ok(result.Value ?? []);
    }

    [HttpPost("transfer")]
    [RequireScope(Scopes.WalletTransfer)]
    [RequireStepUp]
    public async Task<IActionResult> Transfer([FromBody] TransferRequest request)
    {
        var userId = GetUserId();
        var command = new TransferCommand(userId, request.ToUserId, request.Amount, request.Currency, request.Description);
        var result = await _walletService.TransferAsync(command);

        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        return Ok(result.Value);
    }

    [HttpPost("withdraw")]
    [RequireScope(Scopes.WalletWithdraw)]
    [RequireStepUp]
    public async Task<IActionResult> Withdraw([FromBody] WithdrawRequest request)
    {
        var userId = GetUserId();
        var command = new WithdrawCommand(userId, request.Amount, request.Currency, request.Description);
        var result = await _walletService.WithdrawAsync(command);

        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        return Ok(result.Value);
    }
}


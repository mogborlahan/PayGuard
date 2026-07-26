using Microsoft.Extensions.Logging;
using PayGuard.Payments.Application;
using PayGuard.Shared.Abstractions;
using PayGuard.Shared.Extensions;

namespace PayGuard.Payments.Infrastructure;

/// <summary>
/// Implements ISettlementService by delegating to TransferService.
/// Acts as an adapter to decouple the Escrow module from the Payments module.
/// </summary>
public class SettlementService : ISettlementService
{
    private readonly TransferService _transferService;
    private readonly ILogger<SettlementService> _logger;

    public SettlementService(TransferService transferService, ILogger<SettlementService> logger)
    {
        _transferService = transferService;
        _logger = logger;
    }

    public async Task<Result<SettlementResult>> InitiatePayoutAsync(
        Guid userId,
        decimal amountKobo,
        string currency,
        string transactionReference)
    {
        var result = await _transferService.InitiatePayoutAsync(userId, amountKobo, currency, transactionReference);
        if (result.IsFailure)
        {
            _logger.LogWarning(
                "Settlement initiation failed for user {UserId}, txn {TxnRef}: {Reason}",
                userId, transactionReference, result.Error);
            return Result.Failure<SettlementResult>(result.Error!);
        }

        var transfer = result.Value!;
        return Result.Success(new SettlementResult(
            transfer.TransferReference,
            transfer.Status,
            transfer.Amount,
            transfer.Currency,
            transfer.BankName,
            transfer.AccountNumber));
    }

    public async Task<Result<SettlementResult>> VerifyTransferAsync(string transferReference)
    {
        var result = await _transferService.VerifyTransferAsync(transferReference);
        if (result.IsFailure)
            return Result.Failure<SettlementResult>(result.Error!);

        var transfer = result.Value!;
        return Result.Success(new SettlementResult(
            transfer.TransferReference,
            transfer.Status,
            transfer.Amount,
            transfer.Currency,
            transfer.BankName,
            transfer.AccountNumber));
    }
}

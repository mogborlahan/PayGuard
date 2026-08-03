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
    private readonly IPaymentLinkRepository _paymentLinkRepository;
    private readonly AdapterConfigurationProvider _configProvider;
    private readonly ILogger<SettlementService> _logger;

    // Config registry key for the seller platform fee (basis points). 100 bps = 1%.
    private const string SellerFeeBpsKey = "SELLER_FEE_BPS";
    private const int DefaultSellerFeeBps = 100;

    public SettlementService(
        TransferService transferService,
        IPaymentLinkRepository paymentLinkRepository,
        AdapterConfigurationProvider configProvider,
        ILogger<SettlementService> logger)
    {
        _transferService = transferService;
        _paymentLinkRepository = paymentLinkRepository;
        _configProvider = configProvider;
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

    /// <summary>
    /// Seller payout on escrow release with the config-driven seller platform fee deducted.
    /// Resolves the fee rate from the linked payment link's snapshotted SellerFeeBps
    /// (so the actual payout matches the SellerPayout quoted at link creation), falling
    /// back to the live SELLER_FEE_BPS config registry rate (100 bps default) for
    /// transactions without a payment link.
    /// </summary>
    public async Task<Result<SettlementResult>> InitiateSellerPayoutAsync(
        Guid sellerId,
        Guid transactionId,
        decimal grossAmountKobo,
        string currency,
        string transactionReference)
    {
        var sellerFeeBps = await ResolveSellerFeeBpsAsync(transactionId);
        var feeKobo = (long)(grossAmountKobo * (sellerFeeBps / 10000m));
        var netKobo = grossAmountKobo - feeKobo;

        _logger.LogInformation(
            "Seller payout for txn {TxnRef}: gross {Gross} kobo, fee {FeeBps} bps = {Fee} kobo, net {Net} kobo",
            transactionReference, grossAmountKobo, sellerFeeBps, feeKobo, netKobo);

        var result = await _transferService.InitiatePayoutAsync(
            sellerId, netKobo, currency, transactionReference);
        if (result.IsFailure)
        {
            _logger.LogWarning(
                "Seller settlement initiation failed for user {UserId}, txn {TxnRef}: {Reason}",
                sellerId, transactionReference, result.Error);
            return Result.Failure<SettlementResult>(result.Error!);
        }

        var transfer = result.Value!;
        return Result.Success(new SettlementResult(
            transfer.TransferReference,
            transfer.Status,
            transfer.Amount,
            transfer.Currency,
            transfer.BankName,
            transfer.AccountNumber,
            FeeKobo: feeKobo,
            SellerFeeBps: sellerFeeBps));
    }

    /// <summary>
    /// Resolves the seller platform fee rate (bps) for a transaction:
    /// prefers the rate snapshotted on the linked payment link at creation, falling
    /// back to the live SELLER_FEE_BPS config registry key (100 bps default).
    /// </summary>
    private async Task<int> ResolveSellerFeeBpsAsync(Guid transactionId)
    {
        try
        {
            var link = await _paymentLinkRepository.GetByTransactionIdAsync(transactionId);
            if (link is not null)
                return link.SellerFeeBps;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex,
                "Failed to resolve payment link fee for txn {TxnId}, falling back to config registry", transactionId);
        }

        // Clamp to 0–10000 bps (fail-closed, mirroring PaymentLinkService.GetFeeRatesAsync)
        // so an out-of-range registry value can never produce a negative payout.
        return Math.Clamp(await _configProvider.GetIntAsync(SellerFeeBpsKey, DefaultSellerFeeBps), 0, 10000);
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

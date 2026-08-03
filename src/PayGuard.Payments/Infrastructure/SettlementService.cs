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
    /// Seller payout on escrow release with the config-driven platform fees deducted.
    /// Resolves the fee rates from the linked payment link's snapshotted
    /// SellerFeeBps/BuyerFeeBps (so the actual payout matches the SellerPayout quoted
    /// at link creation), falling back to the live SELLER_FEE_BPS config registry rate
    /// (100 bps default) for transactions without a payment link.
    /// When a payment link is linked, the fee is charged on the escrow amount ONLY —
    /// the delivery fee is exempt and passes through 100% to the seller — and the
    /// snapshotted buyer fee is collected alongside, so the platform's total fee
    /// = buyer fee + seller fee and the seller net equals the quoted SellerPayout.
    /// </summary>
    public async Task<Result<SettlementResult>> InitiateSellerPayoutAsync(
        Guid sellerId,
        Guid transactionId,
        decimal grossAmountKobo,
        string currency,
        string transactionReference)
    {
        var (sellerFeeBps, buyerFeeBps, feeBaseKobo) = await ResolveFeeAsync(transactionId, grossAmountKobo);

        // Fees are charged on the escrow portion only (delivery fee is exempt).
        var sellerFeeKobo = (long)(feeBaseKobo * (sellerFeeBps / 10000m));
        var buyerFeeKobo = (long)(feeBaseKobo * (buyerFeeBps / 10000m));
        var totalFeeKobo = sellerFeeKobo + buyerFeeKobo;

        // Defense-in-depth: never pay out a negative net (e.g. split payout edge case
        // where the remaining primary share is smaller than the escrow fee base).
        var netKobo = Math.Max(grossAmountKobo - totalFeeKobo, 0);

        _logger.LogInformation(
            "Seller payout for txn {TxnRef}: gross {Gross} kobo, seller fee {SellerBps} bps = {SellerFee} kobo, buyer fee {BuyerBps} bps = {BuyerFee} kobo, total fee {TotalFee} kobo, net {Net} kobo",
            transactionReference, grossAmountKobo, sellerFeeBps, sellerFeeKobo, buyerFeeBps, buyerFeeKobo, totalFeeKobo, netKobo);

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
            FeeKobo: totalFeeKobo,
            SellerFeeBps: sellerFeeBps,
            BuyerFeeKobo: buyerFeeKobo,
            BuyerFeeBps: buyerFeeBps));
    }

    /// <summary>
    /// Resolves the platform fee rates (bps) and the fee base (kobo) for a transaction:
    /// prefers the rates snapshotted on the linked payment link at creation, falling
    /// back to the live SELLER_FEE_BPS config registry key (100 bps default) charged
    /// on the full gross. When a link is linked, the fee base is the escrow amount
    /// only — the delivery fee is exempt and passes through 100% to the seller.
    /// </summary>
    private async Task<(int SellerFeeBps, int BuyerFeeBps, long FeeBaseKobo)> ResolveFeeAsync(
        Guid transactionId, decimal grossAmountKobo)
    {
        try
        {
            var link = await _paymentLinkRepository.GetByTransactionIdAsync(transactionId);
            if (link is not null)
                return (link.SellerFeeBps, link.BuyerFeeBps, (long)(link.EscrowAmount * 100m));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex,
                "Failed to resolve payment link fee for txn {TxnId}, falling back to config registry", transactionId);
        }

        // Clamp to 0–10000 bps (fail-closed, mirroring PaymentLinkService.GetFeeRatesAsync)
        // so an out-of-range registry value can never produce a negative payout.
        var sellerBps = Math.Clamp(await _configProvider.GetIntAsync(SellerFeeBpsKey, DefaultSellerFeeBps), 0, 10000);
        return (sellerBps, 0, (long)grossAmountKobo);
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

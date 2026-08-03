using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using PayGuard.Payments.Application;
using PayGuard.Payments.Domain;
using PayGuard.Shared.Abstractions;
using PayGuard.Shared.Extensions;

namespace PayGuard.Payments.Infrastructure;

/// <summary>
/// Orchestrates payout operations for escrow settlements using the provider abstraction (§6.2).
/// Routes through <see cref="ProviderRegistry"/> to select the active payment provider
/// (Paystack by default, failover configurable via SuperAdmin).
/// Keeps direct <see cref="IPaystackClient"/> reference only for DVA operations
/// (Dedicated Virtual Accounts) which are Paystack-specific.
/// </summary>
public class TransferService
{
    private readonly IPaystackClient _paystackClient;
    private readonly IPaymentRepository _repository;
    private readonly ILogger<TransferService> _logger;
    private readonly IConfiguration _configuration;
    private readonly ProviderRegistry _providerRegistry;
    private static readonly TimeSpan TransferTimeout = TimeSpan.FromSeconds(30);

    private const string TransferSource = "balance";
    private const string RecipientType = "nuban";

    public TransferService(
        IPaystackClient paystackClient,
        IPaymentRepository repository,
        ILogger<TransferService> logger,
        IConfiguration configuration,
        ProviderRegistry providerRegistry)
    {
        _paystackClient = paystackClient;
        _repository = repository;
        _logger = logger;
        _configuration = configuration;
        _providerRegistry = providerRegistry;
    }

    /// <summary>
    /// Resolves a bank account number via the active provider's Resolve Account API
    /// and creates a Transfer Recipient if the account is valid.
    /// Returns the created/updated PayoutAccount with the recipient code.
    /// </summary>
    public async Task<Result<PayoutAccount>> CreatePayoutAccountAsync(
        Guid userId,
        string bankCode,
        string bankName,
        string accountNumber,
        string accountName,
        string currency = "NGN")
    {
        // 1. Resolve account number via the active provider
        var provider = _providerRegistry.GetActiveProvider();
        var resolveResult = await provider.ResolveAccountAsync(accountNumber, bankCode);
        if (!resolveResult.Success)
        {
            _logger.LogWarning(
                "Account resolution failed for {AccountNumber} at bank {BankCode}: {Message}",
                accountNumber, bankCode, resolveResult.ErrorMessage ?? "API unavailable");
            return Result.Failure<PayoutAccount>(
                resolveResult.ErrorMessage ?? "Could not resolve account number. Verify the account details.");
        }

        // 2. Verify the account name matches (optional but recommended cross-check)
        var resolvedName = resolveResult.AccountName?.Trim().ToUpperInvariant() ?? "";
        var providedName = accountName.Trim().ToUpperInvariant();
        if (!resolvedName.Contains(providedName) && !providedName.Contains(resolvedName))
        {
            _logger.LogWarning(
                "Account name mismatch for {AccountNumber}: resolved='{ResolvedName}', provided='{ProvidedName}'",
                accountNumber, resolvedName, providedName);
            // Spec says name cross-match thresholds are configurable (open question).
            // For now, we accept the provider-resolved name to prevent human error.
            accountName = resolveResult.AccountName ?? accountName;
        }

        // 3. Check if user already has an active payout account
        var existing = await _repository.GetActivePayoutAccountByUserIdAsync(userId);
        if (existing is not null && existing.AccountNumber == accountNumber && existing.BankCode == bankCode)
        {
            // Already exists and matches — reuse it
            return Result.Success(existing);
        }

        // Deactivate any existing payout accounts
        if (existing is not null)
        {
            existing.Deactivate();
            await _repository.UpdatePayoutAccountAsync(existing);
        }

        // 4. Create a new PayoutAccount entity
        var payoutAccount = new PayoutAccount(userId, bankName, bankCode, accountNumber, accountName);

        // 5. Create Transfer Recipient via the active provider
        var recipientResult = await provider.CreateTransferRecipientAsync(
            accountName, accountNumber, bankCode, currency);

        if (!recipientResult.Success)
        {
            _logger.LogWarning(
                "Transfer recipient creation failed for {AccountNumber}: {Message}",
                accountNumber, recipientResult.ErrorMessage ?? "API unavailable");
            return Result.Failure<PayoutAccount>(
                recipientResult.ErrorMessage ?? "Could not create transfer recipient. Payment gateway unavailable.");
        }

        // 6. Set the recipient code and save
        if (recipientResult.RecipientCode is not null)
            payoutAccount.SetRecipientCode(recipientResult.RecipientCode);
        await _repository.AddPayoutAccountAsync(payoutAccount);

        _logger.LogInformation(
            "Payout account created for user {UserId}: {Bank} - {AccountNumber} (recipient: {RecipientCode})",
            userId, bankName, accountNumber, payoutAccount.RecipientCode);

        return Result.Success(payoutAccount);
    }

    /// <summary>
    /// Initiates a payout transfer to the user's active payout account via the active provider.
    /// Returns the transfer reference and status.
    /// </summary>
    public virtual async Task<Result<TransferResult>> InitiatePayoutAsync(
        Guid userId,
        decimal amountKobo,
        string currency,
        string transactionReference)
    {
        // 1. Get the user's active payout account
        var payoutAccount = await _repository.GetActivePayoutAccountByUserIdAsync(userId);
        if (payoutAccount is null || payoutAccount.RecipientCode is null)
        {
            return Result.Failure<TransferResult>(
                "No active payout account found. The recipient needs to add a bank account first.");
        }

        if (!payoutAccount.IsActive)
        {
            return Result.Failure<TransferResult>("Payout account is not active.");
        }

        // 2. Generate a unique reference for idempotency
        var transferRef = $"PO-{transactionReference[..Math.Min(transactionReference.Length, 10)]}-{Guid.NewGuid():N}"[..20];

        // 3. Initiate the transfer via the active provider
        var provider = _providerRegistry.GetActiveProvider();
        var transferRequest = new TransferRequest(
            Source: TransferSource,
            AmountKobo: (long)amountKobo,
            Recipient: payoutAccount.RecipientCode,
            Reference: transferRef,
            Reason: $"Payout for transaction {transactionReference}");

        var transferResult = await provider.InitiateTransferAsync(transferRequest);
        if (!transferResult.Success)
        {
            _logger.LogWarning(
                "Transfer initiation failed for user {UserId}, ref {TransferRef}: {Message}",
                userId, transferRef, transferResult.ErrorMessage ?? "API unavailable");
            return Result.Failure<TransferResult>(
                transferResult.ErrorMessage ?? "Payout initiation failed. Payment gateway unavailable.");
        }

        _logger.LogInformation(
            "Transfer initiated: Ref={TransferRef}, Amount={Amount}, Status={Status}",
            transferResult.TransferReference, transferResult.Amount, transferResult.Status);

        return Result.Success(new TransferResult(
            transferResult.TransferReference ?? transferRef,
            transferResult.Status ?? "pending",
            transferResult.Amount ?? amountKobo.ToString(),
            transferResult.Currency ?? currency,
            payoutAccount.RecipientCode,
            payoutAccount.BankName,
            payoutAccount.AccountNumber));
    }

    /// <summary>
    /// Verifies the status of a transfer by its provider reference.
    /// </summary>
    public virtual async Task<Result<TransferResult>> VerifyTransferAsync(string transferReference)
    {
        var provider = _providerRegistry.GetActiveProvider();
        var result = await provider.VerifyTransferAsync(transferReference);

        if (!result.Success)
            return Result.Failure<TransferResult>(
                result.ErrorMessage ?? "Transfer verification failed");

        return Result.Success(new TransferResult(
            result.TransferReference ?? transferReference,
            result.Status ?? "unknown",
            result.Amount ?? "0",
            result.Currency ?? "NGN",
            null, null, null)); // Bank details not returned by verify endpoint
    }
}

/// <summary>
/// Result of a payout transfer operation.
/// </summary>
public record TransferResult(
    string TransferReference,
    string Status,
    string Amount,
    string Currency,
    string? RecipientCode,
    string? BankName,
    string? AccountNumber);

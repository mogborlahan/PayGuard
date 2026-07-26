using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using PayGuard.Payments.Application;
using PayGuard.Payments.Domain;
using PayGuard.Shared.Abstractions;
using PayGuard.Shared.Extensions;
using StackExchange.Redis;

namespace PayGuard.Payments.Infrastructure;

public class PaymentService
{
    private readonly IPaymentRepository _repository;
    private readonly IPaystackClient _paystackClient;
    private readonly ProviderRegistry _providerRegistry;
    private readonly IDistributedLockService _lockService;
    private readonly IConnectionMultiplexer _redis;
    private readonly IConfiguration _configuration;
    private readonly ILogger<PaymentService> _logger;
    private readonly PaymentLinkService _paymentLinkService;

    public PaymentService(
        IPaymentRepository repository,
        IPaystackClient paystackClient,
        ProviderRegistry providerRegistry,
        IDistributedLockService lockService,
        IConnectionMultiplexer redis,
        IConfiguration configuration,
        ILogger<PaymentService> logger,
        PaymentLinkService? paymentLinkService = null)
    {
        _repository = repository;
        _paystackClient = paystackClient;
        _providerRegistry = providerRegistry;
        _lockService = lockService;
        _redis = redis;
        _configuration = configuration;
        _logger = logger;
        _paymentLinkService = paymentLinkService!;
    }

    private static string LockKeyForTransaction(Guid transactionId) => $"payment:txn:{transactionId:N}";
    // Longer timeout because VerifyPayment includes an external HTTP call to Paystack
    private static readonly TimeSpan LockTimeout = TimeSpan.FromSeconds(30);

    public async Task<Result<PaymentResult>> InitializePaymentAsync(InitializePaymentCommand command)
    {
        await using var handle = await _lockService.AcquireLockAsync(LockKeyForTransaction(command.TransactionId), LockTimeout);
        if (handle is null)
            return Result.Failure<PaymentResult>("Unable to initialize payment right now due to high concurrency. Please try again.");

        var existing = await _repository.GetByTransactionAsync(command.TransactionId);
        if (existing is not null && existing.Status == PaymentStatus.Success)
            return Result.Failure<PaymentResult>("Transaction is already paid");

        var payment = new Payment(
            command.TransactionId, command.UserId, command.Amount, command.Currency, command.Email);

        await _repository.AddAsync(payment);

        var provider = _providerRegistry.GetActiveProvider();
        var paystackRef = $"PG-{payment.Id:N}"[..20];
        var result = await provider.InitializePaymentAsync(new PaymentRequest(
            command.Amount, command.Email, paystackRef, command.CallbackUrl));

        if (!result.Success)
        {
            payment.MarkFailed(result.ErrorMessage ?? "Payment initialization failed");
            await _repository.UpdateAsync(payment);
            return Result.Failure<PaymentResult>(result.ErrorMessage ?? "Payment gateway unavailable");
        }

        payment.Initialize(
            result.ProviderReference ?? paystackRef,
            result.AccessCode ?? string.Empty,
            result.AuthorizationUrl ?? string.Empty);

        await _repository.UpdateAsync(payment);

        return Result.Success(Map(payment));
    }

    public async Task<Result<PaymentResult>> VerifyPaymentAsync(VerifyPaymentCommand command)
    {
        // We need the transaction ID to lock; look up payment first by reference
        var payment = await _repository.GetByReferenceAsync(command.Reference);
        if (payment is null)
            return Result.Failure<PaymentResult>("Payment not found");

        await using var handle = await _lockService.AcquireLockAsync(LockKeyForTransaction(payment.TransactionId), LockTimeout);
        if (handle is null)
            return Result.Failure<PaymentResult>("Unable to verify payment right now due to high concurrency. Please try again.");

        // Re-fetch under lock to get the latest state
        payment = await _repository.GetByReferenceAsync(command.Reference);
        if (payment is null)
            return Result.Failure<PaymentResult>("Payment not found");

        if (payment.UserId != command.UserId)
            return Result.Failure<PaymentResult>("Payment does not belong to this user");

        if (payment.Status == PaymentStatus.Success)
            return Result.Success(Map(payment));

        var provider = _providerRegistry.GetActiveProvider();
        var verifyResult = await provider.VerifyPaymentAsync(command.Reference);

        if (!verifyResult.Success)
        {
            payment.MarkFailed(verifyResult.ErrorMessage ?? "Verification failed");
            await _repository.UpdateAsync(payment);
            return Result.Failure<PaymentResult>(verifyResult.ErrorMessage ?? "Payment verification failed");
        }

        if (verifyResult.Status == "success")
        {
            payment.MarkSuccess();
            await _repository.UpdateAsync(payment);
            return Result.Success(Map(payment));
        }

        payment.MarkFailed($"Provider status: {verifyResult.Status}");
        await _repository.UpdateAsync(payment);

        return Result.Failure<PaymentResult>($"Payment {verifyResult.Status}");
    }

    public async Task<Result<IReadOnlyList<PaymentResult>>> GetPaymentsAsync(
        int page = 1, int pageSize = 50, PaymentStatus? status = null, string? search = null)
    {
        var safePageSize = Math.Clamp(pageSize, 1, 200);
        var skip = (Math.Max(page, 1) - 1) * safePageSize;
        var payments = await _repository.GetAllAsync(skip, safePageSize, status, search);

        return Result.Success<IReadOnlyList<PaymentResult>>(payments.Select(Map).ToList());
    }

    public async Task<Result<PaymentResult>> GetPaymentAsync(Guid id)
    {
        var payment = await _repository.GetByIdAsync(id);
        if (payment is null)
            return Result.Failure<PaymentResult>("Payment not found");

        return Result.Success(Map(payment));
    }

    public async Task<Result<PaymentReceiptResult>> GenerateReceiptAsync(Guid transactionId)
    {
        var payment = await _repository.GetByTransactionAsync(transactionId);
        if (payment is null)
            return Result.Failure<PaymentReceiptResult>("No payment found for this transaction");

        if (payment.Status != PaymentStatus.Success)
            return Result.Failure<PaymentReceiptResult>("Receipt is only available for completed payments");

        // Compute platform fee (2% flat rate) and net amount
        var platformFee = Math.Round(payment.Amount * 0.02m, 2);
        var netAmount = payment.Amount - platformFee;

        var receipt = new PaymentReceiptResult(
            payment.Id,
            payment.TransactionId,
            payment.UserId,
            payment.Amount,
            payment.Currency,
            payment.Status.ToString(),
            payment.PaystackReference,
            payment.PaidAt,
            ReceiptReference: $"RCPT-{payment.Id:N}"[..20],
            GeneratedAt: DateTime.UtcNow)
        {
            PlatformFee = platformFee,
            NetAmount = netAmount
        };

        return Result.Success(receipt);
    }

    public async Task<Result<PaymentResult>> GetPaymentByTransactionAsync(Guid transactionId)
    {
        var payment = await _repository.GetByTransactionAsync(transactionId);
        if (payment is null)
            return Result.Failure<PaymentResult>("No payment found for this transaction");

        return Result.Success(Map(payment));
    }

    // ── Webhook Handler ────────────────────────────────────────────────────

    private static readonly TimeSpan WebhookIdempotencyTtl = TimeSpan.FromHours(24);

    /// <summary>
    /// Paystack webhook event payload for charge.success.
    /// </summary>
    private sealed record PaystackWebhookEvent(
        string Event,
        PaystackWebhookData? Data);

    private sealed record PaystackWebhookData(
        string Id,
        string Reference,
        string Status,
        decimal Amount,
        string Currency,
        string? PaidAt,
        string? Channel,
        PaystackWebhookCustomer? Customer,
        PaystackWebhookAuthorization? Authorization);

    private sealed record PaystackWebhookCustomer(
        string Email,
        string? CustomerCode);

    private sealed record PaystackWebhookAuthorization(
        string AuthorizationCode,
        string CardType,
        string? Last4,
        string? ExpMonth,
        string? ExpYear,
        string? Bank,
        string? Channel,
        string? SenderBank,
        string? SenderBankAccountNumber,
        string? SenderName,
        string? ReceiverBankAccountNumber);

    public async Task<Result<WebhookResult>> HandleWebhookAsync(string rawBody, string paystackSignature)
    {
        // 1. Validate HMAC-SHA256 signature
        var secretKey = _configuration["Paystack:SecretKey"];
        if (string.IsNullOrEmpty(secretKey))
        {
            _logger.LogError("Paystack webhook received but SecretKey is not configured");
            return Result.Failure<WebhookResult>("Paystack secret key not configured");
        }

        if (!ValidateSignature(rawBody, paystackSignature, secretKey))
        {
            _logger.LogWarning("Paystack webhook received with invalid signature");
            return Result.Failure<WebhookResult>("Invalid webhook signature");
        }

        // 2. Deserialize the event
        PaystackWebhookEvent? webhookEvent;
        try
        {
            webhookEvent = JsonSerializer.Deserialize<PaystackWebhookEvent>(rawBody, new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
                PropertyNameCaseInsensitive = true
            });
        }
        catch (JsonException ex)
        {
            _logger.LogError(ex, "Failed to deserialize Paystack webhook payload");
            return Result.Failure<WebhookResult>("Invalid webhook payload");
        }

        if (webhookEvent is null || webhookEvent.Data is null)
        {
            _logger.LogWarning("Paystack webhook received with null event or data");
            return Result.Failure<WebhookResult>("Missing event data");
        }

        var data = webhookEvent.Data;
        var eventId = data.Id;

        // 3. Idempotency check — skip if already processed
        var db = _redis.GetDatabase();
        var idempotencyKey = $"webhook:{eventId}";
        var alreadyProcessed = await db.StringGetAsync(idempotencyKey);
        if (!alreadyProcessed.IsNullOrEmpty)
        {
            _logger.LogInformation(
                "Paystack webhook {EventId} ({EventType}) already processed, skipping",
                eventId, webhookEvent.Event);
            return Result.Success(new WebhookResult(webhookEvent.Event, data.Reference, false,
                "Duplicate webhook — already processed", null, null, null, null, null));
        }

        _logger.LogInformation(
            "Processing Paystack webhook: Event={Event}, Reference={Ref}, Status={Status}, Amount={Amount}",
            webhookEvent.Event, data.Reference, data.Status, data.Amount);

        // 4. Handle only charge.success events
        if (webhookEvent.Event != "charge.success")
        {
            _logger.LogDebug("Ignoring non-charge.success event: {Event}", webhookEvent.Event);
            return Result.Success(new WebhookResult(webhookEvent.Event, data.Reference, false,
                $"Ignored event type: {webhookEvent.Event}", null, null, null, null, null));
        }

        // 5. Look up the payment by Paystack reference
        var payment = await _repository.GetByReferenceAsync(data.Reference);
        if (payment is null)
        {
            // 5a. Check if this is a virtual account funding (channel = dedicated_nuban)
            var auth = data.Authorization;
            if (string.Equals(auth?.Channel, "dedicated_nuban", StringComparison.OrdinalIgnoreCase))
            {
                var customerCode = data.Customer?.CustomerCode;
                if (!string.IsNullOrEmpty(customerCode))
                {
                    return await HandleVirtualAccountFundingAsync(
                        webhookEvent, data, customerCode, db, idempotencyKey);
                }

                _logger.LogWarning(
                    "Paystack webhook has dedicated_nuban channel but no customer_code; ref={Reference}, event={EventId}",
                    data.Reference, eventId);
            }

            _logger.LogWarning(
                "Paystack webhook for unknown reference {Reference}, event {EventId}",
                data.Reference, eventId);
            // Mark idempotency to avoid repeated lookups for unknown references
            await db.StringSetAsync(idempotencyKey, "processed", WebhookIdempotencyTtl);
            return Result.Success(new WebhookResult(webhookEvent.Event, data.Reference, true,
                "Payment not found in local database", null, null, null, null, null));
        }

        // 6. Acquire distributed lock for this transaction's payment
        await using var handle = await _lockService.AcquireLockAsync(
            $"payment:txn:{payment.TransactionId:N}", TimeSpan.FromSeconds(30));

        if (handle is null)
        {
            _logger.LogWarning(
                "Could not acquire lock for webhook processing on transaction {TransactionId}",
                payment.TransactionId);
            return Result.Failure<WebhookResult>(
                "Could not acquire lock. The webhook will be retried by Paystack.");
        }

        // 7. Re-fetch payment under lock to get latest state
        payment = await _repository.GetByReferenceAsync(data.Reference);
        if (payment is null)
        {
            await db.StringSetAsync(idempotencyKey, "processed", WebhookIdempotencyTtl);
            return Result.Success(new WebhookResult(webhookEvent.Event, data.Reference, true,
                "Payment not found after acquiring lock", null, null, null, null, null));
        }

        // 8. Skip if already marked as success
        if (payment.Status == PaymentStatus.Success)
        {
            await db.StringSetAsync(idempotencyKey, "processed", WebhookIdempotencyTtl);
            return Result.Success(new WebhookResult(webhookEvent.Event, data.Reference, false,
                "Payment was already processed", null, null, null, null, null));
        }

        // 9. Mark as success
        payment.MarkSuccess();
        await _repository.UpdateAsync(payment);

        // If this payment was for an escrow transaction created via a payment link,
        // mark the payment link as paid and publish a payment-link.paid event
        if (_paymentLinkService is not null)
        {
            await _paymentLinkService.MarkLinkAsPaidByTransactionAsync(payment.TransactionId);
        }

        _logger.LogInformation(
            "Payment {PaymentId} (ref: {Reference}) marked as success via webhook",
            payment.Id, data.Reference);

        // 10. Mark idempotency after successful processing
        await db.StringSetAsync(idempotencyKey, "processed", WebhookIdempotencyTtl);

        return Result.Success(new WebhookResult(
            webhookEvent.Event, data.Reference, true,
            "Payment processed successfully",
            payment.Id, payment.TransactionId, payment.UserId,
            payment.Amount, payment.Currency));
    }

    /// <summary>
    /// Handles a <c>charge.success</c> webhook that originated from a dedicated virtual account deposit.
    /// Looks up the VirtualAccount by customer code, creates a payment record, and returns
    /// a <see cref="WebhookResult"/> with the UserId so the controller can credit the wallet.
    /// </summary>
    private async Task<Result<WebhookResult>> HandleVirtualAccountFundingAsync(
        PaystackWebhookEvent webhookEvent,
        PaystackWebhookData data,
        string customerCode,
        IDatabase db,
        string idempotencyKey)
    {
        // Find the virtual account by customer code
        var virtualAccount = await _repository.GetVirtualAccountByCustomerCodeAsync(customerCode);
        if (virtualAccount is null)
        {
            _logger.LogWarning(
                "Virtual account funding webhook for unknown customer code {CustomerCode}, ref={Reference}",
                customerCode, data.Reference);
            await db.StringSetAsync(idempotencyKey, "processed", WebhookIdempotencyTtl);
            return Result.Success(new WebhookResult(webhookEvent.Event, data.Reference, true,
                "No virtual account found for this customer code", null, null, null, null, null));
        }

        if (!virtualAccount.IsActive)
        {
            _logger.LogWarning(
                "Virtual account funding webhook for deactivated account {CustomerCode} (acct: {AccountNumber}), ref={Reference}",
                customerCode, virtualAccount.AccountNumber, data.Reference);
            await db.StringSetAsync(idempotencyKey, "processed", WebhookIdempotencyTtl);
            return Result.Success(new WebhookResult(webhookEvent.Event, data.Reference, true,
                "Virtual account is no longer active. Funds cannot be credited automatically.",
                null, null, virtualAccount.UserId, data.Amount / 100, data.Currency));
        }

        // Acquire a lock on the virtual account to prevent duplicate processing
        var lockKey = $"dva:funding:{virtualAccount.Id:N}";
        await using var handle = await _lockService.AcquireLockAsync(lockKey, TimeSpan.FromSeconds(30));
        if (handle is null)
        {
            _logger.LogWarning(
                "Could not acquire lock for virtual account funding on account {AccountNumber}",
                virtualAccount.AccountNumber);
            return Result.Failure<WebhookResult>(
                "Could not acquire lock for virtual account funding. The webhook will be retried by Paystack.");
        }

        // Double-check: re-fetch under lock to see if this webhook was already processed
        var recheck = await _repository.GetByReferenceAsync(data.Reference);
        if (recheck is not null)
        {
            _logger.LogInformation(
                "Virtual account funding webhook {EventId} already processed (payment exists), skipping",
                data.Id);
            await db.StringSetAsync(idempotencyKey, "processed", WebhookIdempotencyTtl);
            return Result.Success(new WebhookResult(webhookEvent.Event, data.Reference, false,
                "Duplicate webhook — payment already recorded",
                recheck.Id, null, virtualAccount.UserId, recheck.Amount, recheck.Currency));
        }

        // Create a payment record for this virtual account funding
        // Use a new GUID as TransactionId since there's no escrow transaction for wallet top-ups
        var payment = new Payment(
            Guid.NewGuid(),
            virtualAccount.UserId,
            data.Amount / 100,  // Paystack sends amount in kobo
            data.Currency ?? "NGN",
            data.Customer?.Email ?? string.Empty);

        payment.Initialize(data.Reference, string.Empty, string.Empty);
        payment.MarkSuccess();

        await _repository.AddAsync(payment);

        _logger.LogInformation(
            "Virtual account payment recorded: Payment={PaymentId}, User={UserId}, Amount={Amount}, Ref={Reference}",
            payment.Id, virtualAccount.UserId, payment.Amount, data.Reference);

        // Mark idempotency
        await db.StringSetAsync(idempotencyKey, "processed", WebhookIdempotencyTtl);

        var vaResult = new WebhookResult(
            webhookEvent.Event, data.Reference, true,
            "Virtual account funding processed successfully",
            payment.Id, null, virtualAccount.UserId,
            payment.Amount, payment.Currency)
        {
            IsVirtualAccountFunding = true
        };
        return Result.Success(vaResult);
    }



    /// <summary>
    /// Validates the Paystack webhook HMAC-SHA256 signature.
    /// Paystack computes: <c>HMAC-SHA256(secret, rawBody)</c> and sends it as <c>x-paystack-signature</c>.
    /// </summary>
    private static bool ValidateSignature(string rawBody, string signature, string secretKey)
    {
        if (string.IsNullOrEmpty(signature))
            return false;

        var keyBytes = Encoding.UTF8.GetBytes(secretKey);
        var bodyBytes = Encoding.UTF8.GetBytes(rawBody);

        var computedHash = HMACSHA256.HashData(keyBytes, bodyBytes);
        var computedSignature = Convert.ToHexString(computedHash).ToLowerInvariant();

        var providedSignature = signature.Trim().ToLowerInvariant();

        return CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(computedSignature),
            Encoding.UTF8.GetBytes(providedSignature));
    }

    // ── Virtual Accounts ────────────────────────────────────────────────

    private static readonly TimeSpan VirtualAccountLockTimeout = TimeSpan.FromSeconds(15);

    public async Task<Result<VirtualAccountResult>> AssignVirtualAccountAsync(AssignVirtualAccountCommand command)
    {
        // Check if user already has an active virtual account
        var existing = await _repository.GetVirtualAccountByUserIdAsync(command.UserId);
        if (existing is not null && existing.IsActive)
        {
            _logger.LogInformation(
                "User {UserId} already has active virtual account {AccountNumber} at {Bank}",
                command.UserId, existing.AccountNumber, existing.BankName);
            return Result.Success(MapVirtualAccount(existing));
        }

        // Acquire a lock to prevent duplicate assignments
        var lockKey = $"dva:assign:{command.UserId:N}";
        await using var handle = await _lockService.AcquireLockAsync(lockKey, VirtualAccountLockTimeout);
        if (handle is null)
            return Result.Failure<VirtualAccountResult>(
                "Unable to assign virtual account right now due to high concurrency. Please try again.");

        // Re-check after acquiring lock (double-check locking pattern)
        existing = await _repository.GetVirtualAccountByUserIdAsync(command.UserId);
        if (existing is not null && existing.IsActive)
            return Result.Success(MapVirtualAccount(existing));

        // Call Paystack API to assign a dedicated virtual account
        // Default to NGN country; preferred_bank can be configured or left null for Paystack to choose
        var request = new PaystackAssignDvaRequest(
            command.Email,
            command.FirstName,
            command.LastName,
            command.Phone,
            PreferredBank: null,   // Let Paystack choose the best bank
            Country: "NG");

        var response = await _paystackClient.AssignDedicatedAccountAsync(request);

        if (response is null || !response.Status || response.Data is null)
        {
            _logger.LogWarning(
                "Paystack DVA assignment failed for user {UserId}: {Message}",
                command.UserId, response?.Message ?? "API unavailable");
            return Result.Failure<VirtualAccountResult>(
                response?.Message ?? "Virtual account assignment failed. Payment gateway unavailable.");
        }

        var data = response.Data;
        var bank = data.Bank;
        var customer = data.Customer;

        if (bank is null || customer is null)
        {
            _logger.LogWarning(
                "Paystack DVA response missing bank or customer data for user {UserId}",
                command.UserId);
            return Result.Failure<VirtualAccountResult>(
                "Incomplete response from payment provider. Please try again.");
        }

        // Create new virtual account record (previous account was already deactivated)
        var virtualAccount = new VirtualAccount(
            command.UserId,
            customer.CustomerCode,
            data.AccountNumber,
            data.AccountName,
            bank.Name,
            bank.Slug,
            data.Id);

        await _repository.AddVirtualAccountAsync(virtualAccount);

        _logger.LogInformation(
            "Dedicated virtual account assigned for user {UserId}: {Bank} - {AccountNumber} ({AccountName})",
            command.UserId, bank.Name, data.AccountNumber, data.AccountName);

        return Result.Success(MapVirtualAccount(virtualAccount));
    }

    public async Task<Result<VirtualAccountResult>> GetVirtualAccountAsync(Guid userId)
    {
        var account = await _repository.GetVirtualAccountByUserIdAsync(userId);
        if (account is null)
            return Result.Failure<VirtualAccountResult>("No virtual account assigned. Please request one via POST /api/payments/virtual-account/assign.");

        if (!account.IsActive)
            return Result.Failure<VirtualAccountResult>("Your virtual account has been deactivated. Please request a new assignment.");

        return Result.Success(MapVirtualAccount(account));
    }

    public async Task<Result> DeactivateVirtualAccountAsync(Guid userId)
    {
        var account = await _repository.GetVirtualAccountByUserIdAsync(userId);
        if (account is null)
            return Result.Failure("No virtual account found for this user.");

        if (!account.IsActive)
            return Result.Failure("Virtual account is already deactivated.");

        // Notify Paystack to deactivate the dedicated account on their end
        try
        {
            await _paystackClient.DeactivateDedicatedAccountAsync(account.PaystackDedicatedAccountId);
        }
        catch (Exception ex)
        {
            // Log but don't fail — deactivate locally regardless
            _logger.LogWarning(ex,
                "Failed to deactivate Paystack DVA ID {Id} for user {UserId}, deactivating locally",
                account.PaystackDedicatedAccountId, userId);
        }

        account.Deactivate();
        await _repository.UpdateVirtualAccountAsync(account);

        _logger.LogInformation(
            "Virtual account deactivated for user {UserId}: {Bank} - {AccountNumber}",
            userId, account.BankName, account.AccountNumber);

        return Result.Success();
    }

    public async Task<Result<IReadOnlyList<VirtualAccountResult>>> GetAllVirtualAccountsAsync(bool? activeOnly = null)
    {
        var accounts = await _repository.GetAllVirtualAccountsAsync(activeOnly);
        return Result.Success<IReadOnlyList<VirtualAccountResult>>(
            accounts.Select(MapVirtualAccount).ToList());
    }

    private static VirtualAccountResult MapVirtualAccount(VirtualAccount a) => new(
        a.Id, a.UserId, a.CustomerCode, a.AccountNumber, a.AccountName,
        a.BankName, a.BankSlug, a.IsActive, a.AssignedAt, a.DeactivatedAt);

    private static PaymentResult Map(Payment p) => new(
        p.Id, p.TransactionId, p.UserId, p.Amount, p.Currency, p.Status.ToString(),
        p.PaystackReference, p.PaystackAuthorizationUrl, p.PaystackAccessCode,
        p.PaidAt, p.FailureReason);
}

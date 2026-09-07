using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using PayGuard.Shared.Abstractions;

namespace PayGuard.Payments.Infrastructure;

/// <summary>
/// Development/test implementation of <see cref="IHoldCapablePaymentProviderAdapter"/> that
/// models the NON-CUSTODIAL escrow model: funds are "held" in a bank-ledger / processor escrow
/// keyed by a HoldId, and money only moves when a release / refund / split instruction is issued.
///
/// This stands in for a real bank-ledger (or Stripe Connect) hold until that adapter ships
/// (A3). It keeps an in-memory escrow ledger so later phases (outbox executor, split rulings,
/// bond settlement) can be exercised end-to-end deterministically:
///   - balances are validated (split must equal the held amount; cannot over-draw)
///   - every state-changing call is idempotency-keyed so replays are safe
///   - release of a hold actually pays the seller, refund returns to the buyer
///
/// The real bank-ledger adapter should implement this SAME interface and swap in via the
/// config-driven adapter selector — downstream code does not change.
/// </summary>
public sealed class MockEscrowHoldAdapter : IPaymentProviderAdapter, IHoldCapablePaymentProviderAdapter
{
    private readonly ILogger<MockEscrowHoldAdapter> _logger;

    /// <summary>In-memory escrow: HoldId → remaining held balance (minor units).</summary>
    private readonly ConcurrentDictionary<string, long> _holds = new();

    /// <summary>Idempotency record to make replays safe.</summary>
    private readonly ConcurrentDictionary<string, string> _results = new();

    public string ProviderName => "mock-hold";
    public ProviderCapabilities Capabilities => ProviderCapabilities.All;

    public MockEscrowHoldAdapter(ILogger<MockEscrowHoldAdapter> logger)
    {
        _logger = logger;
    }

    // ── Hold-capable operations (the non-custodial money movement) ──

    public Task<HoldResult> PlaceHoldAsync(
        string sourceAccountToken, long amountMinor, string currency, string idempotencyKey)
    {
        if (TryReplay<HoldResult>(idempotencyKey, out var replay, out var replayResult))
            return Task.FromResult(replayResult!);

        var holdId = $"HOLD-{Guid.NewGuid():N}";
        _holds[holdId] = amountMinor;

        _logger.LogInformation(
            "[MOCK-HOLD] Placed hold {HoldId} on {Acc} for {Amount} {Currency} (idem {Idem})",
            holdId, sourceAccountToken, amountMinor, currency, idempotencyKey);

        var result = new HoldResult(true, null, holdId, $"MOCKHF-{Guid.NewGuid():N}", amountMinor, currency);
        _results[idempotencyKey] = System.Text.Json.JsonSerializer.Serialize(result);
        return Task.FromResult(result);
    }

    public Task<CaptureSplitResult> CaptureSplitAsync(
        string holdId, string sellerAccountToken, long buyerRefundMinor,
        long sellerPayoutMinor, string idempotencyKey)
    {
        if (TryReplay<CaptureSplitResult>(idempotencyKey, out var replay, out var replayResult))
            return Task.FromResult(replayResult!);

        if (!_holds.TryGetValue(holdId, out var held))
            return Task.FromResult(new CaptureSplitResult(false, $"No such hold: {holdId}", null, 0, 0, string.Empty));

        if (buyerRefundMinor + sellerPayoutMinor != held)
            return Task.FromResult(new CaptureSplitResult(
                false, $"Split {buyerRefundMinor}+{sellerPayoutMinor} != held {held}", null, 0, 0, string.Empty));

        // Funds leave the escrow entirely (buyer refunded + seller paid).
        _holds.TryRemove(holdId, out _);

        _logger.LogInformation(
            "[MOCK-HOLD] CaptureSplit hold {HoldId}: buyer {Buyer} + seller {Seller} ({Idem})",
            holdId, buyerRefundMinor, sellerPayoutMinor, idempotencyKey);

        var result = new CaptureSplitResult(
            true, null, $"MOCKCS-{Guid.NewGuid():N}", buyerRefundMinor, sellerPayoutMinor, "NGN");
        _results[idempotencyKey] = System.Text.Json.JsonSerializer.Serialize(result);
        return Task.FromResult(result);
    }

    public Task<RefundHoldResult> RefundHoldAsync(string holdId, long amountMinor, string idempotencyKey)
    {
        if (TryReplay<RefundHoldResult>(idempotencyKey, out var replay, out var replayResult))
            return Task.FromResult(replayResult!);

        if (!_holds.TryGetValue(holdId, out var held) || held != amountMinor)
            return Task.FromResult(new RefundHoldResult(false, $"Hold {holdId} not open for {amountMinor}", null, 0, "NGN"));

        _holds.TryRemove(holdId, out _);

        _logger.LogInformation("[MOCK-HOLD] Refund hold {HoldId} for {Amount} ({Idem})", holdId, amountMinor, idempotencyKey);

        var result = new RefundHoldResult(true, null, $"MOCKRF-{Guid.NewGuid():N}", amountMinor, "NGN");
        _results[idempotencyKey] = System.Text.Json.JsonSerializer.Serialize(result);
        return Task.FromResult(result);
    }

    public Task<ReleaseHoldResult> ReleaseHoldAsync(
        string holdId, string sellerAccountToken, long amountMinor, string idempotencyKey)
    {
        if (TryReplay<ReleaseHoldResult>(idempotencyKey, out var replay, out var replayResult))
            return Task.FromResult(replayResult!);

        if (!_holds.TryGetValue(holdId, out var held) || held != amountMinor)
            return Task.FromResult(new ReleaseHoldResult(false, $"Hold {holdId} not open for {amountMinor}", null, 0, "NGN"));

        _holds.TryRemove(holdId, out _);

        _logger.LogInformation(
            "[MOCK-HOLD] Release hold {HoldId} to seller {Seller} for {Amount} ({Idem})",
            holdId, sellerAccountToken, amountMinor, idempotencyKey);

        var result = new ReleaseHoldResult(true, null, $"MOCKRL-{Guid.NewGuid():N}", amountMinor, "NGN");
        _results[idempotencyKey] = System.Text.Json.JsonSerializer.Serialize(result);
        return Task.FromResult(result);
    }

    public Task<HoldResult> PlaceBondHoldAsync(
        string sourceAccountToken, long bondAmountMinor, string currency, string idempotencyKey)
    {
        // A bond hold is just a small hold on the same escrow ledger.
        return PlaceHoldAsync(sourceAccountToken, bondAmountMinor, currency, idempotencyKey);
    }

    public Task<CaptureBondResult> CaptureBondAsync(
        string bondHoldId, string counterpartyAccountToken, long treasuryAmountMinor,
        long counterpartyAmountMinor, string idempotencyKey)
    {
        if (TryReplay<CaptureBondResult>(idempotencyKey, out var replay, out var replayResult))
            return Task.FromResult(replayResult!);

        if (!_holds.TryGetValue(bondHoldId, out var held)
            || treasuryAmountMinor + counterpartyAmountMinor != held)
            return Task.FromResult(new CaptureBondResult(
                false, $"Bond hold {bondHoldId} not open or split mismatch", null, 0, 0, "NGN"));

        _holds.TryRemove(bondHoldId, out _);

        _logger.LogInformation(
            "[MOCK-HOLD] CaptureBond {Bond}: treasury {Treasury} + counterparty {Counterparty} ({Idem})",
            bondHoldId, treasuryAmountMinor, counterpartyAmountMinor, idempotencyKey);

        var result = new CaptureBondResult(
            true, null, $"MOCKCB-{Guid.NewGuid():N}", treasuryAmountMinor, counterpartyAmountMinor, "NGN");
        _results[idempotencyKey] = System.Text.Json.JsonSerializer.Serialize(result);
        return Task.FromResult(result);
    }

    public Task<ReleaseHoldResult> ReleaseBondHoldAsync(string bondHoldId, long bondAmountMinor, string idempotencyKey)
    {
        if (TryReplay<ReleaseHoldResult>(idempotencyKey, out var replay, out var replayResult))
            return Task.FromResult(replayResult!);

        if (!_holds.TryGetValue(bondHoldId, out var held) || held != bondAmountMinor)
            return Task.FromResult(new ReleaseHoldResult(false, $"Bond hold {bondHoldId} not open", null, 0, "NGN"));

        _holds.TryRemove(bondHoldId, out _);

        _logger.LogInformation("[MOCK-HOLD] ReleaseBond {Bond} for {Amount} ({Idem})", bondHoldId, bondAmountMinor, idempotencyKey);

        var result = new ReleaseHoldResult(true, null, $"MOCKBR-{Guid.NewGuid():N}", bondAmountMinor, "NGN");
        _results[idempotencyKey] = System.Text.Json.JsonSerializer.Serialize(result);
        return Task.FromResult(result);
    }

    // ── Non-hold IPaymentProviderAdapter members (pass-through / stubs) ──

    public Task<InitializeResult> InitializePaymentAsync(PaymentRequest request)
    {
        return Task.FromResult(new InitializeResult(
            true, null, $"https://mock-hold-checkout.payguard.local/{Guid.NewGuid():N}",
            Guid.NewGuid().ToString("N")[..12], $"MOCKH-{Guid.NewGuid():N}"));
    }

    public Task<VerifyResult> VerifyPaymentAsync(string reference)
        => Task.FromResult(new VerifyResult(true, null, "success", 50000m, "NGN", "mock-buyer@test.com"));

    public Task<ResolveAccountResult> ResolveAccountAsync(string accountNumber, string bankCode)
        => Task.FromResult(new ResolveAccountResult(true, null, accountNumber, "Mock Escrow Holder", bankCode));

    public Task<RecipientResult> CreateTransferRecipientAsync(string name, string accountNumber, string bankCode, string currency)
        => Task.FromResult(new RecipientResult(true, null, $"MOCKH-RCP-{Guid.NewGuid():N}"));

    public Task<TransferStatusResult> InitiateTransferAsync(TransferRequest request)
        => Task.FromResult(new TransferStatusResult(true, null, $"MOCKH-TRF-{Guid.NewGuid():N}", "success", (request.AmountKobo / 100m).ToString("F2"), "NGN"));

    public Task<TransferStatusResult> VerifyTransferAsync(string transferReference)
        => Task.FromResult(new TransferStatusResult(true, null, transferReference, "success", null, "NGN"));

    public Task<WebhookHandleResult> HandleWebhookAsync(string rawBody, string signatureHeader)
        => Task.FromResult(new WebhookHandleResult(true, null, "charge.success", $"MOCKH-REF-{Guid.NewGuid():N}", true));

    public Task<ProviderHealthStatus> GetHealthStatusAsync()
        => Task.FromResult(new ProviderHealthStatus("mock-hold", true, 0, 0, DateTime.UtcNow));

    // ── Idempotency replay ──

    private bool TryReplay<T>(string idempotencyKey, out bool replayed, out T? result)
    {
        replayed = _results.TryGetValue(idempotencyKey, out var serialized);
        if (replayed)
        {
            result = System.Text.Json.JsonSerializer.Deserialize<T>(serialized!);
            _logger.LogInformation("[MOCK-HOLD] Replayed idempotency key {Idem}", idempotencyKey);
            return true;
        }
        result = default;
        return false;
    }
}

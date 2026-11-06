using System.Security.Cryptography;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PayGuard.Dispute.Application;
using PayGuard.Dispute.Infrastructure;
using PayGuard.Escrow.Application;
using PayGuard.Escrow.Domain;
using PayGuard.Escrow.Infrastructure;
using PayGuard.Identity.Domain;
using PayGuard.Shared.DTOs;
using PayGuard.Shared.Enums;
using PayGuard.Shared.Infrastructure;
using PayGuard.Shared.MockData;
using PayGuard.Web.Hubs;
using PayGuard.Web.Infrastructure;
using PayGuard.Web.Middleware;
using Microsoft.AspNetCore.SignalR;

namespace PayGuard.Web.Controllers;

/// <summary>
/// Mock flow controller for end-to-end testing.
/// Uses raw SQL for ALL status transitions to bypass EF Core change tracking issues
/// that cause DbUpdateConcurrencyException ("expected 1 row(s) but affected 0").
/// Still uses DeliveryService and DisputeService where those flows work fine.
/// </summary>
[ApiController]
[Route("api/mock")]
[Authorize]
[MockOnly]
public class MockFlowController : BaseController
{
    private readonly EscrowDbContext _dbContext;
    private readonly DeliveryService _deliveryService;
    private readonly DisputeService _disputeService;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IHubContext<TransactionHub> _hubContext;
    private readonly ILogger<MockFlowController> _logger;    private const string MockPassword = "PayGuard2024!"; // 12-char compliant: uppercase, lowercase, digit, special — meets Identity policy
    // Mock counterparty users drawn from the shared MockProfiles so names match
    // NIN/BVN/account verification end-to-end. ProfileIndex maps to MockProfiles.Profiles[].
    private static readonly (string Email, string First, string Last, string Role, int ProfileIndex)[] MockUsers =
    [
        (MockProfiles.Profiles[2].Email, MockProfiles.Profiles[2].FirstName, MockProfiles.Profiles[2].LastName, "Seller", 2),  // Emeka Okonkwo
        (MockProfiles.Profiles[1].Email, MockProfiles.Profiles[1].FirstName, MockProfiles.Profiles[1].LastName, "Buyer", 1),   // Chiamaka Eze
    ];

    public MockFlowController(
        EscrowDbContext dbContext,
        DeliveryService deliveryService,
        DisputeService disputeService,
        UserManager<ApplicationUser> userManager,
        IHubContext<TransactionHub> hubContext,
        ILogger<MockFlowController> logger)
    {
        _dbContext = dbContext;
        _deliveryService = deliveryService;
        _disputeService = disputeService;
        _userManager = userManager;
        _hubContext = hubContext;
        _logger = logger;
    }

    /// <summary>
    /// Ensures the mock counterparty user exists, creating if needed.
    /// </summary>
    private async Task<ApplicationUser> EnsureMockUserAsync(string email, string firstName, string lastName, string role)
    {
        var user = await _userManager.FindByEmailAsync(email);
        if (user is not null) return user;

        // Look up the matching shared profile by index for consistent phone, bank details
        var match = MockUsers.FirstOrDefault(u => u.Email == email, MockUsers[0]);
        var profile = MockProfiles.Profiles[match.ProfileIndex];

        user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = profile.Username,
            Email = email,
            FirstName = firstName,
            LastName = lastName,
            EmailConfirmed = true,
            PhoneNumber = profile.Phone,
            UserType = UserType.Backend,
            CreatedAt = DateTime.UtcNow,
            KYCStatus = KYCStatus.Verified,
            TrustScore = 70,
            // One logical escrow identity per user (spec §2.1) — no separate buyer/seller IDs.
            EscrowIdentityId = EscrowIdGenerator.Generate(),
            NinVerified = true,
            BvnVerified = true,
            FaceMatched = true,
            EmailVerified = true,
            PhoneVerified = true,
            BankName = profile.BankName,
            BankAccountNumber = profile.BankAccount,
            BankAccountName = profile.FullName()
        };

        var createResult = await _userManager.CreateAsync(user, MockPassword);
        if (!createResult.Succeeded)
        {
            var errors = string.Join("; ", createResult.Errors.Select(e => e.Description));
            throw new InvalidOperationException($"Failed to create mock user {email}: {errors}");
        }

        _logger.LogInformation("[MOCK] Created mock user {Email} ({Role})", email, role);
        return user;
    }

    /// <summary>
    /// Loads a transaction's key fields via raw SQL (no EF Core tracking).
    /// </summary>
    private async Task<(Guid id, Guid buyerId, Guid sellerId, decimal amount, string reference)?> LoadTxnAsync(Guid id)
    {
        await using var cmd = _dbContext.Database.GetDbConnection().CreateCommand();
        cmd.CommandText = "SELECT \"Id\", \"BuyerId\", \"SellerId\", \"Amount\", \"Reference\" FROM escrow.transactions WHERE \"Id\" = @id";
        var p = cmd.CreateParameter();
        p.ParameterName = "id";
        p.Value = id;
        cmd.Parameters.Add(p);
        await _dbContext.Database.OpenConnectionAsync();
        try
        {
            using var reader = await cmd.ExecuteReaderAsync();
            if (!await reader.ReadAsync()) return null;
            return (reader.GetGuid(0), reader.GetGuid(1), reader.GetGuid(2), reader.GetDecimal(3), reader.GetString(4));
        }
        finally
        {
            await _dbContext.Database.CloseConnectionAsync();
        }
    }

    /// <summary>
    /// Returns the mock counterparty info for the current user's role.
    /// </summary>
    [HttpGet("counterparties")]
    [ProducesResponseType(typeof(IReadOnlyList<object>), 200)]
    public async Task<IActionResult> GetCounterparties()
    {
        var counterparties = new List<object>();
        foreach (var (email, first, last, role, _) in MockUsers)
        {
            var user = await _userManager.FindByEmailAsync(email);
            if (user is null)
            {
                try { user = await EnsureMockUserAsync(email, first, last, role); }
                catch { continue; }
            }
            counterparties.Add(new
            {
                user.Id,
                user.Email,
                user.FirstName,
                user.LastName,
                Role = role,
            });
        }
        return Ok(counterparties);
    }

    /// <summary>
    /// Creates a mock escrow transaction between the current user and a mock counterparty.
    /// </summary>
    [HttpPost("create")]
    [RequireRole("Seller")] // Mock escrow creation mirrors the seller-only rule — buyers accept payment links instead.
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> CreateMockTransaction([FromBody] MockCreateRequest request)
    {
        var userId = GetUserId();
        var amount = request.Amount > 0 ? request.Amount : 50000m;
        var description = !string.IsNullOrWhiteSpace(request.Description)
            ? $"[{request.Category ?? "Mock"}] {request.Description}"
            : "[Mock] iPhone 14 Pro Max 256GB — Brand new sealed";

        // Use shared MockProfiles for consistent names across NIN/BVN/account
        var sellerProfile = MockUsers.First(u => u.Role == "Seller");
        var buyerProfile = MockUsers.First(u => u.Role == "Buyer");
        var mockSeller = await EnsureMockUserAsync(sellerProfile.Email, sellerProfile.First, sellerProfile.Last, "Seller");
        var mockBuyer = await EnsureMockUserAsync(buyerProfile.Email, buyerProfile.First, buyerProfile.Last, "Buyer");

        var (buyerId, sellerId) = request.AsBuyer
            ? (userId, mockSeller.Id)
            : (mockBuyer.Id, userId);

        var txn = new Transaction(buyerId, sellerId, amount, "NGN", description, 14);
        _dbContext.Transactions.Add(txn);
        foreach (var evt in txn.Events)
            _dbContext.Entry(evt).State = EntityState.Added;
        await _dbContext.SaveChangesAsync();

        _logger.LogInformation("[MOCK] Created transaction {Ref} ({Id})", txn.Reference, txn.Id);
        await Notify(txn.Id.ToString(), "mock_created", new { txn.Reference });
        return Ok(new { txn.Id, txn.Reference, Status = txn.Status.ToString(), txn.Amount, txn.BuyerId, txn.SellerId, txn.CreatedAt });
    }

    /// <summary>
    /// Funds a mock transaction using raw SQL to bypass EF Core change tracking issues.
    /// </summary>
    [HttpPost("{id:guid}/fund")]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> FundMockTransaction(Guid id)
    {
        var txn = await LoadTxnAsync(id);
        if (txn is null)
            return BadRequest(new ErrorResponse("Transaction not found", 400));

        var (_, buyerId, _, amount, reference) = txn.Value;
        var now = DateTime.UtcNow;

        var rows = await _dbContext.Database.ExecuteSqlRawAsync(
            "UPDATE escrow.transactions SET \"Status\" = {0}, \"FundedAt\" = {1}, \"UpdatedAt\" = {1} WHERE \"Id\" = {2} AND \"Status\" = {3}",
            (int)TransactionStatus.Funded, now, id, (int)TransactionStatus.AwaitingFunding);

        if (rows == 0)
            return BadRequest(new ErrorResponse("Transaction not found or already funded", 400));

        await InsertEventAsync(id, (int)TransactionStatus.AwaitingFunding, (int)TransactionStatus.Funded, buyerId, now);
        var fundingKobo = (long)(amount * 100);
        await InsertLedgerAsync(id, (int)LedgerEntryType.Funding, fundingKobo, fundingKobo, buyerId, "Mock funding", now);

        _logger.LogInformation("[MOCK] Funded transaction {Ref} ({Id})", reference, id);
        await Notify(id.ToString(), "mock_funded", new { id = id.ToString(), status = "Funded", reference });
        return Ok(new { message = "Mock fund successful", id = id.ToString(), status = "Funded", reference });
    }

    /// <summary>
    /// Submits dispatch with mock delivery data — uses raw SQL to bypass EF Core tracking.
    /// </summary>
    [HttpPost("{id:guid}/dispatch")]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> DispatchMockTransaction(Guid id)
    {
        var txn = await LoadTxnAsync(id);
        if (txn is null)
            return BadRequest(new ErrorResponse("Transaction not found", 400));

        var (_, _, sellerId, amount, reference) = txn.Value;
        var now = DateTime.UtcNow;
        const string deliveryPin = "111111";
        var deliveryId = Guid.NewGuid();

        // Check if delivery record already exists
        var existing = await _dbContext.DeliveryRecords
            .FirstOrDefaultAsync(d => d.TransactionId == id);
        if (existing is not null)
            return BadRequest(new ErrorResponse("Dispatch already submitted for this transaction", 400));

        // INSERT delivery record
        var insRows = await _dbContext.Database.ExecuteSqlRawAsync(@"
            INSERT INTO escrow.delivery_records (
                ""Id"", ""TransactionId"", ""Status"", ""DispatchType"",
                ""RiderOrBusName"", ""RiderOrBusPhone"", ""DeliveryPin"",
                ""HandoffPhotoUrl"", ""HandoffPhotoTakenAt"",
                ""StillWaitingPings"", ""TransactionAmount"",
                ""DispatchedAt"", ""InformalAcknowledged"", ""InformalAcknowledgedAt"",
                ""CreatedAt"", ""UpdatedAt"", ""PinAttemptCount"", ""FlaggedForReview"", ""ReissueCount""
            ) VALUES (
                {0}, {1}, {2}, {3},
                {4}, {5}, {6},
                {7}, {8},
                {9}, {10},
                {11}, {12}, {13},
                {14}, {14}, {15}, {16}, {17}
            )",
            deliveryId, id, (int)DeliveryStatus.DispatchPinIssued, (int)DispatchType.InformalRider,
            "Emeka Nwosu (Mock Rider)", "08051234569", deliveryPin,
            "https://placehold.co/400x300?text=Mock+Handoff+Photo", now,
            "[]", amount,
            now, true, now,
            now, 0, false, 0);

        if (insRows == 0)
            return BadRequest(new ErrorResponse("Failed to create delivery record", 400));

        // UPDATE transaction status to InProgress
        var updRows = await _dbContext.Database.ExecuteSqlRawAsync(
            "UPDATE escrow.transactions SET \"Status\" = {0}, \"UpdatedAt\" = {1} WHERE \"Id\" = {2} AND \"Status\" = {3}",
            (int)TransactionStatus.InProgress, now, id, (int)TransactionStatus.Funded);

        if (updRows == 0)
        {
            _logger.LogWarning("[MOCK] Transaction {Id} not in Funded status for dispatch (may already be InProgress)", id);
            // Continue — might be a re-dispatch attempt
        }

        await InsertEventAsync(id, (int)TransactionStatus.Funded, (int)TransactionStatus.InProgress, sellerId, now);

        _logger.LogInformation("[MOCK] Dispatched transaction {Ref} ({Id}) — delivery={DelId}", reference, id, deliveryId);
        await Notify(id.ToString(), "mock_dispatched", new { id = id.ToString(), status = "InProgress", deliveryId, deliveryPin });
        return Ok(new { message = "Mock dispatch successful", deliveryId, deliveryPin, status = "InProgress" });
    }

    /// <summary>
    /// Confirms delivery using raw SQL — bypasses EF Core tracking.
    /// </summary>
    [HttpPost("{id:guid}/confirm-delivery")]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> ConfirmMockDelivery(Guid id)
    {
        var txn = await LoadTxnAsync(id);
        if (txn is null)
            return BadRequest(new ErrorResponse("Transaction not found", 400));

        var (_, buyerId, _, amount, reference) = txn.Value;
        var now = DateTime.UtcNow;

        // Verify delivery record exists
        if (!await _dbContext.DeliveryRecords.AnyAsync(d => d.TransactionId == id))
            return BadRequest(new ErrorResponse("No delivery record found. Submit dispatch first.", 400));

        // UPDATE delivery record to DeliveryConfirmed
        var delRows = await _dbContext.Database.ExecuteSqlRawAsync(
            "UPDATE escrow.delivery_records SET \"Status\" = {0}, \"ConfirmedAt\" = {1}, \"UpdatedAt\" = {1} WHERE \"TransactionId\" = {2} AND \"Status\" IN ({3}, {4})",
            (int)DeliveryStatus.DeliveryConfirmed, now, id,
            (int)DeliveryStatus.DispatchPinIssued, (int)DeliveryStatus.DispatchSubmitted);

        if (delRows == 0)
            return BadRequest(new ErrorResponse("Cannot confirm delivery in current state", 400));

        // UPDATE transaction to Delivered
        var updRows = await _dbContext.Database.ExecuteSqlRawAsync(
            "UPDATE escrow.transactions SET \"Status\" = {0}, \"DeliveredAt\" = {1}, \"UpdatedAt\" = {1} WHERE \"Id\" = {2} AND \"Status\" = {3}",
            (int)TransactionStatus.Delivered, now, id, (int)TransactionStatus.InProgress);

        if (updRows == 0)
            return BadRequest(new ErrorResponse("Cannot confirm delivery: transaction not in InProgress status", 400));

        await InsertEventAsync(id, (int)TransactionStatus.InProgress, (int)TransactionStatus.Delivered, buyerId, now);

        _logger.LogInformation("[MOCK] Delivery confirmed for transaction {Ref} ({Id})", reference, id);
        await Notify(id.ToString(), "mock_delivered", new { id = id.ToString(), status = "Delivered" });
        return Ok(new { message = "Delivery confirmed (mock)", status = "Delivered" });
    }

    /// <summary>
    /// Releases funds using raw SQL. Bypasses EF Core tracking entirely.
    /// </summary>
    [HttpPost("{id:guid}/release")]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> ReleaseMockFunds(Guid id)
    {
        var txn = await LoadTxnAsync(id);
        if (txn is null)
            return BadRequest(new ErrorResponse("Transaction not found", 400));

        var (_, _, sellerId, amount, reference) = txn.Value;
        var now = DateTime.UtcNow;
        var settlementRef = $"MOCK-RLS-{now:yyyyMMddHHmmss}";

        var rows = await _dbContext.Database.ExecuteSqlRawAsync(
            "UPDATE escrow.transactions SET \"Status\" = {0}, \"ReleasedAt\" = {1}, \"PayoutTransferRef\" = {2}, \"PayoutInitiatedAt\" = {1}, \"PayoutSettledAt\" = {1}, \"UpdatedAt\" = {1} WHERE \"Id\" = {3} AND \"Status\" = {4}",
            (int)TransactionStatus.PayoutSettled, now, settlementRef, id, (int)TransactionStatus.Delivered);

        if (rows == 0)
            return BadRequest(new ErrorResponse("Transaction not found or not in Delivered status", 400));

        await InsertEventAsync(id, (int)TransactionStatus.Delivered, (int)TransactionStatus.Released, sellerId, now);
        var releaseKobo = (long)(amount * 100);
        await InsertLedgerAsync(id, (int)LedgerEntryType.Release, -releaseKobo, 0, sellerId, "Mock fund release", now);

        _logger.LogInformation("[MOCK] Released funds for transaction {Ref} ({Id})", reference, id);
        await Notify(id.ToString(), "mock_released", new { id = id.ToString(), status = "Released", reference });
        return Ok(new { message = "Mock release successful", id = id.ToString(), status = "Released", settlementRef });
    }

    /// <summary>
    /// Opens a dispute using raw SQL.
    /// </summary>
    [HttpPost("{id:guid}/dispute")]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> DisputeMockTransaction(Guid id)
    {
        var txn = await LoadTxnAsync(id);
        if (txn is null)
            return BadRequest(new ErrorResponse("Transaction not found", 400));

        var disputeId = Guid.NewGuid();
        var now = DateTime.UtcNow;

        var rows = await _dbContext.Database.ExecuteSqlRawAsync(
            "UPDATE escrow.transactions SET \"Status\" = {0}, \"DisputeId\" = {1}, \"UpdatedAt\" = {2} WHERE \"Id\" = {3} AND \"Status\" IN ({4}, {5})",
            (int)TransactionStatus.Disputed, disputeId, now, id,
            (int)TransactionStatus.Funded, (int)TransactionStatus.Delivered);

        if (rows == 0)
            return BadRequest(new ErrorResponse("Transaction not found or cannot be disputed", 400));

        await InsertEventAsync(id, (int)TransactionStatus.Funded, (int)TransactionStatus.Disputed, txn.Value.buyerId, now);

        _logger.LogInformation("[MOCK] Disputed transaction {Ref} ({Id}) — disputeId={DisputeId}", txn.Value.reference, id, disputeId);
        await Notify(id.ToString(), "mock_disputed", new { id = id.ToString(), status = "Disputed", disputeId });
        return Ok(new { message = "Mock dispute opened", id = id.ToString(), status = "Disputed", disputeId });
    }

    /// <summary>
    /// Auto-resolves a dispute (mock admin action).
    /// </summary>
    [HttpPost("{id:guid}/resolve-dispute")]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> ResolveMockDispute(Guid id, [FromBody] MockResolveRequest request)
    {
        var txn = await LoadTxnAsync(id);
        if (txn is null)
            return BadRequest(new ErrorResponse("Transaction not found", 400));

        // Get the dispute ID from the transaction
        Guid? disputeId;
        await using (var cmd = _dbContext.Database.GetDbConnection().CreateCommand())
        {
            cmd.CommandText = "SELECT \"DisputeId\" FROM escrow.transactions WHERE \"Id\" = @id";
            var p = cmd.CreateParameter();
            p.ParameterName = "id";
            p.Value = id;
            cmd.Parameters.Add(p);
            await _dbContext.Database.OpenConnectionAsync();
            try
            {
                var result = await cmd.ExecuteScalarAsync();
                disputeId = result is DBNull or null ? null : (Guid)result;
            }
            finally
            {
                await _dbContext.Database.CloseConnectionAsync();
            }
        }

        if (disputeId is null || disputeId == Guid.Empty)
            return BadRequest(new ErrorResponse("No active dispute on this transaction", 400));

        var resolution = request.InFavorOf ?? "buyer";
        var isFavorBuyer = resolution.Equals("buyer", StringComparison.OrdinalIgnoreCase);

        try
        {
            var resolveCmd = new ResolveDisputeCommand(
                disputeId.Value,
                Guid.Empty,
                isFavorBuyer
                    ? "Resolved in buyer's favor — refund initiated (mock)"
                    : "Resolved in seller's favor — funds released (mock)",
                DisputeSeverity.MinorQualityComplaint,
                isFavorBuyer ? FaultParty.SellerFault : FaultParty.BuyerRemorse,
                "Auto-resolved by mock flow");

            var disputeResult = await _disputeService.ResolveDisputeAsync(resolveCmd);
            if (disputeResult.IsFailure)
                return BadRequest(new ErrorResponse(disputeResult.Error!, 400));

            // Update transaction status via raw SQL
            var now = DateTime.UtcNow;
            if (isFavorBuyer)
            {
                await _dbContext.Database.ExecuteSqlRawAsync(
                    "UPDATE escrow.transactions SET \"Status\" = {0}, \"RefundedAt\" = {1}, \"UpdatedAt\" = {1} WHERE \"Id\" = {2}",
                    (int)TransactionStatus.Refunded, now, id);

                await InsertEventAsync(id, (int)TransactionStatus.Disputed, (int)TransactionStatus.Refunded, txn.Value.buyerId, now);
                var refundKobo = (long)(txn.Value.amount * 100);
                await InsertLedgerAsync(id, (int)LedgerEntryType.Refund, -refundKobo, -refundKobo, txn.Value.buyerId,
                    "Mock refund after dispute resolution", now);
            }
            else
            {
                var settlementRef = $"MOCK-RES-{now:yyyyMMddHHmmss}";
                await _dbContext.Database.ExecuteSqlRawAsync(
                    "UPDATE escrow.transactions SET \"Status\" = {0}, \"ReleasedAt\" = {1}, \"PayoutTransferRef\" = {2}, \"PayoutInitiatedAt\" = {1}, \"PayoutSettledAt\" = {1}, \"UpdatedAt\" = {1} WHERE \"Id\" = {3}",
                    (int)TransactionStatus.PayoutSettled, now, settlementRef, id);

                await InsertEventAsync(id, (int)TransactionStatus.Disputed, (int)TransactionStatus.Released, txn.Value.sellerId, now);
            }

            await Notify(id.ToString(), "mock_dispute_resolved",
                new { disputeId, resolution, status = isFavorBuyer ? "Refunded" : "Released" });
            return Ok(new { message = $"Dispute resolved in {resolution}'s favor", disputeId, resolution });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to auto-resolve dispute for transaction {TxnId}", id);
            return BadRequest(new ErrorResponse($"Failed to resolve dispute: {ex.Message}", 400));
        }
    }

    /// <summary>
    /// Processes a refund using raw SQL.
    /// </summary>
    [HttpPost("{id:guid}/refund")]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> RefundMockTransaction(Guid id)
    {
        try
        {
            var txn = await LoadTxnAsync(id);
            if (txn is null)
                return BadRequest(new ErrorResponse("Transaction not found", 400));

            var (_, buyerId, _, amount, reference) = txn.Value;
            var now = DateTime.UtcNow;

            var rows = await _dbContext.Database.ExecuteSqlRawAsync(
                "UPDATE escrow.transactions SET \"Status\" = {0}, \"RefundedAt\" = {1}, \"UpdatedAt\" = {1} WHERE \"Id\" = {2} AND \"Status\" IN ({3}, {4})",
                (int)TransactionStatus.Refunded, now, id,
                (int)TransactionStatus.Disputed, (int)TransactionStatus.Funded);

            if (rows == 0)
                return BadRequest(new ErrorResponse("Transaction not found or not in a refundable status", 400));

            await InsertEventAsync(id, (int)TransactionStatus.Disputed, (int)TransactionStatus.Refunded, buyerId, now);
            var refundKobo = (long)(amount * 100);
            var refundRef = $"MOCK-REF-{now:yyyyMMddHHmmss}";
            await InsertLedgerAsync(id, (int)LedgerEntryType.Refund, -refundKobo, -refundKobo, buyerId, "Mock refund", now);

            await Notify(id.ToString(), "mock_refunded",
                new { id = id.ToString(), status = "Refunded", refundRef });
            return Ok(new { message = "Refund processed successfully (mock)", refundRef });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to process mock refund for transaction {TxnId}", id);
            return BadRequest(new ErrorResponse($"Failed to process refund: {ex.Message}", 400));
        }
    }

    /// <summary>
    /// Submits a mock return dispatch.
    /// </summary>
    [HttpPost("{id:guid}/return")]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> ReturnMockTransaction(Guid id)
    {
        var userId = GetUserId();

        // WarningDisplayed is deliberately left at its default of false. This endpoint
        // fabricates a return dispatch from thin air — no warning was ever shown, so claiming
        // otherwise would put a false audit record in the table. The mock data is meant to
        // prove the flow works, not to impersonate a seller who read a disclosure.
        var command = new SubmitReturnDispatchCommand(
            id, userId,
            "Chioma Okafor (Mock Return Rider)", "08059876543",
            null,
            "https://placehold.co/400x300?text=Mock+Return+Photo",
            DateTime.UtcNow);

        var result = await _deliveryService.SubmitReturnDispatchAsync(command);
        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        await Notify(id.ToString(), "mock_return_submitted", result.Value!);
        return Ok(result.Value);
    }

    /// <summary>
    /// Confirms return receipt with mock PIN.
    /// </summary>
    [HttpPost("{id:guid}/confirm-return")]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> ConfirmMockReturn(Guid id)
    {
        var userId = GetUserId();

        // Both halves, deliberately. This endpoint stands in for the buyer confirming the
        // return over the IVR call, so it has to read the half the *buyer* would have entered
        // (retPin below) while acting as the seller who will submit it. There is no party for
        // whom the scoped projection is correct here, which is exactly why the unscoped method
        // is named rather than folded into the customer path.
        //
        // Reachable only under the mock capability gate; see MockOnlyAttribute.
        var delivery = await _deliveryService.GetDeliveryWithBothPinsAsync(id);
        if (delivery is null)
            return BadRequest(new ErrorResponse("No delivery record found", 400));

        var retPin = delivery.BuyerPin ?? "000000";
        var result = await _deliveryService.ConfirmReturnReceiptByPinAsync(
            new ConfirmReturnReceiptByPinCommand(id, userId, retPin));

        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        await Notify(id.ToString(), "mock_return_confirmed", result.Value!);
        return Ok(new { message = "Return confirmed successfully (mock)" });
    }

    /// <summary>
    /// Runs the complete mock end-to-end flow in one request — all raw SQL.
    /// </summary>
    [HttpPost("run-all")]
    [RequireRole("Seller")] // Its first step creates an escrow transaction — same seller-only rule as /create.
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> RunAll([FromBody] MockRunAllRequest request)
    {
        var userId = GetUserId();
        var steps = new List<object>();
        var includeDispute = request.IncludeDispute;
        var amount = request.Amount > 0 ? request.Amount : 50000m;

        async Task AddStep(string name, Func<Task<(bool success, object? data, string? error)>> action)
        {
            try
            {
                var (success, data, error) = await action();
                steps.Add(new { step = name, success, data, error });
            }
            catch (Exception ex)
            {
                steps.Add(new { step = name, success = false, data = (object?)null, error = ex.Message });
            }
        }

        // Step 1: Create
        Guid? txnId = null;
        string? txnRef = null;
        await AddStep("create", async () =>
        {
            var mockSeller = await EnsureMockUserAsync("mock.seller@payguard.test", "Mock", "Seller", "Seller");
            var mockBuyer = await EnsureMockUserAsync("mock.buyer@payguard.test", "Mock", "Buyer", "Buyer");

            var (buyerId, sellerId) = request.AsBuyer
                ? (userId, mockSeller.Id)
                : (mockBuyer.Id, userId);

            var description = $"[Mock] {request.Description}";
            var txn = new Transaction(buyerId, sellerId, amount, "NGN", description, 14);
            _dbContext.Transactions.Add(txn);
            foreach (var evt in txn.Events)
                _dbContext.Entry(evt).State = EntityState.Added;
            await _dbContext.SaveChangesAsync();
            txnId = txn.Id;
            txnRef = txn.Reference;
            return (true, (object)new { txn.Id, txn.Reference, Status = txn.Status.ToString() }, null);
        });

        if (txnId is null || txnId == Guid.Empty)
            return Ok(new { message = "Flow failed at create step", steps, allSuccessful = false });

        var gTxnId = txnId.Value;

        // Step 2: Fund — raw SQL
        await AddStep("fund", async () =>
        {
            var txn = await LoadTxnAsync(gTxnId);
            if (txn is null) return (false, null, "Transaction not found");

            var now = DateTime.UtcNow;
            var rows = await _dbContext.Database.ExecuteSqlRawAsync(
                "UPDATE escrow.transactions SET \"Status\" = {0}, \"FundedAt\" = {1}, \"UpdatedAt\" = {1} WHERE \"Id\" = {2} AND \"Status\" = {3}",
                (int)TransactionStatus.Funded, now, gTxnId, (int)TransactionStatus.AwaitingFunding);

            if (rows == 0) return (false, null, "Transaction not found or already funded");

            await InsertEventAsync(gTxnId, (int)TransactionStatus.AwaitingFunding, (int)TransactionStatus.Funded, txn.Value.buyerId, now);
            var fundingKobo = (long)(amount * 100);
            await InsertLedgerAsync(gTxnId, (int)LedgerEntryType.Funding, fundingKobo, fundingKobo, txn.Value.buyerId, "Mock funding", now);
            return (true, new { status = "Funded" }, null);
        });

        // Step 3: Dispatch — raw SQL
        await AddStep("dispatch", async () =>
        {
            var txn = await LoadTxnAsync(gTxnId);
            if (txn is null) return (false, null, "Transaction not found");

            var now = DateTime.UtcNow;
            const string deliveryPin = "111111";
            var deliveryId = Guid.NewGuid();

            // Check if delivery record already exists
            if (await _dbContext.DeliveryRecords.AnyAsync(d => d.TransactionId == gTxnId))
                return (false, null, "Delivery already exists");

            await _dbContext.Database.ExecuteSqlRawAsync(@"
                INSERT INTO escrow.delivery_records (
                    ""Id"", ""TransactionId"", ""Status"", ""DispatchType"",
                    ""RiderOrBusName"", ""RiderOrBusPhone"", ""DeliveryPin"",
                    ""HandoffPhotoUrl"", ""HandoffPhotoTakenAt"",
                    ""StillWaitingPings"", ""TransactionAmount"",
                    ""DispatchedAt"", ""InformalAcknowledged"", ""InformalAcknowledgedAt"",
                    ""CreatedAt"", ""UpdatedAt"", ""PinAttemptCount"", ""FlaggedForReview"", ""ReissueCount""
                ) VALUES (
                    {0}, {1}, {2}, {3},
                    {4}, {5}, {6},
                    {7}, {8},
                    {9}, {10},
                    {11}, {12}, {13},
                    {14}, {14}, {15}, {16}, {17}
                )",
                deliveryId, gTxnId, (int)DeliveryStatus.DispatchPinIssued, (int)DispatchType.InformalRider,
                "Emeka Nwosu (Mock Rider)", "08051234569", deliveryPin,
                "https://placehold.co/400x300", now,
                "[]", amount,
                now, true, now,
                now, 0, false, 0);

            await _dbContext.Database.ExecuteSqlRawAsync(
                "UPDATE escrow.transactions SET \"Status\" = {0}, \"UpdatedAt\" = {1} WHERE \"Id\" = {2} AND \"Status\" = {3}",
                (int)TransactionStatus.InProgress, now, gTxnId, (int)TransactionStatus.Funded);

            await InsertEventAsync(gTxnId, (int)TransactionStatus.Funded, (int)TransactionStatus.InProgress, txn.Value.sellerId, now);
            return (true, new { status = "InProgress", deliveryId }, null);
        });

        if (includeDispute)
        {
            // Step 4: Dispute — raw SQL
            await AddStep("dispute", async () =>
            {
                var txn = await LoadTxnAsync(gTxnId);
                if (txn is null) return (false, null, "Transaction not found");

                var disputeId = Guid.NewGuid();
                var now = DateTime.UtcNow;
                var rows = await _dbContext.Database.ExecuteSqlRawAsync(
                    "UPDATE escrow.transactions SET \"Status\" = {0}, \"DisputeId\" = {1}, \"UpdatedAt\" = {2} WHERE \"Id\" = {3} AND \"Status\" IN ({4}, {5})",
                    (int)TransactionStatus.Disputed, disputeId, now, gTxnId,
                    (int)TransactionStatus.Funded, (int)TransactionStatus.Delivered);

                if (rows == 0) return (false, null, "Cannot dispute in current status");

                await InsertEventAsync(gTxnId, (int)TransactionStatus.Funded, (int)TransactionStatus.Disputed, txn.Value.buyerId, now);
                return (true, new { disputeId, status = "Disputed" }, null);
            });

            // Step 5: Resolve — dispute service + raw SQL status update
            await AddStep("resolve", async () =>
            {
                // Get dispute ID
                Guid? disputeId;
                await using (var cmd = _dbContext.Database.GetDbConnection().CreateCommand())
                {
                    cmd.CommandText = "SELECT \"DisputeId\" FROM escrow.transactions WHERE \"Id\" = @id";
                    var p = cmd.CreateParameter();
                    p.ParameterName = "id";
                    p.Value = gTxnId;
                    cmd.Parameters.Add(p);
                    await _dbContext.Database.OpenConnectionAsync();
                    try { disputeId = await cmd.ExecuteScalarAsync() as Guid?; }
                    finally { await _dbContext.Database.CloseConnectionAsync(); }
                }

                if (disputeId is null || disputeId == Guid.Empty)
                    return (false, null, "No active dispute");

                var resolveCmd = new ResolveDisputeCommand(
                    disputeId.Value, Guid.Empty,
                    "Mock auto-resolve in buyer's favor",
                    DisputeSeverity.MinorQualityComplaint, FaultParty.SellerFault,
                    "Auto-resolved by mock flow");
                var result = await _disputeService.ResolveDisputeAsync(resolveCmd);
                if (result.IsFailure) return (false, null, result.Error);

                var txn = await LoadTxnAsync(gTxnId);
                if (txn is null) return (false, null, "Transaction not found");

                var now = DateTime.UtcNow;
                await _dbContext.Database.ExecuteSqlRawAsync(
                    "UPDATE escrow.transactions SET \"Status\" = {0}, \"RefundedAt\" = {1}, \"UpdatedAt\" = {1} WHERE \"Id\" = {2}",
                    (int)TransactionStatus.Refunded, now, gTxnId);

                await InsertEventAsync(gTxnId, (int)TransactionStatus.Disputed, (int)TransactionStatus.Refunded, txn.Value.buyerId, now);
                return (true, new { status = "Refunded" }, null);
            });

            // Step 6: Refund — raw SQL
            await AddStep("refund", async () =>
            {
                var txn = await LoadTxnAsync(gTxnId);
                if (txn is null) return (false, null, "Transaction not found");

                var now = DateTime.UtcNow;
                await _dbContext.Database.ExecuteSqlRawAsync(
                    "UPDATE escrow.transactions SET \"Status\" = {0}, \"RefundedAt\" = {1}, \"UpdatedAt\" = {1} WHERE \"Id\" = {2}",
                    (int)TransactionStatus.Refunded, now, gTxnId);

                var refundKobo = (long)(amount * 100);
                await InsertLedgerAsync(gTxnId, (int)LedgerEntryType.Refund, -refundKobo, -refundKobo, txn.Value.buyerId, "Mock refund", now);
                return (true, new { status = "Refunded", refundRef = $"MOCK-REF-{now:yyyyMMddHHmmss}" }, null);
            });
        }
        else
        {
            // Happy path: confirm-delivery → release
            await AddStep("confirm-delivery", async () =>
            {
                var txn = await LoadTxnAsync(gTxnId);
                if (txn is null) return (false, null, "Transaction not found");

                var now = DateTime.UtcNow;

                var deliveryExists = await _dbContext.DeliveryRecords
                    .AnyAsync(d => d.TransactionId == gTxnId);
                if (!deliveryExists) return (false, null, "No delivery record");

                await _dbContext.Database.ExecuteSqlRawAsync(
                    "UPDATE escrow.delivery_records SET \"Status\" = {0}, \"ConfirmedAt\" = {1}, \"UpdatedAt\" = {1} WHERE \"TransactionId\" = {2} AND \"Status\" IN ({3}, {4})",
                    (int)DeliveryStatus.DeliveryConfirmed, now, gTxnId,
                    (int)DeliveryStatus.DispatchPinIssued, (int)DeliveryStatus.DispatchSubmitted);

                var upd = await _dbContext.Database.ExecuteSqlRawAsync(
                    "UPDATE escrow.transactions SET \"Status\" = {0}, \"DeliveredAt\" = {1}, \"UpdatedAt\" = {1} WHERE \"Id\" = {2} AND \"Status\" = {3}",
                    (int)TransactionStatus.Delivered, now, gTxnId, (int)TransactionStatus.InProgress);

                if (upd == 0) return (false, null, "Transaction not in InProgress status");

                await InsertEventAsync(gTxnId, (int)TransactionStatus.InProgress, (int)TransactionStatus.Delivered, txn.Value.buyerId, now);
                return (true, new { status = "Delivered" }, null);
            });

            // Release — raw SQL
            await AddStep("release", async () =>
            {
                var txn = await LoadTxnAsync(gTxnId);
                if (txn is null) return (false, null, "Transaction not found");

                var now = DateTime.UtcNow;
                var settlementRef = $"MOCK-RUN-{now:yyyyMMddHHmmss}";
                var rows = await _dbContext.Database.ExecuteSqlRawAsync(
                    "UPDATE escrow.transactions SET \"Status\" = {0}, \"ReleasedAt\" = {1}, \"PayoutTransferRef\" = {2}, \"PayoutInitiatedAt\" = {1}, \"PayoutSettledAt\" = {1}, \"UpdatedAt\" = {1} WHERE \"Id\" = {3} AND \"Status\" = {4}",
                    (int)TransactionStatus.PayoutSettled, now, settlementRef, gTxnId, (int)TransactionStatus.Delivered);

                if (rows == 0) return (false, null, "Transaction not in Delivered status");

                await InsertEventAsync(gTxnId, (int)TransactionStatus.Delivered, (int)TransactionStatus.Released, txn.Value.sellerId, now);
                var releaseKobo = (long)(amount * 100);
                await InsertLedgerAsync(gTxnId, (int)LedgerEntryType.Release, -releaseKobo, 0, txn.Value.sellerId, "Mock fund release", now);
                return (true, new { status = "Released", settlementRef }, null);
            });
        }

        var allSuccessful = steps.All(s => (bool?)s.GetType().GetProperty("success")?.GetValue(s) ?? false);
        return Ok(new
        {
            message = includeDispute ? "Complete mock flow with dispute executed" : "Complete mock flow executed",
            transactionId = gTxnId,
            reference = txnRef,
            steps,
            allSuccessful,
        });
    }

    // ── Raw SQL Helpers ─────────────────────────────────────────────

    private Task InsertEventAsync(Guid txnId, int fromStatus, int toStatus, Guid actorId, DateTime now)
        => _dbContext.Database.ExecuteSqlRawAsync(
            "INSERT INTO escrow.transaction_events (\"Id\", \"TransactionId\", \"FromStatus\", \"ToStatus\", \"ActorId\", \"CreatedAt\", \"UpdatedAt\") " +
            "VALUES (gen_random_uuid(), {0}, {1}, {2}, {3}, {4}, {4})",
            txnId, fromStatus, toStatus, actorId, now);

    private Task InsertLedgerAsync(Guid txnId, int entryType, long amountKobo, long balanceKobo, Guid actorId, string reason, DateTime now)
        => _dbContext.Database.ExecuteSqlRawAsync(
            "INSERT INTO escrow.ledger_entries (\"Id\", \"TransactionId\", \"EntryType\", \"AmountKobo\", \"BalanceKobo\", \"ActorId\", \"Reason\", \"CreatedAt\", \"UpdatedAt\") " +
            "VALUES (gen_random_uuid(), {0}, {1}, {2}, {3}, {4}, {5}, {6}, {6})",
            txnId, entryType, amountKobo, balanceKobo, actorId, reason ?? "", now);

    private async Task Notify(string id, string eventType, object data)
    {
        try
        {
            await _hubContext.Clients.Group($"transaction:{id}")
                .SendAsync("TransactionUpdated", new { transactionId = id, eventType, data });
        }
        catch { /* non-critical */ }
    }
}

// ── Request DTOs ──────────────────────────────────────────────

public record MockCreateRequest(
    decimal Amount = 0,
    string? Description = null,
    string? Category = "Mock",
    bool AsBuyer = true
);

public record MockDisputeRequest(
    string? Reason = "Item not as described (mock test)"
);

public record MockResolveRequest(
    string? InFavorOf = "buyer"
);

public record MockRunAllRequest(
    decimal Amount = 0,
    string? Description = "Mock Item — iPhone 14 Pro Max 256GB",
    bool AsBuyer = true,
    bool IncludeDispute = false
);

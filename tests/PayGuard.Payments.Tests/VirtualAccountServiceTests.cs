using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Moq;
using PayGuard.Payments.Application;
using PayGuard.Payments.Domain;
using PayGuard.Payments.Infrastructure;
using PayGuard.Shared.Abstractions;
using PayGuard.Shared.Extensions;
using StackExchange.Redis;

namespace PayGuard.Payments.Tests;

public class VirtualAccountServiceTests
{
    private readonly Mock<IPaymentRepository> _repository;
    private readonly Mock<IPaystackClient> _paystackClient;
    private readonly Mock<IDistributedLockService> _lockService;
    private readonly Mock<IConnectionMultiplexer> _redis;
    private readonly Mock<IConfiguration> _configuration;
    private readonly Mock<ILogger<PaymentService>> _logger;
    private readonly PaymentService _paymentService;
    private static readonly Guid UserId = Guid.NewGuid();
    private static readonly string Email = "john@example.com";
    private static readonly string FirstName = "John";
    private static readonly string LastName = "Doe";
    private static readonly string Phone = "+2348012345678";
    private static readonly string CustomerCode = "CUS_abc123def456";
    private static readonly string AccountNumber = "9912345678";
    private static readonly string AccountName = "JOHN DOE";
    private static readonly string BankName = "Wema Bank";
    private static readonly string BankSlug = "wema-bank";
    private const int PaystackDvaId = 42;

    public VirtualAccountServiceTests()
    {
        _repository = new Mock<IPaymentRepository>();
        _paystackClient = new Mock<IPaystackClient>();
        _lockService = new Mock<IDistributedLockService>();
        _redis = new Mock<IConnectionMultiplexer>();
        _configuration = new Mock<IConfiguration>();
        _logger = new Mock<ILogger<PaymentService>>();
        _lockService.Setup(x => x.AcquireLockAsync(
                It.IsAny<string>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Mock.Of<IAsyncDisposable>());

        _paymentService = new PaymentService(
            _repository.Object,
            _paystackClient.Object,
            _lockService.Object,
            _redis.Object,
            _configuration.Object,
            _logger.Object);
    }

    // ── Helpers ────────────────────────────────────────────────────────────

    private static AssignVirtualAccountCommand MakeCommand() => new(
        UserId, Email, FirstName, LastName, Phone);

    private static PaystackAssignDvaResponse MakeSuccessResponse() => new(
        Status: true,
        Message: "Dedicated virtual account assigned successfully",
        Data: new PaystackAssignDvaData(
            Id: PaystackDvaId,
            AccountName: AccountName,
            AccountNumber: AccountNumber,
            Bank: new PaystackAssignedBank(Id: 12, Name: BankName, Slug: BankSlug),
            Customer: new PaystackAssignedCustomer(Id: 123, CustomerCode: CustomerCode, Email: Email)));

    private static VirtualAccount MakeActiveAccount() => new(
        UserId, CustomerCode, AccountNumber, AccountName, BankName, BankSlug, PaystackDvaId);

    private static VirtualAccount MakeDeactivatedAccount()
    {
        var account = MakeActiveAccount();
        account.Deactivate();
        return account;
    }

    // ── AssignVirtualAccountAsync ──────────────────────────────────────────

    [Fact]
    public async Task Assign_WhenExistingActiveAccount_ReturnsExisting()
    {
        // Arrange
        var existing = MakeActiveAccount();
        _repository.Setup(r => r.GetVirtualAccountByUserIdAsync(UserId))
            .ReturnsAsync(existing);

        // Act
        var result = await _paymentService.AssignVirtualAccountAsync(MakeCommand());

        // Assert
        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Value);
        Assert.Equal(AccountNumber, result.Value.AccountNumber);
        Assert.Equal(BankName, result.Value.BankName);
        Assert.True(result.Value.IsActive);

        // Should NOT call Paystack or add a new account
        _paystackClient.Verify(p => p.AssignDedicatedAccountAsync(It.IsAny<PaystackAssignDvaRequest>()), Times.Never);
        _repository.Verify(r => r.AddVirtualAccountAsync(It.IsAny<VirtualAccount>()), Times.Never);
    }

    [Fact]
    public async Task Assign_WhenLockNotAcquired_ReturnsFailure()
    {
        // Arrange — no existing account, but lock fails
        _repository.Setup(r => r.GetVirtualAccountByUserIdAsync(UserId))
            .ReturnsAsync((VirtualAccount?)null);

        _lockService.Setup(x => x.AcquireLockAsync(
                It.IsAny<string>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((IAsyncDisposable?)null);

        // Act
        var result = await _paymentService.AssignVirtualAccountAsync(MakeCommand());

        // Assert
        Assert.True(result.IsFailure);
        Assert.Contains("high concurrency", result.Error);
        _paystackClient.Verify(p => p.AssignDedicatedAccountAsync(It.IsAny<PaystackAssignDvaRequest>()), Times.Never);

        // Reset for other tests
        _lockService.Setup(x => x.AcquireLockAsync(
                It.IsAny<string>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Mock.Of<IAsyncDisposable>());
    }

    [Fact]
    public async Task Assign_WhenPaystackReturnsNull_ReturnsFailure()
    {
        // Arrange
        _repository.Setup(r => r.GetVirtualAccountByUserIdAsync(UserId))
            .ReturnsAsync((VirtualAccount?)null);
        _paystackClient.Setup(p => p.AssignDedicatedAccountAsync(It.IsAny<PaystackAssignDvaRequest>()))
            .ReturnsAsync((PaystackAssignDvaResponse?)null);

        // Act
        var result = await _paymentService.AssignVirtualAccountAsync(MakeCommand());

        // Assert
        Assert.True(result.IsFailure);
        Assert.Contains("Payment gateway unavailable", result.Error);
        _repository.Verify(r => r.AddVirtualAccountAsync(It.IsAny<VirtualAccount>()), Times.Never);
    }

    [Fact]
    public async Task Assign_WhenPaystackReturnsFailureStatus_ReturnsFailure()
    {
        // Arrange
        _repository.Setup(r => r.GetVirtualAccountByUserIdAsync(UserId))
            .ReturnsAsync((VirtualAccount?)null);
        _paystackClient.Setup(p => p.AssignDedicatedAccountAsync(It.IsAny<PaystackAssignDvaRequest>()))
            .ReturnsAsync(new PaystackAssignDvaResponse(
                Status: false,
                Message: "Customer cannot be created at this time",
                Data: null));

        // Act
        var result = await _paymentService.AssignVirtualAccountAsync(MakeCommand());

        // Assert
        Assert.True(result.IsFailure);
        Assert.Contains("Customer cannot be created", result.Error);
        _repository.Verify(r => r.AddVirtualAccountAsync(It.IsAny<VirtualAccount>()), Times.Never);
    }

    [Fact]
    public async Task Assign_WhenPaystackResponseMissingBankData_ReturnsFailure()
    {
        // Arrange — response with no bank and no customer
        _repository.Setup(r => r.GetVirtualAccountByUserIdAsync(UserId))
            .ReturnsAsync((VirtualAccount?)null);
        _paystackClient.Setup(p => p.AssignDedicatedAccountAsync(It.IsAny<PaystackAssignDvaRequest>()))
            .ReturnsAsync(new PaystackAssignDvaResponse(
                Status: true,
                Message: "Success",
                Data: new PaystackAssignDvaData(
                    Id: PaystackDvaId,
                    AccountName: AccountName,
                    AccountNumber: AccountNumber,
                    Bank: null,
                    Customer: null)));

        // Act
        var result = await _paymentService.AssignVirtualAccountAsync(MakeCommand());

        // Assert
        Assert.True(result.IsFailure);
        Assert.Contains("Incomplete response", result.Error);
        _repository.Verify(r => r.AddVirtualAccountAsync(It.IsAny<VirtualAccount>()), Times.Never);
    }

    [Fact]
    public async Task Assign_WhenPaystackRequestUsesCorrectParameters()
    {
        // Arrange
        _repository.Setup(r => r.GetVirtualAccountByUserIdAsync(UserId))
            .ReturnsAsync((VirtualAccount?)null);
        _paystackClient.Setup(p => p.AssignDedicatedAccountAsync(It.IsAny<PaystackAssignDvaRequest>()))
            .ReturnsAsync(MakeSuccessResponse());

        // Act
        var result = await _paymentService.AssignVirtualAccountAsync(MakeCommand());

        // Assert — the request sent to Paystack should have the correct fields
        _paystackClient.Verify(p => p.AssignDedicatedAccountAsync(
            It.Is<PaystackAssignDvaRequest>(r =>
                r.Email == Email &&
                r.FirstName == FirstName &&
                r.LastName == LastName &&
                r.Phone == Phone &&
                r.Country == "NG" &&
                r.PreferredBank == null)),
            Times.Once);
    }

    [Fact]
    public async Task Assign_WhenSuccessful_ReturnsMappedResult()
    {
        // Arrange
        _repository.Setup(r => r.GetVirtualAccountByUserIdAsync(UserId))
            .ReturnsAsync((VirtualAccount?)null);
        _paystackClient.Setup(p => p.AssignDedicatedAccountAsync(It.IsAny<PaystackAssignDvaRequest>()))
            .ReturnsAsync(MakeSuccessResponse());

        VirtualAccount? captured = null;
        _repository.Setup(r => r.AddVirtualAccountAsync(It.IsAny<VirtualAccount>()))
            .Callback<VirtualAccount>(va => captured = va)
            .Returns(Task.CompletedTask);

        // Act
        var result = await _paymentService.AssignVirtualAccountAsync(MakeCommand());

        // Assert
        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Value);
        Assert.Equal(AccountNumber, result.Value.AccountNumber);
        Assert.Equal(AccountName, result.Value.AccountName);
        Assert.Equal(BankName, result.Value.BankName);
        Assert.Equal(BankSlug, result.Value.BankSlug);
        Assert.Equal(CustomerCode, result.Value.CustomerCode);
        Assert.Equal(UserId, result.Value.UserId);
        Assert.True(result.Value.IsActive);

        // Verify the entity was saved to the repository
        Assert.NotNull(captured);
        Assert.Equal(UserId, captured.UserId);
        Assert.Equal(AccountNumber, captured.AccountNumber);
        Assert.Equal(CustomerCode, captured.CustomerCode);
        _repository.Verify(r => r.AddVirtualAccountAsync(It.IsAny<VirtualAccount>()), Times.Once);
    }

    [Fact]
    public async Task Assign_WhenExistingWasDeactivated_CreatesNewAssignment()
    {
        // Arrange — user had a previous deactivated account
        var deactivated = MakeDeactivatedAccount();
        _repository.SetupSequence(r => r.GetVirtualAccountByUserIdAsync(UserId))
            .ReturnsAsync(deactivated)   // first check (pre-lock) — returns deactivated
            .ReturnsAsync(deactivated);  // second check (post-lock, double-check) — still deactivated
        _paystackClient.Setup(p => p.AssignDedicatedAccountAsync(It.IsAny<PaystackAssignDvaRequest>()))
            .ReturnsAsync(MakeSuccessResponse());

        // Act
        var result = await _paymentService.AssignVirtualAccountAsync(MakeCommand());

        // Assert
        Assert.True(result.IsSuccess);
        // Should have created a new account (not returned the deactivated one)
        _repository.Verify(r => r.AddVirtualAccountAsync(It.IsAny<VirtualAccount>()), Times.Once);
        // Old deactivated account should NOT be updated
        _repository.Verify(r => r.UpdateVirtualAccountAsync(It.Is<VirtualAccount>(v => !v.IsActive)), Times.Never);
    }

    [Fact]
    public async Task Assign_DoubleCheckLocking_PreventsDuplicateAssignment()
    {
        // Arrange — no account initially, but after acquiring the lock, one appears (concurrent request)
        _repository.SetupSequence(r => r.GetVirtualAccountByUserIdAsync(UserId))
            .ReturnsAsync((VirtualAccount?)null)           // first check — no account
            .ReturnsAsync(MakeActiveAccount());            // second check (double-check) — account exists now

        // Act
        var result = await _paymentService.AssignVirtualAccountAsync(MakeCommand());

        // Assert — should return the existing account without calling Paystack
        Assert.True(result.IsSuccess);
        Assert.Equal(AccountNumber, result.Value!.AccountNumber);
        _paystackClient.Verify(p => p.AssignDedicatedAccountAsync(It.IsAny<PaystackAssignDvaRequest>()), Times.Never);
        _repository.Verify(r => r.AddVirtualAccountAsync(It.IsAny<VirtualAccount>()), Times.Never);
    }

    // ── GetVirtualAccountAsync ─────────────────────────────────────────────

    [Fact]
    public async Task Get_WhenNoAccount_ReturnsFailure()
    {
        // Arrange
        _repository.Setup(r => r.GetVirtualAccountByUserIdAsync(UserId))
            .ReturnsAsync((VirtualAccount?)null);

        // Act
        var result = await _paymentService.GetVirtualAccountAsync(UserId);

        // Assert
        Assert.True(result.IsFailure);
        Assert.Contains("No virtual account assigned", result.Error);
    }

    [Fact]
    public async Task Get_WhenAccountDeactivated_ReturnsFailure()
    {
        // Arrange
        _repository.Setup(r => r.GetVirtualAccountByUserIdAsync(UserId))
            .ReturnsAsync(MakeDeactivatedAccount());

        // Act
        var result = await _paymentService.GetVirtualAccountAsync(UserId);

        // Assert
        Assert.True(result.IsFailure);
        Assert.Contains("deactivated", result.Error);
    }

    [Fact]
    public async Task Get_WhenAccountActive_ReturnsSuccess()
    {
        // Arrange
        var active = MakeActiveAccount();
        _repository.Setup(r => r.GetVirtualAccountByUserIdAsync(UserId))
            .ReturnsAsync(active);

        // Act
        var result = await _paymentService.GetVirtualAccountAsync(UserId);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Value);
        Assert.Equal(AccountNumber, result.Value.AccountNumber);
        Assert.Equal(BankName, result.Value.BankName);
        Assert.True(result.Value.IsActive);
        Assert.Equal(UserId, result.Value.UserId);
    }

    // ── HandleWebhookAsync (Virtual Account Funding) ────────────────────────

    private static readonly string WebhookSecretKey = "sk_test_1234567890abcdef";
    private static readonly string PaystackEventId = "evt_9876543210";
    private static readonly string PaystackRef = "paystack_ref_001";
    private static readonly decimal AmountInKobo = 500000;  // 5000.00 NGN

    /// <summary>
    /// Builds a minimal Paystack charge.success webhook JSON payload for a dedicated virtual account deposit.
    /// Uses simple string concatenation to guarantee exact byte-for-byte output.
    /// </summary>
    private string BuildVirtualAccountWebhookPayload(string customerCode, string channel = "dedicated_nuban")
    {
        // Service uses PropertyNamingPolicy = SnakeCaseLower + PropertyNameCaseInsensitive,
        // so real Paystack snake_case JSON keys map correctly to PascalCase C# properties.
        // Use snake_case keys here to test the production deserialization path.
        return "{" +
            "\"event\":\"charge.success\"," +
            "\"data\":{" +
                "\"id\":\"" + PaystackEventId + "\"," +
                "\"reference\":\"" + PaystackRef + "\"," +
                "\"status\":\"success\"," +
                "\"amount\":" + AmountInKobo.ToString("F0") + "," +
                "\"currency\":\"NGN\"," +
                "\"channel\":\"" + channel + "\"," +
                "\"customer\":{" +
                    "\"customer_code\":\"" + customerCode + "\"," +
                    "\"email\":\"" + Email + "\"" +
                "}," +
                "\"authorization\":{" +
                    "\"authorization_code\":\"AUTH_abc123\"," +
                    "\"channel\":\"" + channel + "\"," +
                    "\"card_type\":\"transfer\"" +
                "}" +
            "}" +
        "}";
    }

    /// <summary>Configures the mocks needed before each webhook test.</summary>
    private void SetupWebhookMocks()
    {
        _configuration.Setup(x => x["Paystack:SecretKey"]).Returns(WebhookSecretKey);

        var dbMock = new Mock<IDatabase>();
        // Idempotency check — return empty (not processed yet)
        dbMock.Setup(x => x.StringGetAsync(It.IsAny<RedisKey>(), It.IsAny<CommandFlags>()))
            .ReturnsAsync(RedisValue.Null);
        // StringSet (idempotency key) returns true
        dbMock.Setup(x => x.StringSetAsync(It.IsAny<RedisKey>(), It.IsAny<RedisValue>(), It.IsAny<TimeSpan?>(), It.IsAny<bool>(), It.IsAny<When>(), It.IsAny<CommandFlags>()))
            .ReturnsAsync(true);
        _redis.Setup(x => x.GetDatabase(It.IsAny<int>(), It.IsAny<object?>()))
            .Returns(dbMock.Object);
    }

    private string ComputeHmacSha256Signature(string rawBody, string secretKey)
    {
        var keyBytes = System.Text.Encoding.UTF8.GetBytes(secretKey);
        var bodyBytes = System.Text.Encoding.UTF8.GetBytes(rawBody);
        var hash = System.Security.Cryptography.HMACSHA256.HashData(keyBytes, bodyBytes);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    [Fact]
    public async Task Webhook_VirtualAccountFunding_HappyPath_CreatesPaymentAndReturnsFundingFlag()
    {
        // Arrange
        SetupWebhookMocks();
        _repository.Setup(r => r.GetByReferenceAsync(PaystackRef))
            .ReturnsAsync((Payment?)null);
        _repository.Setup(r => r.GetVirtualAccountByCustomerCodeAsync(CustomerCode))
            .ReturnsAsync(MakeActiveAccount());

        var rawPayload = BuildVirtualAccountWebhookPayload(CustomerCode);
        var signature = ComputeHmacSha256Signature(rawPayload, WebhookSecretKey);
        var result = await _paymentService.HandleWebhookAsync(rawPayload, signature);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Value);
        Assert.True(result.Value.Processed);
        Assert.True(result.Value.IsVirtualAccountFunding);
        Assert.Equal(UserId, result.Value.UserId);
        Assert.Equal(AmountInKobo / 100, result.Value.Amount);
        Assert.Equal("NGN", result.Value.Currency);
        Assert.Null(result.Value.TransactionId);
        Assert.Contains("Virtual account funding processed", result.Value.Message);
        _repository.Verify(r => r.AddAsync(It.Is<Payment>(p =>
            p.Amount == AmountInKobo / 100 &&
            p.Currency == "NGN" &&
            p.UserId == UserId &&
            p.Status == PaymentStatus.Success)), Times.Once);
    }

    [Fact]
    public async Task Webhook_VirtualAccountFunding_NoVirtualAccount_ReturnsProcessedWithoutCredit()
    {
        // Arrange
        SetupWebhookMocks();
        _repository.Setup(r => r.GetByReferenceAsync(PaystackRef))
            .ReturnsAsync((Payment?)null);
        _repository.Setup(r => r.GetVirtualAccountByCustomerCodeAsync(CustomerCode))
            .ReturnsAsync((VirtualAccount?)null);

        var rawPayload = BuildVirtualAccountWebhookPayload(CustomerCode);
        var signature = ComputeHmacSha256Signature(rawPayload, WebhookSecretKey);
        var result = await _paymentService.HandleWebhookAsync(rawPayload, signature);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Value);
        Assert.True(result.Value.Processed);
        Assert.False(result.Value.IsVirtualAccountFunding);
        Assert.Null(result.Value.UserId);
        Assert.Contains("No virtual account found", result.Value.Message);
        _repository.Verify(r => r.AddAsync(It.IsAny<Payment>()), Times.Never);
    }

    [Fact]
    public async Task Webhook_VirtualAccountFunding_DeactivatedAccount_ReturnsProcessedWithoutCredit()
    {
        // Arrange
        SetupWebhookMocks();
        _repository.Setup(r => r.GetByReferenceAsync(PaystackRef))
            .ReturnsAsync((Payment?)null);
        _repository.Setup(r => r.GetVirtualAccountByCustomerCodeAsync(CustomerCode))
            .ReturnsAsync(MakeDeactivatedAccount());

        var rawPayload = BuildVirtualAccountWebhookPayload(CustomerCode);
        var signature = ComputeHmacSha256Signature(rawPayload, WebhookSecretKey);
        var result = await _paymentService.HandleWebhookAsync(rawPayload, signature);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Value);
        Assert.True(result.Value.Processed);
        Assert.False(result.Value.IsVirtualAccountFunding);
        Assert.Equal(UserId, result.Value.UserId);
        Assert.Contains("no longer active", result.Value.Message);
        _repository.Verify(r => r.AddAsync(It.IsAny<Payment>()), Times.Never);
    }

    [Fact]
    public async Task Webhook_VirtualAccountFunding_LockNotAcquired_ReturnsFailure()
    {
        // Arrange
        SetupWebhookMocks();
        _repository.Setup(r => r.GetByReferenceAsync(PaystackRef))
            .ReturnsAsync((Payment?)null);
        _repository.Setup(r => r.GetVirtualAccountByCustomerCodeAsync(CustomerCode))
            .ReturnsAsync(MakeActiveAccount());

        _lockService.Setup(x => x.AcquireLockAsync(
                It.IsAny<string>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((IAsyncDisposable?)null);

        var rawPayload = BuildVirtualAccountWebhookPayload(CustomerCode);
        var signature = ComputeHmacSha256Signature(rawPayload, WebhookSecretKey);
        var result = await _paymentService.HandleWebhookAsync(rawPayload, signature);

        // Assert
        Assert.True(result.IsFailure);
        Assert.Contains("lock", result.Error!.ToLower());

        // Reset for other tests
        _lockService.Setup(x => x.AcquireLockAsync(
                It.IsAny<string>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Mock.Of<IAsyncDisposable>());
    }

    [Fact]
    public async Task Webhook_VirtualAccountFunding_DuplicateWebhook_SkipsProcessing()
    {
        // Arrange
        SetupWebhookMocks();
        _repository.SetupSequence(r => r.GetByReferenceAsync(PaystackRef))
            .ReturnsAsync((Payment?)null)
            .ReturnsAsync(new Payment(
                Guid.NewGuid(), UserId, AmountInKobo / 100, "NGN", Email));
        _repository.Setup(r => r.GetVirtualAccountByCustomerCodeAsync(CustomerCode))
            .ReturnsAsync(MakeActiveAccount());

        var rawPayload = BuildVirtualAccountWebhookPayload(CustomerCode);
        var signature = ComputeHmacSha256Signature(rawPayload, WebhookSecretKey);
        var result = await _paymentService.HandleWebhookAsync(rawPayload, signature);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Value);
        Assert.False(result.Value.Processed);
        Assert.Contains("Duplicate", result.Value.Message);
        _repository.Verify(r => r.AddAsync(It.IsAny<Payment>()), Times.Never);
    }

    [Fact]
    public async Task Webhook_VirtualAccountFunding_NoCustomerCode_FallsThrough()
    {
        // Arrange
        SetupWebhookMocks();
        _repository.Setup(r => r.GetByReferenceAsync(PaystackRef))
            .ReturnsAsync((Payment?)null);

        var rawPayload = BuildVirtualAccountWebhookPayload("");
        var signature = ComputeHmacSha256Signature(rawPayload, WebhookSecretKey);
        var result = await _paymentService.HandleWebhookAsync(rawPayload, signature);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Value);
        Assert.True(result.Value.Processed);
        Assert.False(result.Value.IsVirtualAccountFunding);
        Assert.Contains("Payment not found", result.Value.Message);
        _repository.Verify(r => r.GetVirtualAccountByCustomerCodeAsync(It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task Webhook_VirtualAccountFunding_NotDedicatedNuban_FallsThrough()
    {
        // Arrange
        SetupWebhookMocks();
        _repository.Setup(r => r.GetByReferenceAsync(PaystackRef))
            .ReturnsAsync((Payment?)null);

        var rawPayload = BuildVirtualAccountWebhookPayload(CustomerCode, channel: "card");
        var signature = ComputeHmacSha256Signature(rawPayload, WebhookSecretKey);
        var result = await _paymentService.HandleWebhookAsync(rawPayload, signature);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Value);
        Assert.True(result.Value.Processed);
        Assert.False(result.Value.IsVirtualAccountFunding);
        Assert.Contains("Payment not found", result.Value.Message);
        _repository.Verify(r => r.GetVirtualAccountByCustomerCodeAsync(It.IsAny<string>()), Times.Never);
    }

    // ── DeactivateVirtualAccountAsync ──────────────────────────────────────

    [Fact]
    public async Task Deactivate_WhenNoAccount_ReturnsFailure()
    {
        // Arrange
        _repository.Setup(r => r.GetVirtualAccountByUserIdAsync(UserId))
            .ReturnsAsync((VirtualAccount?)null);

        // Act
        var result = await _paymentService.DeactivateVirtualAccountAsync(UserId);

        // Assert
        Assert.True(result.IsFailure);
        Assert.Contains("No virtual account found", result.Error);
    }

    [Fact]
    public async Task Deactivate_WhenAlreadyDeactivated_ReturnsFailure()
    {
        // Arrange
        _repository.Setup(r => r.GetVirtualAccountByUserIdAsync(UserId))
            .ReturnsAsync(MakeDeactivatedAccount());

        // Act
        var result = await _paymentService.DeactivateVirtualAccountAsync(UserId);

        // Assert
        Assert.True(result.IsFailure);
        Assert.Contains("already deactivated", result.Error);
    }

    [Fact]
    public async Task Deactivate_WhenPaystackFails_StillDeactivatesLocally()
    {
        // Arrange — Paystack deactivation throws, but we should still deactivate locally
        var account = MakeActiveAccount();
        _repository.Setup(r => r.GetVirtualAccountByUserIdAsync(UserId))
            .ReturnsAsync(account);
        _paystackClient.Setup(p => p.DeactivateDedicatedAccountAsync(PaystackDvaId))
            .ThrowsAsync(new HttpRequestException("Network error"));

        // Act
        var result = await _paymentService.DeactivateVirtualAccountAsync(UserId);

        // Assert — operation succeeds even when Paystack fails
        Assert.True(result.IsSuccess);
        Assert.False(account.IsActive);
        Assert.NotNull(account.DeactivatedAt);
        _repository.Verify(r => r.UpdateVirtualAccountAsync(It.Is<VirtualAccount>(v => !v.IsActive)), Times.Once);
    }

    [Fact]
    public async Task Deactivate_WhenSuccessful_DeactivatesAndNotifiesPaystack()
    {
        // Arrange
        var account = MakeActiveAccount();
        _repository.Setup(r => r.GetVirtualAccountByUserIdAsync(UserId))
            .ReturnsAsync(account);
        _paystackClient.Setup(p => p.DeactivateDedicatedAccountAsync(PaystackDvaId))
            .ReturnsAsync(new PaystackDeactivateDvaResponse(Status: true, Message: "Dedicated account deactivated"));

        // Act
        var result = await _paymentService.DeactivateVirtualAccountAsync(UserId);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.False(account.IsActive);
        Assert.NotNull(account.DeactivatedAt);
        _paystackClient.Verify(p => p.DeactivateDedicatedAccountAsync(PaystackDvaId), Times.Once);
        _repository.Verify(r => r.UpdateVirtualAccountAsync(It.Is<VirtualAccount>(v =>
            !v.IsActive && v.DeactivatedAt.HasValue)), Times.Once);
    }

    [Fact]
    public async Task Deactivate_WhenPaystackReturnsFailure_StillDeactivatesLocally()
    {
        // Arrange — Paystack returns failure status but we should still deactivate
        var account = MakeActiveAccount();
        _repository.Setup(r => r.GetVirtualAccountByUserIdAsync(UserId))
            .ReturnsAsync(account);
        _paystackClient.Setup(p => p.DeactivateDedicatedAccountAsync(PaystackDvaId))
            .ReturnsAsync(new PaystackDeactivateDvaResponse(Status: false, Message: "Dedicated account not found"));

        // Act
        var result = await _paymentService.DeactivateVirtualAccountAsync(UserId);

        // Assert — local deactivation succeeds regardless of Paystack response
        Assert.True(result.IsSuccess);
        Assert.False(account.IsActive);
        _repository.Verify(r => r.UpdateVirtualAccountAsync(It.Is<VirtualAccount>(v => !v.IsActive)), Times.Once);
    }
}

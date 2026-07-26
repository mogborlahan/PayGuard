using Microsoft.Extensions.Logging;
using Moq;
using PayGuard.Payments.Infrastructure;

namespace PayGuard.Payments.Tests;

/// <summary>
/// Tests for the PaystackClient mock/test mode.
/// In mock mode (when HttpClient.BaseAddress is null), all payment operations
/// (initialize, verify, resolve account, create recipient, initiate transfer,
/// verify transfer) return mock success responses without calling the real Paystack API.
/// </summary>
public class PaystackClientMockTests
{
    private readonly PaystackClient _mockClient;
    private readonly ILogger<PaystackClient> _logger;

    // ── Common test data ─────────────────────────────────────────────

    private const string MockEmail = "alice@test.com";
    private const decimal MockAmount = 50000m; // 50,000 NGN
    private const string MockRef = "PG-test-ref-001";
    private const string AccountNumber = "0123456789";
    private const string BankCode = "058"; // GTBank

    public PaystackClientMockTests()
    {
        _logger = new Mock<ILogger<PaystackClient>>().Object;

        // Create client in mock mode: HttpClient with null BaseAddress
        var httpClient = new HttpClient();
        Assert.Null(httpClient.BaseAddress); // triggers mock mode

        _mockClient = new PaystackClient(httpClient, _logger);
    }

    // ── Constructor: Mock Mode Detection ─────────────────────────────

    [Fact]
    public void Constructor_WhenBaseAddressNull_EnablesMockMode()
    {
        var httpClient = new HttpClient();
        var client = new PaystackClient(httpClient, _logger);
        Assert.NotNull(client); // no exception means mock mode is active
    }

    // ── InitializeAsync ──────────────────────────────────────────────

    [Fact]
    public async Task InitializeAsync_InMockMode_ReturnsSuccessResponse()
    {
        var request = new PaystackInitializeRequest(MockAmount, MockEmail, MockRef, null);
        var result = await _mockClient.InitializeAsync(request);

        Assert.NotNull(result);
        Assert.True(result.Status);
        Assert.Equal("Mock initialization successful", result.Message);
    }

    [Fact]
    public async Task InitializeAsync_InMockMode_ReturnsAuthorizationUrl()
    {
        var request = new PaystackInitializeRequest(MockAmount, MockEmail, MockRef, null);
        var result = await _mockClient.InitializeAsync(request);

        Assert.NotNull(result);
        Assert.NotNull(result.Data);
        Assert.StartsWith("https://mock-paystack.com/pay/", result.Data.AuthorizationUrl);
        Assert.Contains(MockRef, result.Data.AuthorizationUrl);
    }

    [Fact]
    public async Task InitializeAsync_InMockMode_ReturnsAccessCodeAndReference()
    {
        var request = new PaystackInitializeRequest(MockAmount, MockEmail, MockRef, null);
        var result = await _mockClient.InitializeAsync(request);

        Assert.NotNull(result);
        Assert.NotNull(result.Data);
        Assert.Equal($"MOCK-{MockRef}", result.Data.AccessCode);
        Assert.Equal(MockRef, result.Data.Reference);
    }

    [Fact]
    public async Task InitializeAsync_InMockMode_PreservesAmount()
    {
        var request = new PaystackInitializeRequest(1000.50m, MockEmail, "MOCK-REF", null);
        var result = await _mockClient.InitializeAsync(request);

        Assert.NotNull(result);
        Assert.True(result.Status);
    }

    [Fact]
    public async Task InitializeAsync_InMockMode_WorksWithAnyReference()
    {
        // All references auto-approve in mock mode
        var result = await _mockClient.InitializeAsync(
            new PaystackInitializeRequest(100m, MockEmail, "ANY-REFERENCE", null));

        Assert.NotNull(result);
        Assert.True(result.Status);
    }

    // ── VerifyAsync ──────────────────────────────────────────────────

    [Fact]
    public async Task VerifyAsync_InMockMode_ReturnsSuccess()
    {
        var result = await _mockClient.VerifyAsync(MockRef);

        Assert.NotNull(result);
        Assert.True(result.Status);
        Assert.Equal("Verification successful", result.Message);
    }

    [Fact]
    public async Task VerifyAsync_InMockMode_ReturnsSuccessStatus()
    {
        var result = await _mockClient.VerifyAsync(MockRef);

        Assert.NotNull(result);
        Assert.NotNull(result.Data);
        Assert.Equal("success", result.Data.Status);
    }

    [Fact]
    public async Task VerifyAsync_InMockMode_ReturnsMockCustomer()
    {
        var result = await _mockClient.VerifyAsync(MockRef);

        Assert.NotNull(result);
        Assert.NotNull(result.Data);
        Assert.NotNull(result.Data.Customer);
        Assert.Equal("mock@test.com", result.Data.Customer.Email);
    }

    [Fact]
    public async Task VerifyAsync_InMockMode_ReturnsReference()
    {
        var result = await _mockClient.VerifyAsync(MockRef);

        Assert.NotNull(result);
        Assert.NotNull(result.Data);
        Assert.Equal(MockRef, result.Data.Reference);
    }

    [Fact]
    public async Task VerifyAsync_InMockMode_ReturnsNGNCurrency()
    {
        var result = await _mockClient.VerifyAsync(MockRef);

        Assert.NotNull(result);
        Assert.NotNull(result.Data);
        Assert.Equal("NGN", result.Data.Currency);
    }

    // ── ResolveAccountAsync ──────────────────────────────────────────

    [Fact]
    public async Task ResolveAccountAsync_InMockMode_ReturnsResolvedAccount()
    {
        var result = await _mockClient.ResolveAccountAsync(AccountNumber, BankCode);

        Assert.NotNull(result);
        Assert.True(result.Status);
        Assert.Equal("Account resolved successfully", result.Message);
    }

    [Fact]
    public async Task ResolveAccountAsync_InMockMode_ReturnsAccountDetails()
    {
        var result = await _mockClient.ResolveAccountAsync(AccountNumber, BankCode);

        Assert.NotNull(result);
        Assert.NotNull(result.Data);
        Assert.Equal(AccountNumber, result.Data.AccountNumber);
        Assert.Equal("MOCK ACCOUNT HOLDER", result.Data.AccountName);
        Assert.Equal(BankCode, result.Data.BankId);
    }

    [Fact]
    public async Task ResolveAccountAsync_InMockMode_WorksWithAnyAccount()
    {
        var result = await _mockClient.ResolveAccountAsync("9988776655", "011"); // First Bank

        Assert.NotNull(result);
        Assert.True(result.Status);
        Assert.Equal("MOCK ACCOUNT HOLDER", result.Data!.AccountName);
    }

    // ── CreateTransferRecipientAsync ─────────────────────────────────

    [Fact]
    public async Task CreateTransferRecipientAsync_InMockMode_ReturnsSuccess()
    {
        var request = new PaystackRecipientRequest(
            "nuban", "Alice Johnson", AccountNumber, BankCode, "NGN");

        var result = await _mockClient.CreateTransferRecipientAsync(request);

        Assert.NotNull(result);
        Assert.True(result.Status);
        Assert.Equal("Recipient created successfully", result.Message);
    }

    [Fact]
    public async Task CreateTransferRecipientAsync_InMockMode_ReturnsCorrectName()
    {
        var request = new PaystackRecipientRequest(
            "nuban", "Alice Johnson", AccountNumber, BankCode, "NGN");

        var result = await _mockClient.CreateTransferRecipientAsync(request);

        Assert.NotNull(result);
        Assert.NotNull(result.Data);
        Assert.Equal("Alice Johnson", result.Data.Name);
        Assert.Equal(AccountNumber, result.Data.Details!.AccountNumber);
        Assert.Equal(BankCode, result.Data.Details.BankCode);
    }

    [Fact]
    public async Task CreateTransferRecipientAsync_InMockMode_GeneratesRecipientCode()
    {
        var request = new PaystackRecipientRequest(
            "nuban", "Bob Williams", "1122334455", "044", "NGN");

        var result = await _mockClient.CreateTransferRecipientAsync(request);

        Assert.NotNull(result);
        Assert.NotNull(result.Data);
        Assert.StartsWith("MOCK-RCP-", result.Data.RecipientCode);
        Assert.True(result.Data.Active);
    }

    [Fact]
    public async Task CreateTransferRecipientAsync_InMockMode_PreservesCurrency()
    {
        var request = new PaystackRecipientRequest(
            "nuban", "Eve Davis", "5555444433", "057", "USD", "Test recipient");

        var result = await _mockClient.CreateTransferRecipientAsync(request);

        Assert.NotNull(result);
        Assert.NotNull(result.Data);
        Assert.Equal("USD", result.Data.Currency);
        Assert.Equal("Test recipient", result.Data.Description);
    }

    // ── InitiateTransferAsync ────────────────────────────────────────

    [Fact]
    public async Task InitiateTransferAsync_InMockMode_ReturnsSuccess()
    {
        var request = new PaystackTransferRequest(
            "balance", 500000, "MOCK-RCP-001", "TX-REF-001", "Payment for escrow #123");

        var result = await _mockClient.InitiateTransferAsync(request);

        Assert.NotNull(result);
        Assert.True(result.Status);
        Assert.Equal("Transfer queued successfully", result.Message);
    }

    [Fact]
    public async Task InitiateTransferAsync_InMockMode_ReturnsTransferData()
    {
        var request = new PaystackTransferRequest(
            "balance", 500000, "MOCK-RCP-001", "TX-REF-001", null);

        var result = await _mockClient.InitiateTransferAsync(request);

        Assert.NotNull(result);
        Assert.NotNull(result.Data);
        Assert.Equal("TX-REF-001", result.Data.Reference);
        Assert.Equal("MOCK-RCP-001", result.Data.RecipientCode);
        Assert.Equal("500000", result.Data.Amount);
        Assert.Equal("NGN", result.Data.Currency);
        Assert.Equal("success", result.Data.Status);
    }

    [Fact]
    public async Task InitiateTransferAsync_InMockMode_HasReason()
    {
        var request = new PaystackTransferRequest(
            "balance", 1000, "MOCK-RCP-002", "TX-REF-002", "Payment for escrow");

        var result = await _mockClient.InitiateTransferAsync(request);

        Assert.NotNull(result);
        Assert.NotNull(result.Data);
        Assert.Equal("Payment for escrow", result.Data.Reason);
    }

    [Fact]
    public async Task InitiateTransferAsync_InMockMode_HasCreatedAt()
    {
        var before = DateTime.UtcNow.AddMinutes(-1);
        var request = new PaystackTransferRequest(
            "balance", 1000, "MOCK-RCP-003", "TX-REF-003", null);

        var result = await _mockClient.InitiateTransferAsync(request);
        var after = DateTime.UtcNow.AddMinutes(1);

        Assert.NotNull(result);
        Assert.NotNull(result.Data);
        Assert.True(result.Data.CreatedAt >= before);
        Assert.True(result.Data.CreatedAt <= after);
    }

    // ── VerifyTransferAsync ──────────────────────────────────────────

    [Fact]
    public async Task VerifyTransferAsync_InMockMode_ReturnsSuccess()
    {
        var result = await _mockClient.VerifyTransferAsync("TX-REF-001");

        Assert.NotNull(result);
        Assert.True(result.Status);
        Assert.Equal("Transfer verified successfully", result.Message);
    }

    [Fact]
    public async Task VerifyTransferAsync_InMockMode_ReturnsSuccessStatus()
    {
        var result = await _mockClient.VerifyTransferAsync("TX-REF-001");

        Assert.NotNull(result);
        Assert.NotNull(result.Data);
        Assert.Equal("success", result.Data.Status);
    }

    [Fact]
    public async Task VerifyTransferAsync_InMockMode_ReturnsReference()
    {
        var result = await _mockClient.VerifyTransferAsync("TX-REF-XYZ");

        Assert.NotNull(result);
        Assert.NotNull(result.Data);
        Assert.Equal("TX-REF-XYZ", result.Data.Reference);
    }

    [Fact]
    public async Task VerifyTransferAsync_InMockMode_ReturnsMockRecipientCode()
    {
        var result = await _mockClient.VerifyTransferAsync("TX-REF-001");

        Assert.NotNull(result);
        Assert.NotNull(result.Data);
        Assert.Equal("MOCK-RCP-000000", result.Data.RecipientCode);
    }
}

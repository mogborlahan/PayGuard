using Microsoft.Extensions.Logging;
using PayGuard.KYC.Infrastructure;

namespace PayGuard.Web.Tests;

/// <summary>
/// Tests for the PremblyIdentityAdapter mock/test mode.
/// In mock mode (secretKey empty or contains "mock"/"test"), known test NINs, BVNs,
/// and phone numbers auto-verify without calling the real Prembly API.
/// Face match also auto-passes for any input.
/// </summary>
public class PremblyIdentityAdapterMockTests
{
    private readonly PremblyIdentityAdapter _adapter;
    private readonly ILogger<PremblyIdentityAdapter> _logger;

    // ── Known Test Profiles ─────────────────────────────────────────

    private static readonly string[] TestNins = ["91234567891", "91234567892", "91234567893", "91234567894", "91234567895"];
    private static readonly string[] TestBvns = ["22123456781", "22123456782", "22123456783", "22123456784", "22123456785"];
    private static readonly string[] TestPhones = ["09012345671", "09012345672", "09012345673", "09012345674", "09012345675"];

    private const string UnknownNin = "99999999999";
    private const string UnknownBvn = "99999999999";

    public PremblyIdentityAdapterMockTests()
    {
        _logger = new Mock<ILogger<PremblyIdentityAdapter>>().Object;

        // Create adapter in mock mode: empty secret key
        _adapter = new PremblyIdentityAdapter(
            new HttpClient(),
            _logger,
            secretKey: string.Empty);
    }

    // ── Mock Mode Detection ─────────────────────────────────────────

    [Fact]
    public void Constructor_WhenSecretKeyEmpty_EnablesMockMode()
    {
        var adapter = new PremblyIdentityAdapter(new HttpClient(), _logger, string.Empty);
        Assert.True(adapter.IsHealthy);
        Assert.Contains("(Mock)", adapter.VendorName);
    }

    [Fact]
    public void Constructor_WhenSecretKeyContainsMock_EnablesMockMode()
    {
        var adapter = new PremblyIdentityAdapter(new HttpClient(), _logger, "mock_key");
        Assert.True(adapter.IsHealthy);
        Assert.Contains("(Mock)", adapter.VendorName);
    }

    [Fact]
    public void Constructor_WhenSecretKeyContainsTest_EnablesMockMode()
    {
        var adapter = new PremblyIdentityAdapter(new HttpClient(), _logger, "test_key");
        Assert.True(adapter.IsHealthy);
        Assert.Contains("(Mock)", adapter.VendorName);
    }

    [Fact]
    public void Constructor_WhenSecretKeyLooksReal_DoesNotEnableMockMode()
    {
        // A realistic-looking secret key that doesn't contain "mock" or "test"
        var adapter = new PremblyIdentityAdapter(
            new HttpClient(), _logger,
            "sk_live_abcdef1234567890abcdef1234567890abcdef");
        // Without a real server, it won't be healthy — but it also won't be in mock mode
        Assert.DoesNotContain("(Mock)", adapter.VendorName);
    }

    // ── IsHealthy ────────────────────────────────────────────────────

    [Fact]
    public void IsHealthy_ReturnsTrueInMockMode()
    {
        Assert.True(_adapter.IsHealthy);
    }

    [Fact]
    public async Task CheckHealthAsync_ReturnsTrueInMockMode()
    {
        var result = await _adapter.CheckHealthAsync();
        Assert.True(result);
    }

    // ── BVN Verification — Known Test BVNs ────────────────────────────

    [Fact]
    public async Task VerifyBvnAsync_KnownBvn_ReturnsVerified()
    {
        var result = await _adapter.VerifyBvnAsync(TestBvns[0]);

        Assert.NotNull(result);
        Assert.True(result.IsVerified);
        Assert.NotNull(result.VerificationReference);
        Assert.StartsWith("MOCK-BVN-", result.VerificationReference);
    }

    [Fact]
    public async Task VerifyBvnAsync_KnownBvn_ReturnsCorrectNames()
    {
        // BVN 22123456781 → Adebayo Okafor (realistic mock profile)
        var result = await _adapter.VerifyBvnAsync("22123456781");

        Assert.NotNull(result);
        Assert.True(result.IsVerified);
        Assert.Equal("Adebayo", result.FirstName);
        Assert.Equal("Okafor", result.LastName);
    }

    [Fact]
    public async Task VerifyBvnAsync_AllFiveTestBvns_AllReturnVerified()
    {
        foreach (var bvn in TestBvns)
        {
            var result = await _adapter.VerifyBvnAsync(bvn);

            Assert.NotNull(result);
            Assert.True(result.IsVerified, $"BVN {bvn} should be verified");
            Assert.NotNull(result.VerificationReference);
        }
    }

    [Fact]
    public async Task VerifyBvnAsync_AllFiveTestBvns_ReturnMatchingNamesPerNIN()
    {
        // The test uses BVN→NIN→Profile mapping (realistic mock profiles)
        var userOne = await _adapter.VerifyBvnAsync("22123456781");
        Assert.Equal("Adebayo", userOne!.FirstName);
        Assert.Equal("Okafor", userOne.LastName);

        var userTwo = await _adapter.VerifyBvnAsync("22123456782");
        Assert.Equal("Chiamaka", userTwo!.FirstName);
        Assert.Equal("Eze", userTwo.LastName);

        var userThree = await _adapter.VerifyBvnAsync("22123456783");
        Assert.Equal("Emeka", userThree!.FirstName);
        Assert.Equal("Okonkwo", userThree.LastName);

        var userFour = await _adapter.VerifyBvnAsync("22123456784");
        Assert.Equal("Funmilayo", userFour!.FirstName);
        Assert.Equal("Balogun", userFour.LastName);

        var userFive = await _adapter.VerifyBvnAsync("22123456785");
        Assert.Equal("Ibrahim", userFive!.FirstName);
        Assert.Equal("Musa", userFive.LastName);
    }

    [Fact]
    public async Task VerifyBvnAsync_UnknownBvn_ReturnsFailure()
    {
        var result = await _adapter.VerifyBvnAsync(UnknownBvn);

        // In mock mode, unknown BVNs still hit the mock path but return null from TryMockBvnVerification
        // which then tries to make a real HTTP call. Since there's no real endpoint configured,
        // it will fail. The important thing is it doesn't auto-pass unknown BVNs.
        Assert.NotNull(result);
        Assert.False(result.IsVerified);
    }

    // ── NIN Verification — Known Test NINs ────────────────────────────

    [Fact]
    public async Task VerifyNinAsync_KnownNin_ReturnsVerified()
    {
        var result = await _adapter.VerifyNinAsync(TestNins[0]);

        Assert.NotNull(result);
        Assert.True(result.IsVerified);
        Assert.NotNull(result.VerificationReference);
        Assert.StartsWith("MOCK-NIN-", result.VerificationReference);
    }

    [Fact]
    public async Task VerifyNinAsync_KnownNin_ReturnsCorrectNames()
    {
        var result = await _adapter.VerifyNinAsync("91234567892"); // Chiamaka Eze

        Assert.NotNull(result);
        Assert.True(result.IsVerified);
        Assert.Equal("Chiamaka", result.FirstName);
        Assert.Equal("Eze", result.LastName);
    }

    [Fact]
    public async Task VerifyNinAsync_AllFiveTestNins_AllReturnVerified()
    {
        foreach (var nin in TestNins)
        {
            var result = await _adapter.VerifyNinAsync(nin);

            Assert.NotNull(result);
            Assert.True(result.IsVerified, $"NIN {nin} should be verified");
            Assert.NotNull(result.VerificationReference);
            Assert.StartsWith("MOCK-NIN-", result.VerificationReference!);
        }
    }

    [Fact]
    public async Task VerifyNinAsync_AllFiveTestNins_ReturnCorrectProfileData()
    {
        var userOne = await _adapter.VerifyNinAsync("91234567891");
        Assert.Equal("Adebayo", userOne!.FirstName);
        Assert.Equal("Okafor", userOne.LastName);
        Assert.Equal("1990-05-15", userOne.DateOfBirth);
        Assert.Equal("09012345671", userOne.PhoneNumber);
        Assert.NotNull(userOne.PhotoUrl);

        var userTwo = await _adapter.VerifyNinAsync("91234567892");
        Assert.Equal("Chiamaka", userTwo!.FirstName);
        Assert.Equal("Eze", userTwo.LastName);
        Assert.Equal("1988-11-22", userTwo.DateOfBirth);
        Assert.Equal("09012345672", userTwo.PhoneNumber);

        var userThree = await _adapter.VerifyNinAsync("91234567893");
        Assert.Equal("Emeka", userThree!.FirstName);
        Assert.Equal("Okonkwo", userThree.LastName);

        var userFour = await _adapter.VerifyNinAsync("91234567894");
        Assert.Equal("Funmilayo", userFour!.FirstName);
        Assert.Equal("Balogun", userFour.LastName);

        var userFive = await _adapter.VerifyNinAsync("91234567895");
        Assert.Equal("Ibrahim", userFive!.FirstName);
        Assert.Equal("Musa", userFive.LastName);
    }

    [Fact]
    public async Task VerifyNinAsync_KnownNin_ReturnsPhotoUrl()
    {
        var result = await _adapter.VerifyNinAsync("91234567891");

        Assert.NotNull(result);
        Assert.NotNull(result.PhotoUrl);
        Assert.Contains("placehold.co", result.PhotoUrl);
    }

    [Fact]
    public async Task VerifyNinAsync_UnknownNin_ReturnsFailure()
    {
        var result = await _adapter.VerifyNinAsync(UnknownNin);

        Assert.NotNull(result);
        Assert.False(result.IsVerified);
    }

    // ── Face Match (auto-passes in mock mode) ─────────────────────────

    [Fact]
    public async Task VerifyFaceMatchAsync_AnyInput_AutoPasses()
    {
        var result = await _adapter.VerifyFaceMatchAsync(
            "https://example.com/selfie.jpg",
            "https://example.com/reference.jpg");

        Assert.NotNull(result);
        Assert.True(result.IsMatch);
        Assert.True(result.ConfidenceScore >= 0.5);
        Assert.NotNull(result.VerificationReference);
        Assert.StartsWith("MOCK-FACE-", result.VerificationReference);
    }

    [Fact]
    public async Task VerifyFaceMatchAsync_ReturnsHighConfidence()
    {
        var result = await _adapter.VerifyFaceMatchAsync(
            "selfie.png",
            "nin_photo.png");

        Assert.NotNull(result);
        Assert.True(result.IsMatch);
        Assert.Equal(0.95, result.ConfidenceScore);
    }

    [Fact]
    public async Task VerifyFaceMatchAsync_WithDifferentUrls_StillPasses()
    {
        // Face match in mock mode auto-passes regardless of what URLs are provided
        var result1 = await _adapter.VerifyFaceMatchAsync(
            "data:image/png;base64,iVBORw0KGgo=",
            "data:image/png;base64,/9j/4AAQ==");

        Assert.NotNull(result1);
        Assert.True(result1.IsMatch);

        var result2 = await _adapter.VerifyFaceMatchAsync(
            "/uploads/selfie-123.jpg",
            "/uploads/nin-photo-456.jpg");

        Assert.NotNull(result2);
        Assert.True(result2.IsMatch);
    }

    [Fact]
    public async Task VerifyFaceMatchAsync_ReturnsNoErrorMessage()
    {
        var result = await _adapter.VerifyFaceMatchAsync("img.jpg", "ref.jpg");

        Assert.NotNull(result);
        Assert.True(result.IsMatch);
        Assert.Null(result.ErrorMessage);
    }

    // ── Combined NIN + Face Verification ──────────────────────────────

    [Fact]
    public async Task VerifyNinWithFaceAsync_KnownNin_ReturnsVerified()
    {
        var result = await _adapter.VerifyNinWithFaceAsync(TestNins[0], "https://example.com/selfie.jpg");

        Assert.NotNull(result);
        Assert.True(result.IsVerified);
        Assert.NotNull(result.VerificationReference);
        Assert.StartsWith("MOCK-NIN-FACE-", result.VerificationReference);
    }

    [Fact]
    public async Task VerifyNinWithFaceAsync_KnownNin_ReturnsCorrectProfileData()
    {
        var userOne = await _adapter.VerifyNinWithFaceAsync("91234567891", "selfie.jpg");
        Assert.Equal("Adebayo", userOne!.FirstName);
        Assert.Equal("Okafor", userOne.LastName);
        Assert.Equal("1990-05-15", userOne.DateOfBirth);
        Assert.Equal("09012345671", userOne.PhoneNumber);
        Assert.Equal("91234567891", userOne.NinNumber);

        var userTwo = await _adapter.VerifyNinWithFaceAsync("91234567892", "selfie.jpg");
        Assert.Equal("Chiamaka", userTwo!.FirstName);
        Assert.Equal("Eze", userTwo.LastName);
        Assert.Equal("1988-11-22", userTwo.DateOfBirth);
    }

    [Fact]
    public async Task VerifyNinWithFaceAsync_AllFiveTestNins_AllReturnVerified()
    {
        foreach (var nin in TestNins)
        {
            var result = await _adapter.VerifyNinWithFaceAsync(nin, "selfie.jpg");

            Assert.NotNull(result);
            Assert.True(result.IsVerified, $"NIN {nin} NIN+Face should be verified");
            Assert.NotNull(result.VerificationReference);
            Assert.StartsWith("MOCK-NIN-FACE-", result.VerificationReference!);
        }
    }

    [Fact]
    public async Task VerifyNinWithFaceAsync_KnownNin_ReturnsHighFaceConfidence()
    {
        var result = await _adapter.VerifyNinWithFaceAsync(TestNins[0], "selfie.jpg");

        Assert.NotNull(result);
        Assert.True(result.FaceMatchConfidence.HasValue);
        Assert.True(result.FaceMatchConfidence!.Value >= 0.5);
    }

    [Fact]
    public async Task VerifyNinWithFaceAsync_UnknownNin_ReturnsFailure()
    {
        var result = await _adapter.VerifyNinWithFaceAsync(UnknownNin, "selfie.jpg");

        Assert.NotNull(result);
        Assert.False(result.IsVerified);
    }

    [Fact]
    public async Task VerifyNinWithFaceAsync_WithDifferentImages_StillPasses()
    {
        // In mock mode, NIN+Face auto-passes regardless of image content
        var result1 = await _adapter.VerifyNinWithFaceAsync(
            "91234567891", "data:image/png;base64,iVBORw0KGgo=");
        Assert.True(result1!.IsVerified);

        var result2 = await _adapter.VerifyNinWithFaceAsync(
            "91234567891", "/uploads/selfie-123.jpg");
        Assert.True(result2!.IsVerified);
    }

    // ── Combined BVN + Face Verification ──────────────────────────────

    [Fact]
    public async Task VerifyBvnWithFaceAsync_KnownBvn_ReturnsVerified()
    {
        var result = await _adapter.VerifyBvnWithFaceAsync(TestBvns[0], "https://example.com/selfie.jpg");

        Assert.NotNull(result);
        Assert.True(result.IsVerified);
        Assert.NotNull(result.VerificationReference);
        Assert.StartsWith("MOCK-BVN-FACE-", result.VerificationReference);
    }

    [Fact]
    public async Task VerifyBvnWithFaceAsync_KnownBvn_ReturnsCorrectProfileData()
    {
        var userOne = await _adapter.VerifyBvnWithFaceAsync("22123456781", "selfie.jpg");
        Assert.Equal("Adebayo", userOne!.FirstName);
        Assert.Equal("Okafor", userOne.LastName);
        Assert.Equal("1990-05-15", userOne.DateOfBirth);
        Assert.Equal("09012345671", userOne.PhoneNumber);
        Assert.Equal("22123456781", userOne.BvnNumber);

        var userTwo = await _adapter.VerifyBvnWithFaceAsync("22123456782", "selfie.jpg");
        Assert.Equal("Chiamaka", userTwo!.FirstName);
        Assert.Equal("Eze", userTwo.LastName);
        Assert.Equal("1988-11-22", userTwo.DateOfBirth);
    }

    [Fact]
    public async Task VerifyBvnWithFaceAsync_AllFiveTestBvns_AllReturnVerified()
    {
        foreach (var bvn in TestBvns)
        {
            var result = await _adapter.VerifyBvnWithFaceAsync(bvn, "selfie.jpg");

            Assert.NotNull(result);
            Assert.True(result.IsVerified, $"BVN {bvn} BVN+Face should be verified");
            Assert.NotNull(result.VerificationReference);
            Assert.StartsWith("MOCK-BVN-FACE-", result.VerificationReference!);
        }
    }

    [Fact]
    public async Task VerifyBvnWithFaceAsync_KnownBvn_ReturnsHighFaceConfidence()
    {
        var result = await _adapter.VerifyBvnWithFaceAsync(TestBvns[0], "selfie.jpg");

        Assert.NotNull(result);
        Assert.True(result.FaceMatchConfidence.HasValue);
        Assert.True(result.FaceMatchConfidence!.Value >= 0.5);
    }

    [Fact]
    public async Task VerifyBvnWithFaceAsync_UnknownBvn_ReturnsFailure()
    {
        var result = await _adapter.VerifyBvnWithFaceAsync(UnknownBvn, "selfie.jpg");

        Assert.NotNull(result);
        Assert.False(result.IsVerified);
    }

    // ── Face Liveliness Check ─────────────────────────────────────────

    [Fact]
    public async Task FaceLivelinessCheckAsync_AnyInput_AutoPasses()
    {
        var result = await _adapter.FaceLivelinessCheckAsync("https://example.com/face.jpg");

        Assert.NotNull(result);
        Assert.True(result.IsAlive);
        Assert.True(result.Confidence > 0.9);
        Assert.True(result.ConfidencePercentage > 90);
        Assert.NotNull(result.VerificationReference);
        Assert.StartsWith("MOCK-LIVE-", result.VerificationReference);
    }

    [Fact]
    public async Task FaceLivelinessCheckAsync_ReturnsHighConfidence()
    {
        var result = await _adapter.FaceLivelinessCheckAsync("face.png");

        Assert.NotNull(result);
        Assert.True(result.IsAlive);
        Assert.Equal(0.999, result.Confidence);
        Assert.Equal(99.9, result.ConfidencePercentage);
    }

    [Fact]
    public async Task FaceLivelinessCheckAsync_WithDifferentInputs_StillPasses()
    {
        var result1 = await _adapter.FaceLivelinessCheckAsync(
            "data:image/png;base64,iVBORw0KGgo=");
        Assert.True(result1!.IsAlive);

        var result2 = await _adapter.FaceLivelinessCheckAsync(
            "/uploads/live-selfie.jpg");
        Assert.True(result2!.IsAlive);
    }

    [Fact]
    public async Task FaceLivelinessCheckAsync_ReturnsNoErrorMessage()
    {
        var result = await _adapter.FaceLivelinessCheckAsync("face.jpg");

        Assert.NotNull(result);
        Assert.True(result.IsAlive);
        Assert.Null(result.ErrorMessage);
    }

    // ── Bank Account Verification ─────────────────────────────────────

    [Fact]
    public async Task VerifyBankAccountAsync_KnownAccount_ReturnsVerified()
    {
        // Canonical profile-0 account from MockProfiles (ends in 0 → Adebayo Okafor)
        var result = await _adapter.VerifyBankAccountAsync("0123456780", "058");

        Assert.NotNull(result);
        Assert.True(result.IsVerified);
        Assert.Equal("0123456780", result.AccountNumber);
        Assert.Equal("058", result.BankCode);
        Assert.NotNull(result.VerificationReference);
        Assert.StartsWith("MOCK-BANK-", result.VerificationReference);
    }

    [Fact]
    public async Task VerifyBankAccountAsync_KnownAccount_ReturnsAccountName()
    {
        var result = await _adapter.VerifyBankAccountAsync("0123456780", "058");

        Assert.NotNull(result);
        Assert.True(result.IsVerified);
        Assert.Equal("Adebayo Okafor", result.AccountName);
    }

    [Fact]
    public async Task VerifyBankAccountAsync_DifferentBanks_AllReturnVerified()
    {
        string[][] testAccounts =
        [
            ["0123456780", "058"],  // GTBank (profile 0 — Adebayo Okafor)
            ["0234567891", "044"],  // Access Bank (profile 1 — Chiamaka Eze)
            ["0345678922", "033"],  // UBA (profile 2 — Emeka Okonkwo)
            ["0456789033", "035"],  // Wema Bank (profile 3 — Funmilayo Balogun)
            ["0567890144", "214"],  // FCMB (profile 4 — Ibrahim Musa)
        ];

        foreach (var acct in testAccounts)
        {
            var result = await _adapter.VerifyBankAccountAsync(acct[0], acct[1]);

            Assert.NotNull(result);
            Assert.True(result.IsVerified, $"Account {acct[0]} (bank {acct[1]}) should resolve");
            Assert.Equal(acct[0], result.AccountNumber);
            Assert.Equal(acct[1], result.BankCode);
        }
    }

    [Fact]
    public async Task VerifyBankAccountAsync_UnknownAccount_ReturnsProfileName()
    {
        // Unknown accounts still resolve via the shared mock profiles (last digit).
        // 9999999999 ends in 9 → profile index 9 % 5 = 4 → Ibrahim Musa.
        var result = await _adapter.VerifyBankAccountAsync("9999999999", "999");

        Assert.NotNull(result);
        Assert.True(result.IsVerified);
        Assert.Equal("Ibrahim Musa", result.AccountName);
    }

    [Fact]
    public async Task VerifyBankAccountAsync_ReturnsNoErrorMessage()
    {
        var result = await _adapter.VerifyBankAccountAsync("0123456789", "011");

        Assert.NotNull(result);
        Assert.True(result.IsVerified);
        Assert.Null(result.ErrorMessage);
    }

    [Fact]
    public async Task VerifyBankAccountAsync_PreservesAccountNumberAndBankCode()
    {
        var result = await _adapter.VerifyBankAccountAsync("0456789012", "044");

        Assert.NotNull(result);
        Assert.Equal("0456789012", result.AccountNumber);
        Assert.Equal("044", result.BankCode);
    }

    // ── Cross-Method Consistency ──────────────────────────────────────

    [Fact]
    public async Task NinVerification_KnownNin_ConsistentAcrossMethods()
    {
        // VerifyNinAsync and VerifyNinWithFaceAsync should return same profile data
        var basic = await _adapter.VerifyNinAsync("91234567891");
        var combined = await _adapter.VerifyNinWithFaceAsync("91234567891", "selfie.jpg");

        Assert.NotNull(basic);
        Assert.NotNull(combined);

        Assert.Equal(basic!.FirstName, combined!.FirstName);
        Assert.Equal(basic.LastName, combined.LastName);
        Assert.Equal(basic.DateOfBirth, combined.DateOfBirth);
        Assert.Equal(basic.PhoneNumber, combined.PhoneNumber);
    }

    // ── Bank Account Name Cross-Match ─────────────────────────────────

    [Fact]
    public async Task VerifyBankAccountAsync_AccountNumberMatchesUserOneName()
    {
        // Profile 0's canonical account maps to "Adebayo Okafor" — matches NIN/BVN profile for User 1
        var result = await _adapter.VerifyBankAccountAsync("0123456780", "058");
        Assert.Equal("Adebayo Okafor", result.AccountName);
    }

    [Fact]
    public async Task VerifyBankAccountAsync_AccountNumberMatchesUserTwoName()
    {
        var result = await _adapter.VerifyBankAccountAsync("0234567891", "044");
        Assert.Equal("Chiamaka Eze", result.AccountName);
    }

    [Fact]
    public async Task VerifyBankAccountAsync_AccountNumberMatchesUserThreeName()
    {
        var result = await _adapter.VerifyBankAccountAsync("0345678922", "033");
        Assert.Equal("Emeka Okonkwo", result.AccountName);
    }

    [Fact]
    public async Task VerifyBankAccountAsync_AccountNumberMatchesUserFourName()
    {
        var result = await _adapter.VerifyBankAccountAsync("0456789033", "035");
        Assert.Equal("Funmilayo Balogun", result.AccountName);
    }

    [Fact]
    public async Task VerifyBankAccountAsync_AccountNumberMatchesUserFiveName()
    {
        var result = await _adapter.VerifyBankAccountAsync("0567890144", "214");
        Assert.Equal("Ibrahim Musa", result.AccountName);
    }

    [Fact]
    public async Task BvnVerification_KnownBvn_ConsistentAcrossMethods()
    {
        // VerifyBvnAsync and VerifyBvnWithFaceAsync should return same profile data
        var basic = await _adapter.VerifyBvnAsync("22123456781");
        var combined = await _adapter.VerifyBvnWithFaceAsync("22123456781", "selfie.jpg");

        Assert.NotNull(basic);
        Assert.NotNull(combined);

        Assert.Equal(basic!.FirstName, combined!.FirstName);
        Assert.Equal(basic.LastName, combined.LastName);
        Assert.Equal(basic.DateOfBirth, combined.DateOfBirth);
        Assert.Equal(basic.PhoneNumber, combined.PhoneNumber);
    }

    [Fact]
    public async Task LivelinessAndFaceMatch_BothPassInMockMode()
    {
        // Both face verification methods should pass in mock mode
        var faceMatch = await _adapter.VerifyFaceMatchAsync("selfie.jpg", "ref.jpg");
        var liveliness = await _adapter.FaceLivelinessCheckAsync("selfie.jpg");

        Assert.True(faceMatch!.IsMatch);
        Assert.True(liveliness!.IsAlive);
    }
}

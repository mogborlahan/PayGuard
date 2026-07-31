using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using PayGuard.Shared.Abstractions;

namespace PayGuard.KYC.Infrastructure;

/// <summary>
/// Identity verification adapter for Prembly (prembly.com).
/// Implements BVN verification, NIN verification, and face-match liveness checks.
///
/// Supports a mock/test mode: when the secret key is empty or contains "test",
/// known test NINs, BVNs, and phone numbers auto-pass without calling the real API.
/// Face match also auto-passes for any test profile.
///
/// Test profiles (auto-verify):    /// ┌────────┬──────────────┬──────────────┬──────────────┬───────────┬───────────┬─────────────────┐
    /// │ #      │ NIN          │ BVN          │ Phone        │ FirstName │ LastName  │ Bank Account    │
    /// ├────────┼──────────────┼──────────────┼──────────────┼───────────┼───────────┼─────────────────┤
    /// │ User 1 │ 91234567891  │ 22123456781  │ 09012345671  │ Adebayo   │ Okafor    │ 0123456789/First│
    /// │ User 2 │ 91234567892  │ 22123456782  │ 09012345672  │ Chiamaka  │ Eze       │ 0234567890/GTB  │
    /// │ User 3 │ 91234567893  │ 22123456783  │ 09012345673  │ Emeka     │ Okonkwo   │ 0345678901/UBA  │
    /// │ User 4 │ 91234567894  │ 22123456784  │ 09012345674  │ Funmilayo │ Balogun   │ 0456789012/Access│
    /// │ User 5 │ 91234567895  │ 22123456785  │ 09012345675  │ Ibrahim   │ Musa      │ 0567890123/Stanbic│
    /// └────────┴──────────────┴──────────────┴──────────────┴───────────┴───────────┴─────────────────┘
///
/// Fail-closed behavior (§2): if Prembly is unreachable and mock mode is off,
/// all verification attempts return a failure result — never silently bypass.
/// </summary>
public class PremblyIdentityAdapter : IIdentityVendorAdapter
{
    private readonly HttpClient _httpClient;
    private readonly ILogger<PremblyIdentityAdapter> _logger;
    private readonly bool _useMockMode;
    private volatile bool _lastHealthCheckFailed;
    private DateTime _lastHealthCheckAt;
    private static readonly TimeSpan HealthCheckCooldown = TimeSpan.FromSeconds(30);

    private const double FaceMatchThreshold = 0.5;
    private const string DefaultBaseUrl = "https://api.prembly.com";

    public string VendorName => _useMockMode ? "Prembly (Mock)" : "Prembly";
    public bool IsHealthy => _useMockMode || !_lastHealthCheckFailed;

    // ── Mock Test Data ──────────────────────────────────────────────
    // Maps test NINs, BVNs, and phone numbers to mock verification responses.
    // Format: NIN -> { FirstName, LastName, DOB, Phone, BVN }
    private static readonly Dictionary<string, MockProfile> TestProfilesByNin = new()
    {
        ["91234567891"] = new("Adebayo", "Okafor", "1990-05-15", "09012345671", "22123456781"),
        ["91234567892"] = new("Chiamaka", "Eze", "1988-11-22", "09012345672", "22123456782"),
        ["91234567893"] = new("Emeka", "Okonkwo", "1995-03-08", "09012345673", "22123456783"),
        ["91234567894"] = new("Funmilayo", "Balogun", "1992-07-30", "09012345674", "22123456784"),
        ["91234567895"] = new("Ibrahim", "Musa", "1987-12-01", "09012345675", "22123456785"),
    };

    // BVN -> Profile lookup
    private static readonly Dictionary<string, MockProfile> TestProfilesByBvn = new()
    {
        ["22123456781"] = TestProfilesByNin["91234567891"],
        ["22123456782"] = TestProfilesByNin["91234567892"],
        ["22123456783"] = TestProfilesByNin["91234567893"],
        ["22123456784"] = TestProfilesByNin["91234567894"],
        ["22123456785"] = TestProfilesByNin["91234567895"],
    };

    private sealed record MockProfile(string FirstName, string LastName, string Dob, string Phone, string Bvn);

    public PremblyIdentityAdapter(
        HttpClient httpClient,
        ILogger<PremblyIdentityAdapter> logger,
        string secretKey,
        string? baseUrl = null)
    {
        _httpClient = httpClient;
        _logger = logger;

        // Enable mock mode when no real secret key is configured or when it contains "mock" or "test"
        _useMockMode = string.IsNullOrEmpty(secretKey) || 
                       secretKey.Contains("mock", StringComparison.OrdinalIgnoreCase) ||
                       secretKey.Contains("test", StringComparison.OrdinalIgnoreCase);

        if (_useMockMode)
        {
            _logger.LogInformation("PremblyIdentityAdapter running in MOCK mode — test NINs/BVNs will auto-verify");
            _lastHealthCheckFailed = false;
            _baseUrl = baseUrl ?? DefaultBaseUrl;
            return;
        }

        _httpClient.DefaultRequestHeaders.Remove("x-api-key");
        _httpClient.DefaultRequestHeaders.Add("x-api-key", secretKey);
        var resolvedBaseUrl = baseUrl ?? DefaultBaseUrl;
        _baseUrl = resolvedBaseUrl.TrimEnd('/');
    }

    private readonly string _baseUrl;

    // ── Common mock helper ──────────────────────────────────────────

    private IdentityVerificationResult? TryMockBvnVerification(string bvn)
    {
        if (!_useMockMode) return null;
        if (TestProfilesByBvn.TryGetValue(bvn, out var profile))
        {
            _logger.LogInformation("[MOCK] BVN {Bvn} auto-verified as {Name}", bvn, $"{profile.FirstName} {profile.LastName}");
            return new IdentityVerificationResult(
                IsVerified: true,
                VerificationReference: $"MOCK-BVN-{Guid.NewGuid():N}"[..20],
                FirstName: profile.FirstName,
                LastName: profile.LastName,
                DateOfBirth: profile.Dob,
                PhoneNumber: profile.Phone,
                PhotoUrl: "https://placehold.co/400x400?text=Mock+Photo",
                AdditionalData: null,
                ErrorMessage: null);
        }
        return null;
    }

    private IdentityVerificationResult? TryMockNinVerification(string nin)
    {
        if (!_useMockMode) return null;
        if (TestProfilesByNin.TryGetValue(nin, out var profile))
        {
            _logger.LogInformation("[MOCK] NIN {Nin} auto-verified as {Name}", nin, $"{profile.FirstName} {profile.LastName}");
            return new IdentityVerificationResult(
                IsVerified: true,
                VerificationReference: $"MOCK-NIN-{Guid.NewGuid():N}"[..20],
                FirstName: profile.FirstName,
                LastName: profile.LastName,
                DateOfBirth: profile.Dob,
                PhoneNumber: profile.Phone,
                PhotoUrl: "https://placehold.co/400x400?text=Mock+Photo",
                AdditionalData: null,
                ErrorMessage: null);
        }
        return null;
    }

    private FaceMatchResult? TryMockFaceMatch(string selfieUrl, string referenceImageUrl)
    {
        if (!_useMockMode) return null;
        // Auto-pass face match for any mock test user
        _logger.LogInformation("[MOCK] Face match auto-passed for selfie {Selfie} vs reference {Ref}", 
            selfieUrl[..Math.Min(40, selfieUrl.Length)], 
            referenceImageUrl[..Math.Min(40, referenceImageUrl.Length)]);
        return new FaceMatchResult(
            IsMatch: true,
            ConfidenceScore: 0.95,
            VerificationReference: $"MOCK-FACE-{Guid.NewGuid():N}"[..20],
            ErrorMessage: null);
    }

    // ── BVN Verification ────────────────────────────────────────────

    public async Task<IdentityVerificationResult> VerifyBvnAsync(string bvn, CancellationToken ct = default)
    {
        // Mock mode: check test data first
        var mockResult = TryMockBvnVerification(bvn);
        if (mockResult is not null)
            return mockResult;

        try
        {
            var payload = JsonSerializer.Serialize(new { number = bvn });
            var content = new StringContent(payload, Encoding.UTF8, "application/json");
            var response = await _httpClient.PostAsync($"{_baseUrl}/identitypass/verification/bvn", content, ct);

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("Prembly BVN verification failed with status {Status} for BVN {Bvn}", response.StatusCode, bvn[..3] + "****");
                RecordHealthFailure();
                return new IdentityVerificationResult(false, string.Empty, null, null, null, null, null, null,
                    $"Verification service returned {response.StatusCode}. Please try again later.");
            }

            var json = await response.Content.ReadAsStringAsync(ct);
            var result = JsonSerializer.Deserialize<PremblyBvnResponse>(json, JsonOptions);

            if (result is null || !result.Status)
            {
                return new IdentityVerificationResult(false, string.Empty, null, null, null, null, null, null,
                    result?.Detail ?? "Verification failed");
            }

            _lastHealthCheckFailed = false;

            return new IdentityVerificationResult(
                IsVerified: true,
                VerificationReference: result.Data?.VerificationReference ?? string.Empty,
                FirstName: result.Data?.FirstName,
                LastName: result.Data?.LastName,
                DateOfBirth: result.Data?.DateOfBirth,
                PhoneNumber: result.Data?.PhoneNumber,
                PhotoUrl: null,
                AdditionalData: null,
                ErrorMessage: null);
        }
        catch (HttpRequestException ex)
        {
            _logger.LogError(ex, "Prembly BVN verification failed — network error for BVN {Bvn}", bvn[..3] + "****");
            RecordHealthFailure();
            return new IdentityVerificationResult(false, string.Empty, null, null, null, null, null, null,
                "Verification service is currently unavailable. Please try again later.");
        }
        catch (TaskCanceledException)
        {
            _logger.LogWarning("Prembly BVN verification timed out for BVN {Bvn}", bvn[..3] + "****");
            RecordHealthFailure();
            return new IdentityVerificationResult(false, string.Empty, null, null, null, null, null, null,
                "Verification service timed out. Please try again later.");
        }
    }

    // ── NIN Verification ────────────────────────────────────────────

    public async Task<IdentityVerificationResult> VerifyNinAsync(string nin, CancellationToken ct = default)
    {
        // Mock mode: check test data first
        var mockResult = TryMockNinVerification(nin);
        if (mockResult is not null)
            return mockResult;

        try
        {
            var payload = JsonSerializer.Serialize(new { number = nin });
            var content = new StringContent(payload, Encoding.UTF8, "application/json");
            var response = await _httpClient.PostAsync($"{_baseUrl}/identitypass/verification/nin", content, ct);

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("Prembly NIN verification failed with status {Status} for NIN {Nin}", response.StatusCode, nin[..3] + "****");
                RecordHealthFailure();
                return new IdentityVerificationResult(false, string.Empty, null, null, null, null, null, null,
                    $"Verification service returned {response.StatusCode}. Please try again later.");
            }

            var json = await response.Content.ReadAsStringAsync(ct);
            var result = JsonSerializer.Deserialize<PremblyNinResponse>(json, JsonOptions);

            if (result is null || !result.Status)
            {
                return new IdentityVerificationResult(false, string.Empty, null, null, null, null, null, null,
                    result?.Detail ?? "Verification failed");
            }

            _lastHealthCheckFailed = false;

            return new IdentityVerificationResult(
                IsVerified: true,
                VerificationReference: result.Data?.VerificationReference ?? string.Empty,
                FirstName: result.Data?.FirstName,
                LastName: result.Data?.LastName,
                DateOfBirth: result.Data?.DateOfBirth,
                PhoneNumber: result.Data?.PhoneNumber,
                PhotoUrl: result.Data?.PhotoUrl,
                AdditionalData: null,
                ErrorMessage: null);
        }
        catch (HttpRequestException ex)
        {
            _logger.LogError(ex, "Prembly NIN verification failed — network error for NIN {Nin}", nin[..3] + "****");
            RecordHealthFailure();
            return new IdentityVerificationResult(false, string.Empty, null, null, null, null, null, null,
                "Verification service is currently unavailable. Please try again later.");
        }
        catch (TaskCanceledException)
        {
            _logger.LogWarning("Prembly NIN verification timed out for NIN {Nin}", nin[..3] + "****");
            RecordHealthFailure();
            return new IdentityVerificationResult(false, string.Empty, null, null, null, null, null, null,
                "Verification service timed out. Please try again later.");
        }
    }

    // ── Combined NIN + Face Verification ──────────────────────────
    // Endpoint: POST /verification/nin_w_face
    // Combines NIN lookup and face comparison in a single API call.

    private NinWithFaceResult? TryMockNinWithFaceVerification(string nin, string image)
    {
        if (!_useMockMode) return null;
        if (TestProfilesByNin.TryGetValue(nin, out var profile))
        {
            _logger.LogInformation("[MOCK] NIN+Face for {Nin} auto-verified as {Name}", nin, $"{profile.FirstName} {profile.LastName}");
            return new NinWithFaceResult(
                IsVerified: true,
                VerificationReference: $"MOCK-NIN-FACE-{Guid.NewGuid():N}"[..20],
                FirstName: profile.FirstName,
                LastName: profile.LastName,
                DateOfBirth: profile.Dob,
                PhoneNumber: profile.Phone,
                Photo: null,
                Signature: null,
                NinNumber: nin,
                FaceMatchConfidence: 0.98,
                ErrorMessage: null);
        }
        return null;
    }

    public async Task<NinWithFaceResult> VerifyNinWithFaceAsync(string nin, string image, string? dateOfBirth = null, CancellationToken ct = default)
    {
        var mockResult = TryMockNinWithFaceVerification(nin, image);
        if (mockResult is not null)
            return mockResult;

        try
        {
            var payload = JsonSerializer.Serialize(new
            {
                number_nin = nin,
                image = image,
                date_of_birth = dateOfBirth
            });
            var content = new StringContent(payload, Encoding.UTF8, "application/json");
            var response = await _httpClient.PostAsync($"{_baseUrl}/verification/nin_w_face", content, ct);

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("Prembly NIN+Face failed with status {Status} for NIN {Nin}", response.StatusCode, nin[..3] + "****");
                RecordHealthFailure();
                return new NinWithFaceResult(false, string.Empty, null, null, null, null, null, null, null, null, "Verification service unavailable");
            }

            var json = await response.Content.ReadAsStringAsync(ct);
            var result = JsonSerializer.Deserialize<PremblyNinWithFaceResponse>(json, JsonOptions);

            if (result is null || !result.Status)
                return new NinWithFaceResult(false, string.Empty, null, null, null, null, null, null, null, null, result?.Detail ?? "Verification failed");

            _lastHealthCheckFailed = false;

            return new NinWithFaceResult(
                IsVerified: true,
                VerificationReference: result.Data?.VerificationReference ?? result.Data?.TrackingId ?? string.Empty,
                FirstName: result.Data?.FirstName,
                LastName: result.Data?.Surname,
                DateOfBirth: result.Data?.BirthDate,
                PhoneNumber: result.Data?.TelephoneNo,
                Photo: result.Data?.Photo,
                Signature: result.Data?.Signature,
                NinNumber: result.Data?.Nin,
                FaceMatchConfidence: result.FaceData?.Confidence,
                ErrorMessage: null);
        }
        catch (HttpRequestException ex)
        {
            _logger.LogError(ex, "Prembly NIN+Face failed — network error for NIN {Nin}", nin[..3] + "****");
            RecordHealthFailure();
            return new NinWithFaceResult(false, string.Empty, null, null, null, null, null, null, null, null, "Verification service unavailable");
        }
        catch (TaskCanceledException)
        {
            _logger.LogWarning("Prembly NIN+Face timed out for NIN {Nin}", nin[..3] + "****");
            RecordHealthFailure();
            return new NinWithFaceResult(false, string.Empty, null, null, null, null, null, null, null, null, "Verification service timed out");
        }
    }

    // ── Combined BVN + Face Verification ───────────────────────────
    // Endpoint: POST /verification/bvn_w_face

    private BvnWithFaceResult? TryMockBvnWithFaceVerification(string bvn, string image)
    {
        if (!_useMockMode) return null;
        if (TestProfilesByBvn.TryGetValue(bvn, out var profile))
        {
            _logger.LogInformation("[MOCK] BVN+Face for {Bvn} auto-verified as {Name}", bvn, $"{profile.FirstName} {profile.LastName}");
            return new BvnWithFaceResult(
                IsVerified: true,
                VerificationReference: $"MOCK-BVN-FACE-{Guid.NewGuid():N}"[..20],
                FirstName: profile.FirstName,
                LastName: profile.LastName,
                MiddleName: null,
                DateOfBirth: profile.Dob,
                PhoneNumber: profile.Phone,
                Email: null,
                BvnNumber: bvn,
                Gender: null,
                FaceMatchConfidence: 0.98,
                ErrorMessage: null);
        }
        return null;
    }

    public async Task<BvnWithFaceResult> VerifyBvnWithFaceAsync(string bvn, string image, CancellationToken ct = default)
    {
        var mockResult = TryMockBvnWithFaceVerification(bvn, image);
        if (mockResult is not null)
            return mockResult;

        try
        {
            var payload = JsonSerializer.Serialize(new { number = bvn, image = image });
            var content = new StringContent(payload, Encoding.UTF8, "application/json");
            var response = await _httpClient.PostAsync($"{_baseUrl}/verification/bvn_w_face", content, ct);

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("Prembly BVN+Face failed with status {Status} for BVN {Bvn}", response.StatusCode, bvn[..3] + "****");
                RecordHealthFailure();
                return new BvnWithFaceResult(false, string.Empty, null, null, null, null, null, null, null, null, null, "Verification service unavailable");
            }

            var json = await response.Content.ReadAsStringAsync(ct);
            var result = JsonSerializer.Deserialize<PremblyBvnWithFaceResponse>(json, JsonOptions);

            if (result is null || !result.Status)
                return new BvnWithFaceResult(false, string.Empty, null, null, null, null, null, null, null, null, null, result?.Detail ?? "Verification failed");

            _lastHealthCheckFailed = false;

            return new BvnWithFaceResult(
                IsVerified: true,
                VerificationReference: result.Verification?.Reference ?? string.Empty,
                FirstName: result.Data?.FirstName,
                LastName: result.Data?.LastName,
                MiddleName: result.Data?.MiddleName,
                DateOfBirth: result.Data?.DateOfBirth,
                PhoneNumber: result.Data?.PhoneNumber1,
                Email: result.Data?.Email,
                BvnNumber: result.Data?.Bvn,
                Gender: result.Data?.Gender,
                FaceMatchConfidence: result.FaceData?.Confidence,
                ErrorMessage: null);
        }
        catch (HttpRequestException ex)
        {
            _logger.LogError(ex, "Prembly BVN+Face failed — network error for BVN {Bvn}", bvn[..3] + "****");
            RecordHealthFailure();
            return new BvnWithFaceResult(false, string.Empty, null, null, null, null, null, null, null, null, null, "Verification service unavailable");
        }
        catch (TaskCanceledException)
        {
            _logger.LogWarning("Prembly BVN+Face timed out for BVN {Bvn}", bvn[..3] + "****");
            RecordHealthFailure();
            return new BvnWithFaceResult(false, string.Empty, null, null, null, null, null, null, null, null, null, "Verification service timed out");
        }
    }

    // ── Face Match ─────────────────────────────────────────────────

    public async Task<FaceMatchResult> VerifyFaceMatchAsync(string selfieImageUrl, string referenceImageUrl, CancellationToken ct = default)
    {
        // Mock mode: auto-pass
        var mockResult = TryMockFaceMatch(selfieImageUrl, referenceImageUrl);
        if (mockResult is not null)
            return mockResult;

        try
        {
            var payload = JsonSerializer.Serialize(new
            {
                image = selfieImageUrl,
                reference_image = referenceImageUrl
            });
            var content = new StringContent(payload, Encoding.UTF8, "application/json");
            var response = await _httpClient.PostAsync($"{_baseUrl}/identitypass/verification/face_match", content, ct);

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("Prembly face-match failed with status {Status}", response.StatusCode);
                RecordHealthFailure();
                return new FaceMatchResult(false, 0, string.Empty,
                    $"Face verification service returned {response.StatusCode}. Please try again later.");
            }

            var json = await response.Content.ReadAsStringAsync(ct);
            var result = JsonSerializer.Deserialize<PremblyFaceMatchResponse>(json, JsonOptions);

            if (result is null || !result.Status)
            {
                return new FaceMatchResult(false, 0, string.Empty,
                    result?.Detail ?? "Face verification failed");
            }

            _lastHealthCheckFailed = false;

            var confidence = result.Data?.Confidence ?? 0;
            var isMatch = confidence >= FaceMatchThreshold;

            return new FaceMatchResult(
                IsMatch: isMatch,
                ConfidenceScore: confidence,
                VerificationReference: result.Data?.VerificationReference ?? string.Empty,
                ErrorMessage: null);
        }
        catch (HttpRequestException ex)
        {
            _logger.LogError(ex, "Prembly face-match failed — network error");
            RecordHealthFailure();
            return new FaceMatchResult(false, 0, string.Empty,
                "Face verification service is currently unavailable. Please try again later.");
        }
        catch (TaskCanceledException)
        {
            _logger.LogWarning("Prembly face-match timed out");
            RecordHealthFailure();
            return new FaceMatchResult(false, 0, string.Empty,
                "Face verification service timed out. Please try again later.");
        }
    }

    // ── Face Liveliness Check (Anti-spoofing) ──────────────────────
    // Endpoint: POST /verification/biometrics/face/liveliness_check

    private LivelinessCheckResult? TryMockLivelinessCheck(string image)
    {
        if (!_useMockMode) return null;
        _logger.LogInformation("[MOCK] Face liveliness check auto-passed");
        return new LivelinessCheckResult(
            IsAlive: true,
            Confidence: 0.999,
            ConfidencePercentage: 99.9,
            VerificationReference: $"MOCK-LIVE-{Guid.NewGuid():N}"[..20],
            ErrorMessage: null);
    }

    public async Task<LivelinessCheckResult> FaceLivelinessCheckAsync(string image, CancellationToken ct = default)
    {
        var mockResult = TryMockLivelinessCheck(image);
        if (mockResult is not null)
            return mockResult;

        try
        {
            var payload = JsonSerializer.Serialize(new { image = image });
            var content = new StringContent(payload, Encoding.UTF8, "application/json");
            var response = await _httpClient.PostAsync($"{_baseUrl}/verification/biometrics/face/liveliness_check", content, ct);

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("Prembly liveliness check failed with status {Status}", response.StatusCode);
                RecordHealthFailure();
                return new LivelinessCheckResult(false, 0, 0, string.Empty, "Verification service unavailable");
            }

            var json = await response.Content.ReadAsStringAsync(ct);
            var result = JsonSerializer.Deserialize<PremblyLivelinessResponse>(json, JsonOptions);

            if (result is null || !result.Status)
                return new LivelinessCheckResult(false, 0, 0, string.Empty, result?.Detail ?? "Liveliness check failed");

            _lastHealthCheckFailed = false;

            return new LivelinessCheckResult(
                IsAlive: true,
                Confidence: result.Data?.Confidence ?? 0,
                ConfidencePercentage: result.Data?.ConfidenceInPercentage ?? 0,
                VerificationReference: result.Verification?.Reference ?? string.Empty,
                ErrorMessage: null);
        }
        catch (HttpRequestException ex)
        {
            _logger.LogError(ex, "Prembly liveliness check failed — network error");
            RecordHealthFailure();
            return new LivelinessCheckResult(false, 0, 0, string.Empty, "Verification service unavailable");
        }
        catch (TaskCanceledException)
        {
            _logger.LogWarning("Prembly liveliness check timed out");
            RecordHealthFailure();
            return new LivelinessCheckResult(false, 0, 0, string.Empty, "Verification service timed out");
        }
    }

    // ── Bank Account Verification ───────────────────────────────────
    // Endpoint: POST /verification/bank_account/basic

    // Maps bank account numbers to mock account holder names.
    // These match the NIN/BVN test profile names so bank account verification
    // passes the name-crossmatch check (bank name vs verified identity).
    private static readonly Dictionary<string, string> MockBankAccounts = new()
    {
        ["0123456789"] = "Adebayo Okafor",
        ["0234567890"] = "Chiamaka Eze",
        ["0345678901"] = "Emeka Okonkwo",
        ["0456789012"] = "Funmilayo Balogun",
        ["0567890123"] = "Ibrahim Musa",
        ["1012345678"] = "Adebayo Okafor",
        ["1023456789"] = "Chiamaka Eze",
        ["1034567890"] = "Emeka Okonkwo",
        ["1045678901"] = "Funmilayo Balogun",
        ["1056789012"] = "Ibrahim Musa",
    };

    private BankAccountVerificationResult? TryMockBankAccountVerification(string accountNumber, string bankCode)
    {
        if (!_useMockMode) return null;
        _logger.LogInformation("[MOCK] Bank account {Acct} (bank {Code}) auto-resolved", accountNumber[..3] + "****" + accountNumber[^3..], bankCode);

        if (MockBankAccounts.TryGetValue(accountNumber, out var accountName))
        {
            return new BankAccountVerificationResult(
                IsVerified: true,
                AccountNumber: accountNumber,
                AccountName: accountName,
                BankCode: bankCode,
                VerificationReference: $"MOCK-BANK-{Guid.NewGuid():N}"[..20],
                ErrorMessage: null);
        }

        // Unknown account — still return a name so the user sees it in the error
        return new BankAccountVerificationResult(
            IsVerified: true,
            AccountNumber: accountNumber,
            AccountName: $"Verified Customer {accountNumber[^1]}",
            BankCode: bankCode,
            VerificationReference: $"MOCK-BANK-{Guid.NewGuid():N}"[..20],
            ErrorMessage: null);
    }

    public async Task<BankAccountVerificationResult> VerifyBankAccountAsync(string accountNumber, string bankCode, CancellationToken ct = default)
    {
        var mockResult = TryMockBankAccountVerification(accountNumber, bankCode);
        if (mockResult is not null)
            return mockResult;

        try
        {
            var payload = JsonSerializer.Serialize(new { number = accountNumber, bank_code = bankCode });
            var content = new StringContent(payload, Encoding.UTF8, "application/json");
            var response = await _httpClient.PostAsync($"{_baseUrl}/verification/bank_account/basic", content, ct);

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("Prembly bank account verification failed with status {Status}", response.StatusCode);
                RecordHealthFailure();
                return new BankAccountVerificationResult(false, accountNumber, null, bankCode, null,
                    $"Verification service returned {response.StatusCode}");
            }

            var json = await response.Content.ReadAsStringAsync(ct);
            var result = JsonSerializer.Deserialize<PremblyBankAccountResponse>(json, JsonOptions);

            if (result is null || !result.Status)
                return new BankAccountVerificationResult(false, accountNumber, null, bankCode, null,
                    result?.Detail ?? "Bank account verification failed");

            _lastHealthCheckFailed = false;

            return new BankAccountVerificationResult(
                IsVerified: true,
                AccountNumber: result.AccountData?.AccountNumber ?? accountNumber,
                AccountName: result.AccountData?.AccountName,
                BankCode: bankCode,
                VerificationReference: $"BANK-{Guid.NewGuid():N}"[..20],
                ErrorMessage: null);
        }
        catch (HttpRequestException ex)
        {
            _logger.LogError(ex, "Prembly bank account verification failed — network error");
            RecordHealthFailure();
            return new BankAccountVerificationResult(false, accountNumber, null, bankCode, null,
                "Verification service unavailable");
        }
        catch (TaskCanceledException)
        {
            _logger.LogWarning("Prembly bank account verification timed out");
            RecordHealthFailure();
            return new BankAccountVerificationResult(false, accountNumber, null, bankCode, null,
                "Verification service timed out");
        }
    }

    // ── Health Check ─────────────────────────────────────────────────

    public async Task<bool> CheckHealthAsync(CancellationToken ct = default)
    {
        if (_useMockMode) return true;

        if ((DateTime.UtcNow - _lastHealthCheckAt) < HealthCheckCooldown)
            return !_lastHealthCheckFailed;

        try
        {
            var response = await _httpClient.GetAsync($"{_baseUrl}/v1/auth/verify", ct);
            _lastHealthCheckFailed = !response.IsSuccessStatusCode;
            _lastHealthCheckAt = DateTime.UtcNow;
            return response.IsSuccessStatusCode;
        }
        catch
        {
            _lastHealthCheckFailed = true;
            _lastHealthCheckAt = DateTime.UtcNow;
            return false;
        }
    }

    private void RecordHealthFailure()
    {
        _lastHealthCheckFailed = true;
        _lastHealthCheckAt = DateTime.UtcNow;
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    // ── Prembly API Response DTOs ─────────────────────────────────────

    private sealed record PremblyBvnResponse(
        bool Status,
        string Detail,
        PremblyBvnData? Data);

    private sealed record PremblyBvnData(
        [property: JsonPropertyName("first_name")] string? FirstName,
        [property: JsonPropertyName("last_name")] string? LastName,
        [property: JsonPropertyName("dob")] string? DateOfBirth,
        [property: JsonPropertyName("phone")] string? PhoneNumber,
        [property: JsonPropertyName("verification_reference")] string? VerificationReference);

    private sealed record PremblyNinResponse(
        bool Status,
        string Detail,
        PremblyNinData? Data);

    private sealed record PremblyNinData(
        [property: JsonPropertyName("first_name")] string? FirstName,
        [property: JsonPropertyName("last_name")] string? LastName,
        [property: JsonPropertyName("dob")] string? DateOfBirth,
        [property: JsonPropertyName("phone")] string? PhoneNumber,
        [property: JsonPropertyName("photo")] string? PhotoUrl,
        [property: JsonPropertyName("verification_reference")] string? VerificationReference);

    private sealed record PremblyFaceMatchResponse(
        bool Status,
        string Detail,
        PremblyFaceMatchData? Data);

    private sealed record PremblyFaceMatchData(
        double Confidence,
        [property: JsonPropertyName("verification_reference")] string? VerificationReference);

    // ── New API Response DTOs ────────────────────────────────────────

    // NIN + Face response
    private sealed record PremblyNinWithFaceResponse(
        bool Status,
        string Detail,
        [property: JsonPropertyName("response_code")] string? ResponseCode,
        [property: JsonPropertyName("nin_data")] PremblyNinWithFaceData? Data,
        [property: JsonPropertyName("face_data")] PremblyNinWithFaceFaceData? FaceData);

    private sealed record PremblyNinWithFaceData(
        string? Surname,
        [property: JsonPropertyName("firstname")] string? FirstName,
        string? Gender,
        [property: JsonPropertyName("birthdate")] string? BirthDate,
        string? Nin,
        string? Photo,
        string? Signature,
        [property: JsonPropertyName("telephoneno")] string? TelephoneNo,
        string? TrackingId,
        [property: JsonPropertyName("verification_reference")] string? VerificationReference);

    private sealed record PremblyNinWithFaceFaceData(
        bool Status,
        double? Confidence,
        string? Message);

    // BVN + Face response
    private sealed record PremblyBvnWithFaceResponse(
        bool Status,
        string? Detail,
        PremblyBvnWithFaceData? Data,
        PremblyBvnWithFaceFaceData? FaceData,
        PremblyBvnWithFaceVerification? Verification);

    private sealed record PremblyBvnWithFaceData(
        [property: JsonPropertyName("firstName")] string? FirstName,
        [property: JsonPropertyName("lastName")] string? LastName,
        [property: JsonPropertyName("middleName")] string? MiddleName,
        [property: JsonPropertyName("dateOfBirth")] string? DateOfBirth,
        [property: JsonPropertyName("phoneNumber1")] string? PhoneNumber1,
        string? Email,
        string? Bvn,
        string? Gender);

    private sealed record PremblyBvnWithFaceFaceData(
        bool? Status,
        double? Confidence,
        string? Message);

    private sealed record PremblyBvnWithFaceVerification(
        string? Status,
        string? Reference);

    // Liveliness check response
    private sealed record PremblyLivelinessResponse(
        bool Status,
        string? Detail,
        PremblyLivelinessData? Data,
        PremblyLivelinessVerification? Verification);

    private sealed record PremblyLivelinessData(
        double? Confidence,
        [property: JsonPropertyName("confidence_in_percentage")] double? ConfidenceInPercentage);

    private sealed record PremblyLivelinessVerification(
        string? Status,
        string? Reference);

    // Bank account response
    private sealed record PremblyBankAccountResponse(
        bool Status,
        string? Detail,
        [property: JsonPropertyName("account data")] PremblyBankAccountData? AccountData);

    private sealed record PremblyBankAccountData(
        [property: JsonPropertyName("account_number")] string? AccountNumber,
        [property: JsonPropertyName("account_name")] string? AccountName);
}

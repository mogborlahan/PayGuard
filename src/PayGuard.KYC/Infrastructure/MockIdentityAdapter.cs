using Microsoft.Extensions.Logging;
using PayGuard.Shared.Abstractions;

namespace PayGuard.KYC.Infrastructure;

/// <summary>
/// Standalone mock implementation of <see cref="IIdentityVendorAdapter"/> for development and testing.
/// Extracted from the mock mode that was previously baked into <see cref="PremblyIdentityAdapter"/>.
/// All verification operations auto-succeed with synthetic test data — no real API calls are made.
/// 
/// Toggle via configuration: identity.adapter.mock_enabled = true
/// </summary>
public class MockIdentityAdapter : IIdentityVendorAdapter
{
    private readonly ILogger<MockIdentityAdapter> _logger;

    public string VendorName => "Mock";
    public bool IsHealthy => true;

    // ── Mock Test Profiles ─────────────────────────────────────────────
    // Consistent with PremblyIdentityAdapter mock data: realistic names so
    // registration/KYC flows show real-looking identity data (not "Mock User").
    private static readonly (string First, string Last, string Dob, string Phone, string Photo)[] MockProfiles =
    [
        ("Adebayo", "Okafor", "1990-05-15", "09012345671", "https://mock-storage.payguard.local/photos/user-1.jpg"),
        ("Chiamaka", "Eze", "1988-11-22", "09012345672", "https://mock-storage.payguard.local/photos/user-2.jpg"),
        ("Emeka", "Okonkwo", "1995-03-08", "09012345673", "https://mock-storage.payguard.local/photos/user-3.jpg"),
        ("Funmilayo", "Balogun", "1992-07-30", "09012345674", "https://mock-storage.payguard.local/photos/user-4.jpg"),
        ("Ibrahim", "Musa", "1987-12-01", "09012345675", "https://mock-storage.payguard.local/photos/user-5.jpg"),
    ];

    private static (string First, string Last, string Dob, string Phone, string Photo) ProfileFor(string identifier)
    {
        var digit = 0;
        if (!string.IsNullOrEmpty(identifier))
        {
            var last = identifier[^1];
            if (char.IsDigit(last))
                digit = (last - '0') % MockProfiles.Length;
        }
        return MockProfiles[digit];
    }

    public MockIdentityAdapter(ILogger<MockIdentityAdapter> logger)
    {
        _logger = logger;
    }

    public Task<IdentityVerificationResult> VerifyBvnAsync(string bvn, CancellationToken ct = default)
    {
        _logger.LogInformation("[MOCK KYC] BVN verification: {Bvn}", MaskValue(bvn));
        var p = ProfileFor(bvn);

        return Task.FromResult(new IdentityVerificationResult(
            IsVerified: true,
            VerificationReference: $"MOCK-BVN-{Guid.NewGuid():N}",
            FirstName: p.First,
            LastName: p.Last,
            DateOfBirth: p.Dob,
            PhoneNumber: p.Phone,
            PhotoUrl: p.Photo,
            AdditionalData: null,
            ErrorMessage: null));
    }

    public Task<IdentityVerificationResult> VerifyNinAsync(string nin, CancellationToken ct = default)
    {
        _logger.LogInformation("[MOCK KYC] NIN verification: {Nin}", MaskValue(nin));
        var p = ProfileFor(nin);

        return Task.FromResult(new IdentityVerificationResult(
            IsVerified: true,
            VerificationReference: $"MOCK-NIN-{Guid.NewGuid():N}",
            FirstName: p.First,
            LastName: p.Last,
            DateOfBirth: p.Dob,
            PhoneNumber: p.Phone,
            PhotoUrl: p.Photo,
            AdditionalData: null,
            ErrorMessage: null));
    }

    public Task<NinWithFaceResult> VerifyNinWithFaceAsync(string nin, string image, string? dateOfBirth = null, CancellationToken ct = default)
    {
        _logger.LogInformation("[MOCK KYC] NIN+Face verification: {Nin}", MaskValue(nin));
        var p = ProfileFor(nin);

        return Task.FromResult(new NinWithFaceResult(
            IsVerified: true,
            VerificationReference: $"MOCK-NIN-FACE-{Guid.NewGuid():N}",
            FirstName: p.First,
            LastName: p.Last,
            DateOfBirth: p.Dob,
            PhoneNumber: p.Phone,
            Photo: p.Photo,
            Signature: null,
            NinNumber: nin,
            FaceMatchConfidence: 95.5,
            ErrorMessage: null));
    }

    public Task<BvnWithFaceResult> VerifyBvnWithFaceAsync(string bvn, string image, CancellationToken ct = default)
    {
        _logger.LogInformation("[MOCK KYC] BVN+Face verification: {Bvn}", MaskValue(bvn));
        var p = ProfileFor(bvn);

        return Task.FromResult(new BvnWithFaceResult(
            IsVerified: true,
            VerificationReference: $"MOCK-BVN-FACE-{Guid.NewGuid():N}",
            FirstName: p.First,
            LastName: p.Last,
            MiddleName: "M.",
            DateOfBirth: p.Dob,
            PhoneNumber: p.Phone,
            Email: "mock@test.com",
            BvnNumber: bvn,
            Gender: "Male",
            FaceMatchConfidence: 94.2,
            ErrorMessage: null));
    }

    public Task<FaceMatchResult> VerifyFaceMatchAsync(string selfieImageUrl, string referenceImageUrl, CancellationToken ct = default)
    {
        _logger.LogInformation("[MOCK KYC] Face match: {Selfie} vs {Ref}", selfieImageUrl, referenceImageUrl);

        return Task.FromResult(new FaceMatchResult(
            IsMatch: true,
            ConfidenceScore: 96.0,
            VerificationReference: $"MOCK-FACE-{Guid.NewGuid():N}",
            ErrorMessage: null));
    }

    public Task<LivelinessCheckResult> FaceLivelinessCheckAsync(string image, CancellationToken ct = default)
    {
        _logger.LogInformation("[MOCK KYC] Face liveliness check");

        return Task.FromResult(new LivelinessCheckResult(
            IsAlive: true,
            Confidence: 98.5,
            ConfidencePercentage: 98.5,
            VerificationReference: $"MOCK-LIVE-{Guid.NewGuid():N}",
            ErrorMessage: null));
    }

    public Task<BankAccountVerificationResult> VerifyBankAccountAsync(string accountNumber, string bankCode, CancellationToken ct = default)
    {
        _logger.LogInformation("[MOCK KYC] Bank account verification: {Acc}/{Bank}", accountNumber, bankCode);
        var p = ProfileFor(accountNumber);

        return Task.FromResult(new BankAccountVerificationResult(
            IsVerified: true,
            AccountNumber: accountNumber,
            AccountName: $"{p.First} {p.Last}",
            BankCode: bankCode,
            VerificationReference: $"MOCK-BANK-{Guid.NewGuid():N}",
            ErrorMessage: null));
    }

    public Task<bool> CheckHealthAsync(CancellationToken ct = default)
    {
        return Task.FromResult(true);
    }

    private static string MaskValue(string value)
    {
        if (string.IsNullOrEmpty(value) || value.Length <= 4)
            return "****";
        return value[..3] + "****" + value[^2..];
    }
}

using Microsoft.Extensions.Logging;
using PayGuard.Shared.Abstractions;
using PayGuard.Shared.MockData;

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

    public MockIdentityAdapter(ILogger<MockIdentityAdapter> logger)
    {
        _logger = logger;
    }

    public Task<IdentityVerificationResult> VerifyBvnAsync(string bvn, CancellationToken ct = default)
    {
        _logger.LogInformation("[MOCK KYC] BVN verification: {Bvn}", MaskValue(bvn));
        var p = MockProfiles.ProfileFor(bvn);

        return Task.FromResult(new IdentityVerificationResult(
            IsVerified: true,
            VerificationReference: $"MOCK-BVN-{Guid.NewGuid():N}",
            FirstName: p.FirstName,
            LastName: p.LastName,
            DateOfBirth: p.DateOfBirth,
            PhoneNumber: p.Phone,
            PhotoUrl: p.PhotoUrl,
            AdditionalData: null,
            ErrorMessage: null));
    }

    public Task<IdentityVerificationResult> VerifyNinAsync(string nin, CancellationToken ct = default)
    {
        _logger.LogInformation("[MOCK KYC] NIN verification: {Nin}", MaskValue(nin));
        var p = MockProfiles.ProfileFor(nin);

        return Task.FromResult(new IdentityVerificationResult(
            IsVerified: true,
            VerificationReference: $"MOCK-NIN-{Guid.NewGuid():N}",
            FirstName: p.FirstName,
            LastName: p.LastName,
            DateOfBirth: p.DateOfBirth,
            PhoneNumber: p.Phone,
            PhotoUrl: p.PhotoUrl,
            AdditionalData: null,
            ErrorMessage: null));
    }

    public Task<NinWithFaceResult> VerifyNinWithFaceAsync(string nin, string image, string? dateOfBirth = null, CancellationToken ct = default)
    {
        _logger.LogInformation("[MOCK KYC] NIN+Face verification: {Nin}", MaskValue(nin));
        var p = MockProfiles.ProfileFor(nin);

        return Task.FromResult(new NinWithFaceResult(
            IsVerified: true,
            VerificationReference: $"MOCK-NIN-FACE-{Guid.NewGuid():N}",
            FirstName: p.FirstName,
            LastName: p.LastName,
            DateOfBirth: p.DateOfBirth,
            PhoneNumber: p.Phone,
            Photo: p.PhotoUrl,
            Signature: null,
            NinNumber: nin,
            FaceMatchConfidence: 95.5,
            ErrorMessage: null));
    }

    public Task<BvnWithFaceResult> VerifyBvnWithFaceAsync(string bvn, string image, CancellationToken ct = default)
    {
        _logger.LogInformation("[MOCK KYC] BVN+Face verification: {Bvn}", MaskValue(bvn));
        var p = MockProfiles.ProfileFor(bvn);

        return Task.FromResult(new BvnWithFaceResult(
            IsVerified: true,
            VerificationReference: $"MOCK-BVN-FACE-{Guid.NewGuid():N}",
            FirstName: p.FirstName,
            LastName: p.LastName,
            MiddleName: "M.",
            DateOfBirth: p.DateOfBirth,
            PhoneNumber: p.Phone,
            Email: p.Email,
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
        var p = MockProfiles.ProfileFor(accountNumber);

        return Task.FromResult(new BankAccountVerificationResult(
            IsVerified: true,
            AccountNumber: accountNumber,
            AccountName: p.FullName(),
            BankCode: bankCode,
            VerificationReference: $"MOCK-BANK-{Guid.NewGuid():N}",
            ErrorMessage: null)
        {
            IsMock = true,
        });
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

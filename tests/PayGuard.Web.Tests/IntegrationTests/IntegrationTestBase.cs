using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using PayGuard.Identity.Domain;
using PayGuard.Shared.DTOs;
using PayGuard.Shared.Enums;
using PayGuard.Shared.Extensions;
using PayGuard.Shared.Infrastructure;
using PayGuard.Web.DTOs;

namespace PayGuard.Web.Tests.IntegrationTests;

/// <summary>
/// Base class for WebApplicationFactory-based integration tests.
/// Provides authenticated HttpClients for Admin, Buyer, Seller, and Anonymous roles,
/// plus JSON helpers and seed-data utilities.
/// </summary>
public abstract class IntegrationTestBase : IClassFixture<CustomWebApplicationFactory>, IDisposable
{
    protected readonly CustomWebApplicationFactory Factory;
    protected readonly HttpClient AdminClient;
    protected readonly HttpClient BuyerClient;
    protected readonly HttpClient SellerClient;
    protected readonly HttpClient AnonymousClient;

    protected static readonly Guid AdminId = Guid.Parse("A1111111-1111-1111-1111-111111111111");
    protected static readonly Guid BuyerId = Guid.Parse("B2222222-2222-2222-2222-222222222222");
    protected static readonly Guid SellerId = Guid.Parse("C3333333-3333-3333-3333-333333333333");

    /// <summary>Stable escrow IDs for the seeded test users (used by payment-link tests).</summary>
    protected static readonly string TestBuyerEscrowId = EscrowIdGenerator.Generate();
    protected static readonly string TestSellerEscrowId = EscrowIdGenerator.Generate();

    protected static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    protected IntegrationTestBase(CustomWebApplicationFactory factory)
    {
        Factory = factory;
        AdminClient = CreateAuthenticatedClient(AdminId, "Admin", new[]
        {
            "escrow:release", "escrow:cancel", "escrow:dispute", "escrow:auto-release",
            "wallet:transfer", "wallet:withdraw", "wallet:credit",
            "virtual-account:assign", "virtual-account:manage",
            "notifications:read"
        });
        BuyerClient = CreateAuthenticatedClient(BuyerId, "Buyer", new[]
        {
            "wallet:transfer", "escrow:dispute", "notifications:read"
        });
        SellerClient = CreateAuthenticatedClient(SellerId, "Seller", new[]
        {
            "escrow:release", "notifications:read"
        });
        AnonymousClient = Factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });
    }

    /// <summary>
    /// Creates an authenticated HttpClient for an arbitrary user id. Exposed so tests
    /// that need a UNIQUE user (e.g. a dedicated locked buyer for payment-link tokens,
    /// which are deterministic per buyer+seller pair) can mint their own client.
    /// </summary>
    protected HttpClient CreateAuthenticatedClient(Guid userId, string role, string[] scopes)
    {
        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });

        var claims = new TestAuthClaims
        {
            UserId = userId,
            Role = role,
            Claims = scopes.Select(s => new TestAuthClaim { Type = "scope", Value = s }).ToList()
        };

        var json = JsonSerializer.Serialize(claims, JsonOptions);
        var base64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(json));

        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue(TestAuthHandler.SchemeName, base64);

        return client;
    }

    // ── JSON Helpers ─────────────────────────────────────────────────────

    protected static StringContent ToJson(object value) =>
        new(JsonSerializer.Serialize(value, JsonOptions), Encoding.UTF8, "application/json");

    protected static async Task<T?> ReadAsAsync<T>(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        return JsonSerializer.Deserialize<T>(body, JsonOptions);
    }

    protected static async Task<ErrorResponse?> ReadErrorAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        if (string.IsNullOrEmpty(body)) return null;
        return JsonSerializer.Deserialize<ErrorResponse>(body, JsonOptions);
    }

    // ── Assertion Helpers ────────────────────────────────────────────────

    protected static async Task AssertOk<T>(HttpResponseMessage response, Action<T>? assertions = null)
    {
        response.EnsureSuccessStatusCode();
        var body = await ReadAsAsync<T>(response);
        Assert.NotNull(body);
        assertions?.Invoke(body!);
    }

    /// <summary>
    /// Reads the response body once and includes it in assertion failures so an
    /// unexpected status (e.g. a 429 from rate limiting or a 500 from a crashed
    /// hosted service) is self-diagnosing instead of a bare status mismatch.
    /// </summary>
    private static async Task<string> ReadBodyForDiagnosticsAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        return body.Length > 300 ? body[..300] + "…" : body;
    }

    protected static async Task AssertBadRequest(HttpResponseMessage response, string? expectedError = null)
    {
        if (response.StatusCode != System.Net.HttpStatusCode.BadRequest)
        {
            var body = await ReadBodyForDiagnosticsAsync(response);
            Assert.Fail($"Expected 400 BadRequest but got {(int)response.StatusCode} {response.StatusCode}. Body: {body}");
        }
        var error = await ReadErrorAsync(response);
        if (expectedError is not null && error is not null)
            Assert.Contains(expectedError, error.Error);
    }

    protected static async Task AssertUnauthorized(HttpResponseMessage response)
    {
        if (response.StatusCode != System.Net.HttpStatusCode.Unauthorized)
        {
            var body = await ReadBodyForDiagnosticsAsync(response);
            Assert.Fail($"Expected 401 Unauthorized but got {(int)response.StatusCode} {response.StatusCode}. Body: {body}");
        }
    }

    protected static async Task AssertForbidden(HttpResponseMessage response)
    {
        if (response.StatusCode != System.Net.HttpStatusCode.Forbidden)
        {
            var body = await ReadBodyForDiagnosticsAsync(response);
            Assert.Fail($"Expected 403 Forbidden but got {(int)response.StatusCode} {response.StatusCode}. Body: {body}");
        }
    }

    protected static async Task AssertNotFound(HttpResponseMessage response, string? expectedError = null)
    {
        if (response.StatusCode != System.Net.HttpStatusCode.NotFound)
        {
            var body = await ReadBodyForDiagnosticsAsync(response);
            Assert.Fail($"Expected 404 NotFound but got {(int)response.StatusCode} {response.StatusCode}. Body: {body}");
        }
        var error = await ReadErrorAsync(response);
        if (expectedError is not null && error is not null)
            Assert.Contains(expectedError, error.Error);
    }

    /// <summary>
    /// Idempotently creates an ApplicationUser with the given KYC status and escrow identity.
    /// Needed because KYC-gated flows (escrow creation, payment links) require the
    /// TestAuthHandler-fabricated user to actually exist in the InMemory identity store.
    /// </summary>
    /// <remarks>
    /// The dual-ID parameters are accepted for caller compatibility and collapsed onto the
    /// single canonical <c>EscrowIdentityId</c> (spec §2.1 — one escrow identity per user;
    /// the buyer/seller distinction belongs to the transaction, not the user row).
    /// </remarks>
    protected async Task EnsureUserAsync(Guid id, string email, string firstName, string lastName,
        KYCStatus kycStatus, string? escrowId = null, string? buyerEscrowId = null)
    {
        using var scope = Factory.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        if (await userManager.FindByIdAsync(id.ToString()) is not null) return;

        var user = new ApplicationUser
        {
            Id = id,
            UserName = email,
            Email = email,
            FirstName = firstName,
            LastName = lastName,
            EmailConfirmed = true,
            KYCStatus = kycStatus,
            EscrowIdentityId = escrowId ?? buyerEscrowId,
            CreatedAt = DateTime.UtcNow.AddDays(-60),
            TrustScore = 70
        };
        // A KYCStatus.Verified fixture must be a *genuine* complete KYC user: the derived
        // HasCompleteKycComponents gate (BVN verified + payout bank account) is the single
        // source of truth the controllers now enforce, so the row needs the component flags,
        // not just the stored status enum (which can be set without the components).
        if (kycStatus == KYCStatus.Verified)
        {
            user.BvnVerified = true;
            user.BankAccountNumber = "0123456789";
        }
        var result = await userManager.CreateAsync(user, "Test@1234567");
        if (!result.Succeeded)
            throw new InvalidOperationException(
                $"Failed to seed test user {email}: {string.Join("; ", result.Errors.Select(e => e.Description))}");
    }

    public virtual void Dispose()
    {
        AdminClient.Dispose();
        BuyerClient.Dispose();
        SellerClient.Dispose();
        AnonymousClient.Dispose();
    }
}

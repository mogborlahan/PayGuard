using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PayGuard.Admin.Domain;
using PayGuard.Admin.Infrastructure;
using PayGuard.Dispute.Infrastructure;
using PayGuard.Identity.Domain;
using PayGuard.KYC.Domain;
using PayGuard.KYC.Infrastructure;
using PayGuard.Shared.Enums;
using DisputeEntity = PayGuard.Dispute.Domain.Dispute;

namespace PayGuard.AdminApi.Tests.IntegrationTests;

/// <summary>
/// Contract tests for the audit deep-link feature (design-system §4.21/§5.4): every
/// destructive admin action must write an AuditLog row whose EntityId is the key the
/// UI passes to the "View audit log" toast deep-link. If one of these tests fails,
/// the deep-link silently lands on an empty audit search — per §5.4 that is a bug in
/// the action, not the audit view.
/// </summary>
public class AuditContractTests : IntegrationTestBase
{
    public AuditContractTests(CustomWebApplicationFactory factory) : base(factory) { }

    private HttpClient SuperAdminClient()
    {
        var client = Factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });
        var claims = new TestAuthClaims
        {
            UserId = Guid.NewGuid(),
            Role = "SuperAdmin",
            Claims = []
        };
        var json = JsonSerializer.Serialize(claims, JsonOptions);
        client.DefaultRequestHeaders.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue(TestAuthHandler.SchemeName, Convert.ToBase64String(Encoding.UTF8.GetBytes(json)));
        return client;
    }

    private async Task<Guid> SeedUserAsync(string email)
    {
        var userId = Guid.NewGuid();
        using var scope = Factory.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = new ApplicationUser
        {
            Id = userId,
            UserName = email,
            Email = email,
            FirstName = "Audit",
            LastName = "Contract",
            EmailConfirmed = true,
            CreatedAt = DateTime.UtcNow
        };
        var result = await userManager.CreateAsync(user, "Test@1234567");
        Assert.True(result.Succeeded, string.Join("; ", result.Errors.Select(e => e.Description)));
        return userId;
    }

    private async Task<List<AuditLog>> GetAuditRowsAsync(string action, string entityId)
    {
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AdminDbContext>();
        return await db.AuditLogs
            .Where(l => l.Action == action && l.EntityId == entityId)
            .OrderByDescending(l => l.CreatedAt)
            .ToListAsync();
    }

    // ── User lifecycle actions (EntityId = user id) ────────────────

    [Fact]
    public async Task DisableUser_WritesAuditRow_WithUserIdAsEntityId()
    {
        var target = await SeedUserAsync($"audit-dis-{Guid.NewGuid():N}@test.com");
        var superAdmin = SuperAdminClient();

        var response = await superAdmin.PostAsJsonAsync($"/api/v1/admin/users/{target}/disable",
            new { reason = "audit contract test" });

        response.EnsureSuccessStatusCode();

        var rows = await GetAuditRowsAsync("DisableUser", target.ToString());
        Assert.NotEmpty(rows);
        Assert.Equal("ApplicationUser", rows[0].EntityType);
    }

    [Fact]
    public async Task EnableUser_WritesAuditRow_WithUserIdAsEntityId()
    {
        var target = await SeedUserAsync($"audit-en-{Guid.NewGuid():N}@test.com");
        var superAdmin = SuperAdminClient();

        await superAdmin.PostAsJsonAsync($"/api/v1/admin/users/{target}/disable", new { reason = "pre" });
        var response = await superAdmin.PostAsync($"/api/v1/admin/users/{target}/enable", null);

        response.EnsureSuccessStatusCode();

        var rows = await GetAuditRowsAsync("EnableUser", target.ToString());
        Assert.NotEmpty(rows);
    }

    [Fact]
    public async Task RevokeTokens_WritesAuditRow_WithUserIdAsEntityId()
    {
        var target = await SeedUserAsync($"audit-rt-{Guid.NewGuid():N}@test.com");
        var superAdmin = SuperAdminClient();

        var response = await superAdmin.PostAsync($"/api/v1/admin/users/{target}/revoke-tokens", null);

        response.EnsureSuccessStatusCode();

        var rows = await GetAuditRowsAsync("RevokeUserTokens", target.ToString());
        Assert.NotEmpty(rows);
        Assert.Equal("ApplicationUser", rows[0].EntityType);
    }

    [Fact]
    public async Task ClearDevice_WritesAuditRow_WithUserIdAsEntityId()
    {
        var target = await SeedUserAsync($"audit-cd-{Guid.NewGuid():N}@test.com");
        var superAdmin = SuperAdminClient();

        var response = await superAdmin.PostAsync($"/api/v1/admin/users/{target}/clear-device", null);

        response.EnsureSuccessStatusCode();

        var rows = await GetAuditRowsAsync("ClearDeviceBinding", target.ToString());
        Assert.NotEmpty(rows);
    }

    [Fact]
    public async Task DeleteUser_WritesAuditRow_WithUserIdAsEntityId()
    {
        var email = $"audit-del-{Guid.NewGuid():N}@test.com";
        var target = await SeedUserAsync(email);
        var superAdmin = SuperAdminClient();

        var response = await superAdmin.DeleteAsync($"/api/v1/admin/users/{target}");
        response.EnsureSuccessStatusCode();

        var rows = await GetAuditRowsAsync("DeleteUser", target.ToString());
        Assert.NotEmpty(rows);
        // Hard delete succeeded (no FK refs on a fresh user) — details name the email.
        Assert.Contains(email, rows[0].Details);
    }

    // ── Session revocation (EntityId = session id) ─────────────────

    [Fact]
    public async Task RevokeSession_WithUnknownId_ReturnsNotFound_AndWritesNoAuditRow()
    {
        // Negative contract: revocation of a nonexistent session must NOT log a
        // RevokeUserSession row (the endpoint logs only after a successful revoke),
        // so the deep-link never points at an action that didn't happen.
        var unknownSessionId = Guid.NewGuid();
        var superAdmin = SuperAdminClient();

        var response = await superAdmin.PostAsJsonAsync($"/api/v1/admin/sessions/{unknownSessionId}/revoke",
            new { reason = "audit contract test" });

        Assert.Equal(System.Net.HttpStatusCode.NotFound, response.StatusCode);

        var rows = await GetAuditRowsAsync("RevokeUserSession", unknownSessionId.ToString());
        Assert.Empty(rows);
    }

    // ── Lockdown toggles (EntityId = lockdown.{aspect}) ────────────

    [Fact]
    public async Task ToggleLockdown_WritesAuditRow_WithLockdownKeyAsEntityId()
    {
        var superAdmin = SuperAdminClient();

        var response = await superAdmin.PostAsJsonAsync("/api/v1/admin/lockdown/toggle",
            new { aspect = "registration", enable = false, reason = "audit contract test" });

        response.EnsureSuccessStatusCode();

        var rows = await GetAuditRowsAsync("ToggleLockdown", "lockdown.registration");
        Assert.NotEmpty(rows);
        Assert.Equal("System", rows[0].EntityType);
    }

    [Fact]
    public async Task ToggleGlobalLockdown_WritesAuditRow_WithLockdownGlobalAsEntityId()
    {
        var superAdmin = SuperAdminClient();

        var response = await superAdmin.PostAsJsonAsync("/api/v1/admin/lockdown/global",
            new { enable = false, reason = "audit contract test" });

        response.EnsureSuccessStatusCode();

        var rows = await GetAuditRowsAsync("GlobalLockdown", "lockdown.global");
        Assert.NotEmpty(rows);
    }

    // ── Dispute lifecycle (EntityId = dispute id) ──────────────────

    [Fact]
    public async Task EscalateDispute_WritesAuditRow_WithDisputeIdAsEntityId()
    {
        var disputeId = await SeedOpenDisputeAsync();
        var superAdmin = SuperAdminClient();

        var response = await superAdmin.PostAsJsonAsync($"/api/v1/admin/disputes/{disputeId}/escalate",
            new { Notes = "audit contract escalation" });

        response.EnsureSuccessStatusCode();

        var rows = await GetAuditRowsAsync("EscalateDispute", disputeId.ToString());
        Assert.NotEmpty(rows);
        Assert.Equal("Dispute", rows[0].EntityType);
        Assert.Contains("audit contract escalation", rows[0].Details);
    }

    [Fact]
    public async Task DismissDispute_WritesAuditRow_WithDisputeIdAsEntityId()
    {
        var disputeId = await SeedOpenDisputeAsync();
        var superAdmin = SuperAdminClient();

        var response = await superAdmin.PostAsJsonAsync($"/api/v1/admin/disputes/{disputeId}/dismiss",
            new { Reason = "audit contract dismissal", AdminNotes = "no fault assigned" });

        response.EnsureSuccessStatusCode();

        var rows = await GetAuditRowsAsync("DismissDispute", disputeId.ToString());
        Assert.NotEmpty(rows);
        Assert.Equal("Dispute", rows[0].EntityType);
        Assert.Contains("audit contract dismissal", rows[0].Details);
    }

    // ── KYC review (EntityId = document id) ────────────────────────

    [Fact]
    public async Task ApproveKycDocument_WritesAuditRow_WithDocumentIdAsEntityId()
    {
        var (_, documentId) = await SeedKycDocumentAsync();
        var superAdmin = SuperAdminClient();

        var response = await superAdmin.PostAsync($"/api/v1/admin/kyc/{documentId}/approve", null);

        response.EnsureSuccessStatusCode();

        var rows = await GetAuditRowsAsync("ApproveKycDocument", documentId.ToString());
        Assert.NotEmpty(rows);
        Assert.Equal("KYCDocument", rows[0].EntityType);
    }

    // ── Break-glass (EntityId = aspect on activate) ────────────────

    [Fact]
    public async Task ActivateBreakGlass_WritesAuditRow_WithAspectAsEntityId()
    {
        var superAdmin = SuperAdminClient();
        // Aspect must parse as BreakGlassAspect; KycVendor is a safe drill aspect
        // (the audit EntityId is the aspect string itself — §5.4 contract).
        const string aspect = "KycVendor";

        var response = await superAdmin.PostAsJsonAsync("/api/v1/admin/break-glass/activate",
            new { aspect, reason = "audit contract drill activation", durationMinutes = 15, isDrill = true });

        response.EnsureSuccessStatusCode();

        var rows = await GetAuditRowsAsync("ActivateBreakGlass", aspect);
        Assert.NotEmpty(rows);
        Assert.Equal("BreakGlassAccess", rows[0].EntityType);
    }

    // ── helpers ────────────────────────────────────────────────────

    /// <summary>Seeds an open dispute (opened by a real user, transaction id is arbitrary for the test).</summary>
    private async Task<Guid> SeedOpenDisputeAsync()
    {
        var buyerId = await SeedUserAsync($"audit-buyer-{Guid.NewGuid():N}@test.com");
        var disputeId = Guid.NewGuid();

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DisputeDbContext>();
            var dispute = new DisputeEntity(disputeId, Guid.NewGuid(), buyerId, "Audit contract test dispute");
            await db.Disputes.AddAsync(dispute);
            await db.SaveChangesAsync();
        }
        return disputeId;
    }

    /// <summary>
    /// Seeds a pending KYC document via the KYC domain constructor. Returns (userId, documentId)
    /// — the documentId is the entity's generated Id, which is the audit row's EntityId.
    /// </summary>
    private async Task<(Guid userId, Guid documentId)> SeedKycDocumentAsync()
    {
        var userId = await SeedUserAsync($"audit-kyc-{Guid.NewGuid():N}@test.com");

        KYCDocument doc;
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<KYCDbContext>();
            doc = new KYCDocument(userId, DocumentType.Passport, "http://minio.local/kyc/audit-contract-passport.jpg");
            await db.KYCDocuments.AddAsync(doc);
            await db.SaveChangesAsync();
        }

        return (userId, doc.Id);
    }
}

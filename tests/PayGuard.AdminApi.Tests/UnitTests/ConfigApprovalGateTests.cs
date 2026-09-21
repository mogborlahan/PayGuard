using System.Security.Claims;
using PayGuard.Admin.Domain;
using PayGuard.AdminApi.Authorization;

namespace PayGuard.AdminApi.Tests.UnitTests;

/// <summary>
/// Tier-aware approval gate for config changes.
///
/// The review endpoint's attribute is the Tier-2 policy, so without this gate a Tier 3
/// (Critical) change — the lockdown bypass token, a kill-switch credential — could be approved
/// by a reviewer holding only Tier-2 approval rights. These tests pin the mapping and the
/// refusal, using synthetic permission sets so the rule is exercised independently of which
/// roles currently hold which permission.
/// </summary>
public class ConfigApprovalGateTests
{
    private static readonly HashSet<string> Tier2Only =
        new(StringComparer.Ordinal) { Permissions.SystemConfigTier2Approve };

    private static readonly HashSet<string> Tier2AndTier3 =
        new(StringComparer.Ordinal)
        {
            Permissions.SystemConfigTier2Approve,
            Permissions.SystemConfigTier3Approve,
        };

    [Fact]
    public void EachTierRequiresItsOwnPermission()
    {
        Assert.Equal(Permissions.SystemConfigTier2Approve,
            ConfigApprovalGate.RequiredPermission(ApprovalRequestType.ConfigChangeTier2));
        Assert.Equal(Permissions.SystemConfigTier3Approve,
            ConfigApprovalGate.RequiredPermission(ApprovalRequestType.ConfigChangeTier3));
    }

    [Fact]
    public void NonConfigApprovalsRequireTheGeneralApprovalPermission()
    {
        // The queue holds money-moving approvals too, so "not a config change" must not mean
        // "no permission needed" — it means MakerChecker.Approve.
        Assert.Equal(Permissions.MakerCheckerApprove,
            ConfigApprovalGate.RequiredPermission(ApprovalRequestType.ReleaseFunds));
        Assert.False(ConfigApprovalGate.CanApprove(new HashSet<string>(), ApprovalRequestType.ReleaseFunds));

        // Every request type must resolve to *some* permission, so a type added to the enum later
        // is protected by default rather than silently open to anyone who can see the queue.
        foreach (var type in Enum.GetValues<ApprovalRequestType>())
            Assert.False(string.IsNullOrWhiteSpace(ConfigApprovalGate.RequiredPermission(type)));
    }

    [Fact]
    public void ThePartialConfigApproverCanOnlyApproveTier2()
    {
        var permissions = ConfigApprovalGate.PermissionsFor(["ConfigApprover"]);

        // The capability it exists for.
        Assert.True(ConfigApprovalGate.CanApprove(permissions, ApprovalRequestType.ConfigChangeTier2));

        // Critical changes stay out of reach...
        Assert.False(ConfigApprovalGate.CanApprove(permissions, ApprovalRequestType.ConfigChangeTier3));

        // ...and so does everything the shared queue also contains. Without this the role could
        // approve a refund or release just because it can open the queue.
        Assert.False(ConfigApprovalGate.CanApprove(permissions, ApprovalRequestType.ReleaseFunds));
        Assert.False(ConfigApprovalGate.CanApprove(permissions, ApprovalRequestType.RefundTransaction));
        Assert.False(ConfigApprovalGate.CanApprove(permissions, ApprovalRequestType.CancelTransaction));
        Assert.False(ConfigApprovalGate.CanApprove(permissions, ApprovalRequestType.ResolveDisputeSeller));
        Assert.False(ConfigApprovalGate.CanApprove(permissions, ApprovalRequestType.ResolveDisputeBuyer));
    }

    [Fact]
    public void ThePartialConfigApproverCanSeeTheQueueButCannotProposeOrEdit()
    {
        var permissions = ConfigApprovalGate.PermissionsFor(["ConfigApprover"]);

        // May open the queue...
        Assert.Contains(Permissions.MakerCheckerView, permissions);
        // ...but opening it must not imply the general approval right.
        Assert.DoesNotContain(Permissions.MakerCheckerApprove, permissions);
        // A checker is not also a maker: it approves other people's changes, it cannot submit its own.
        Assert.DoesNotContain(Permissions.SystemConfigEdit, permissions);
        // ...and it certainly cannot flip a kill switch.
        Assert.DoesNotContain(Permissions.SystemConfigKillSwitch, permissions);
    }

    [Fact]
    public void OnlySuperAdminHoldsTier3AndTheKillSwitch()
    {
        foreach (var role in RolePermissions.AssignableRoles.Where(r => r != "SuperAdmin"))
        {
            Assert.False(RolePermissions.HasPermission(role, Permissions.SystemConfigTier3Approve), role);
            Assert.False(RolePermissions.HasPermission(role, Permissions.SystemConfigKillSwitch), role);
        }
    }

    [Fact]
    public void PingingAStillWaitingTransactionIsSeparateFromManagingTransactions()
    {
        // Support needs to ping on the buyer's behalf, but Transactions.Manage also gates ledger
        // split configuration, reconciliation and payment-ops retry — so it stays out of their reach.
        Assert.True(RolePermissions.HasPermission("SupportAgent", Permissions.TransactionsPing));
        Assert.False(RolePermissions.HasPermission("SupportAgent", Permissions.TransactionsManage));

        // Read-only roles must still be unable to change anything.
        Assert.False(RolePermissions.HasPermission("Viewer", Permissions.TransactionsPing));
        Assert.False(RolePermissions.HasPermission("Auditor", Permissions.TransactionsPing));

        // Whoever can manage transactions can also ping them.
        foreach (var role in RolePermissions.GetRolesWithPermission(Permissions.TransactionsManage))
            Assert.True(RolePermissions.HasPermission(role, Permissions.TransactionsPing), role);
    }

    [Fact]
    public void ATier2OnlyReviewerCannotApproveATier3Change()
    {
        Assert.True(ConfigApprovalGate.CanApprove(Tier2Only, ApprovalRequestType.ConfigChangeTier2));
        Assert.False(ConfigApprovalGate.CanApprove(Tier2Only, ApprovalRequestType.ConfigChangeTier3));
    }

    [Fact]
    public void ATier2AndTier3ReviewerCanApproveBothTiers()
    {
        Assert.True(ConfigApprovalGate.CanApprove(Tier2AndTier3, ApprovalRequestType.ConfigChangeTier2));
        Assert.True(ConfigApprovalGate.CanApprove(Tier2AndTier3, ApprovalRequestType.ConfigChangeTier3));
    }

    [Fact]
    public void AReviewerWithNoConfigApprovalPermissionIsRefused()
    {
        var viewerPermissions = ConfigApprovalGate.PermissionsFor(["Viewer"]);

        Assert.False(ConfigApprovalGate.CanApprove(viewerPermissions, ApprovalRequestType.ConfigChangeTier2));
        Assert.False(ConfigApprovalGate.CanApprove(viewerPermissions, ApprovalRequestType.ConfigChangeTier3));
    }

    [Fact]
    public void SuperAdminHoldsBothTiers()
    {
        var permissions = ConfigApprovalGate.PermissionsFor(["SuperAdmin"]);

        Assert.True(ConfigApprovalGate.CanApprove(permissions, ApprovalRequestType.ConfigChangeTier2));
        Assert.True(ConfigApprovalGate.CanApprove(permissions, ApprovalRequestType.ConfigChangeTier3));
    }

    [Fact]
    public void PermissionsAreUnitedAcrossRoles()
    {
        var permissions = ConfigApprovalGate.PermissionsFor(["Viewer", "SuperAdmin"]);

        Assert.Contains(Permissions.AuditView, permissions);
        Assert.Contains(Permissions.SystemConfigTier3Approve, permissions);
    }

    [Fact]
    public void RoleNamesResolveCaseInsensitivelyAndUnknownOnesFailClosed()
    {
        Assert.Contains(Permissions.SystemConfigEdit, ConfigApprovalGate.PermissionsFor(["superadmin"]));
        Assert.Empty(ConfigApprovalGate.PermissionsFor(["SuperAdmin2", "NotARole"]));
    }

    [Fact]
    public void RolesAreReadFromMappedAndRawClaimTypes()
    {
        var identity = new ClaimsIdentity(
        [
            new Claim(ClaimTypes.Role, "SuperAdmin"),
            new Claim("role", "Auditor"),
            new Claim("roles", "Viewer"),
        ]);

        var roles = ConfigApprovalGate.RolesOf(new ClaimsPrincipal(identity)).ToList();

        Assert.Contains("SuperAdmin", roles);
        Assert.Contains("Auditor", roles);
        Assert.Contains("Viewer", roles);
        Assert.Equal(3, roles.Count);
    }

    [Fact]
    public void TheAssignableRoleListMatchesThePermissionModel()
    {
        // The team-management endpoints validate against this, so it must not contain a role
        // nothing seeds or grants (it previously offered "ComplianceOfficer") and must not omit
        // a real one (it omitted FraudAnalyst).
        Assert.Equal(
            ["Admin", "Auditor", "ConfigApprover", "FraudAnalyst", "SuperAdmin", "SupportAgent", "Viewer"],
            RolePermissions.AssignableRoles);

        Assert.True(RolePermissions.TryGetCanonicalRole("superadmin", out var canonical));
        Assert.Equal("SuperAdmin", canonical);
        Assert.False(RolePermissions.TryGetCanonicalRole("ComplianceOfficer", out _));
        Assert.False(RolePermissions.TryGetCanonicalRole("", out _));
    }
}

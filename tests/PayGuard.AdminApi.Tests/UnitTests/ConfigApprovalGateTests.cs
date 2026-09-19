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
    public void NonConfigApprovalsHaveNoTierRequirement()
    {
        // Transaction/other approvals are governed by the endpoint's own policy, not by the tier gate.
        Assert.Null(ConfigApprovalGate.RequiredPermission(ApprovalRequestType.ReleaseFunds));
        Assert.True(ConfigApprovalGate.CanApprove(new HashSet<string>(), ApprovalRequestType.ReleaseFunds));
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
            ["Admin", "Auditor", "FraudAnalyst", "SuperAdmin", "SupportAgent", "Viewer"],
            RolePermissions.AssignableRoles);

        Assert.True(RolePermissions.TryGetCanonicalRole("superadmin", out var canonical));
        Assert.Equal("SuperAdmin", canonical);
        Assert.False(RolePermissions.TryGetCanonicalRole("ComplianceOfficer", out _));
        Assert.False(RolePermissions.TryGetCanonicalRole("", out _));
    }
}

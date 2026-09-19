using System.Security.Claims;
using PayGuard.Admin.Domain;

namespace PayGuard.AdminApi.Authorization;

/// <summary>
/// Tier-aware gate for the maker-checker review endpoint.
///
/// <c>ReviewConfigApproval</c> carries the Tier-2 approval policy, so every config-change
/// approval was authorized by that single check — a Tier 3 (Critical) change such as the
/// lockdown bypass token could be approved by a reviewer holding only Tier-2 approval rights.
/// The two permissions exist precisely so they can differ, so the required permission is
/// resolved from the request type and checked per request.
///
/// (Today both permissions are granted to SuperAdmin only, so no role exercises the difference.
/// The check is written against permissions rather than role names so it stays correct the
/// moment a partial approver role is introduced.)
/// </summary>
public static class ConfigApprovalGate
{
    /// <summary>
    /// The permission required to approve a config change of the given tier, or null when the
    /// request is not a config change (those are governed by the endpoint's own policy).
    /// </summary>
    public static string? RequiredPermission(ApprovalRequestType type) => type switch
    {
        ApprovalRequestType.ConfigChangeTier2 => Permissions.SystemConfigTier2Approve,
        ApprovalRequestType.ConfigChangeTier3 => Permissions.SystemConfigTier3Approve,
        _ => null,
    };

    /// <summary>
    /// True when the caller's permissions cover the required tier. Non-config approvals have no
    /// required permission here and are left to the endpoint's policy.
    /// </summary>
    public static bool CanApprove(IReadOnlySet<string> callerPermissions, ApprovalRequestType type)
    {
        var required = RequiredPermission(type);
        return required is null || callerPermissions.Contains(required);
    }

    /// <summary>
    /// The union of the permissions granted to the supplied roles. Unknown or differently-cased
    /// role names resolve to nothing (fail closed) rather than throwing.
    /// </summary>
    public static HashSet<string> PermissionsFor(IEnumerable<string> roles)
    {
        var permissions = new HashSet<string>(StringComparer.Ordinal);
        foreach (var role in roles)
        {
            if (RolePermissions.TryGetCanonicalRole(role, out var canonical))
                permissions.UnionWith(RolePermissions.GetPermissions(canonical));
        }

        return permissions;
    }

    /// <summary>
    /// The role names carried by a principal. The mapped and the raw claim types are both read:
    /// the JWT handler maps "role" onto <see cref="ClaimTypes.Role"/>, while role names can also
    /// arrive as-is depending on how the token was issued.
    /// </summary>
    public static IEnumerable<string> RolesOf(ClaimsPrincipal user) =>
        user.FindAll(ClaimTypes.Role).Select(c => c.Value)
            .Concat(user.FindAll("role").Select(c => c.Value))
            .Concat(user.FindAll("roles").Select(c => c.Value))
            .Distinct(StringComparer.OrdinalIgnoreCase);
}

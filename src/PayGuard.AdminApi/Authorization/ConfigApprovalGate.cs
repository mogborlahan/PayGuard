using System.Security.Claims;
using PayGuard.Admin.Domain;

namespace PayGuard.AdminApi.Authorization;

/// <summary>
/// Tier-aware gate for the maker-checker review endpoint.
///
/// <c>ReviewConfigApproval</c> serves one queue holding two very different things: config changes
/// and the money-moving transaction approvals (refunds, releases, dispute settlements). The
/// endpoint's own policy can only express one of them, so the permission actually needed is
/// resolved from the request type and checked per request.
///
/// The endpoint therefore requires only <see cref="Permissions.MakerCheckerView"/> ("may open the
/// queue"), and every request type maps to a permission here:
/// <list type="bullet">
/// <item>a Tier 2 (Sensitive) config change needs <c>SystemConfig.Tier2.Approve</c>;</item>
/// <item>a Tier 3 (Critical) config change needs <c>SystemConfig.Tier3.Approve</c> — the lockdown
/// bypass token could otherwise be approved by a reviewer holding only Tier-2 rights;</item>
/// <item>everything else needs <c>MakerChecker.Approve</c>, which the partial ConfigApprover role
/// does NOT hold, so opening the queue does not hand that role the transaction approvals.</item>
/// </list>
///
/// The mapping is written against permissions rather than role names so it stays correct however
/// the roles are rearranged later.
/// </summary>
public static class ConfigApprovalGate
{
    /// <summary>
    /// The permission required to action a request of the given type. Never null: an unmapped type
    /// falls back to <see cref="Permissions.MakerCheckerApprove"/>, so a request type added to the
    /// enum later is protected by default rather than silently open to anyone who can see the queue.
    /// </summary>
    public static string RequiredPermission(ApprovalRequestType type) => type switch
    {
        ApprovalRequestType.ConfigChangeTier2 => Permissions.SystemConfigTier2Approve,
        ApprovalRequestType.ConfigChangeTier3 => Permissions.SystemConfigTier3Approve,
        _ => Permissions.MakerCheckerApprove,
    };

    /// <summary>
    /// True when the caller's permissions cover the request type.
    /// </summary>
    public static bool CanApprove(IReadOnlySet<string> callerPermissions, ApprovalRequestType type)
        => callerPermissions.Contains(RequiredPermission(type));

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

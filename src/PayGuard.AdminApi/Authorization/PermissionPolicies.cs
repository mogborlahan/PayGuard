using Microsoft.AspNetCore.Authorization;

namespace PayGuard.AdminApi.Authorization;

/// <summary>
/// Registers permission-based authorization policies for the Admin API.
/// Each permission gets a named policy that requires at least one role
/// with that permission.
///
/// Usage: <c>[Authorize(Policy = Permissions.UsersView)]</c>
/// or use the action filter: <c>[RequirePermission(Permissions.UsersView)]</c>
/// </summary>
public static class PermissionPolicies
{
    /// <summary>
    /// Registers a policy for every known permission.
    /// Each policy succeeds if the user has any role that grants the permission.
    /// </summary>
    public static void AddAdminPermissionPolicies(this AuthorizationOptions options)
    {
        // Use reflection to get all permission constants
        var permissionFields = typeof(Permissions)
            .GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
            .Where(f => f.FieldType == typeof(string));

        foreach (var field in permissionFields)
        {
            var permission = (string)field.GetValue(null)!;
            var roles = RolePermissions.GetRolesWithPermission(permission);

            options.AddPolicy(permission, policy =>
                policy.RequireRole(roles));
        }
    }
}

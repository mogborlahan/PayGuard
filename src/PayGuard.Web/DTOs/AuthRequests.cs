using PayGuard.Shared.DTOs;

namespace PayGuard.Web.DTOs;

// Auth DTOs moved to PayGuard.Shared.DTOs — this file kept for IFormFile-free Web-specific re-exports.
// If you add Web-only DTOs here, keep them in this namespace.

/// <summary>Request to switch the user's active role (Buyer ↔ Seller).</summary>
public record SwitchRoleRequest(string Role);

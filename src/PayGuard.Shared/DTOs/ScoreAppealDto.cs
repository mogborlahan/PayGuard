using System.ComponentModel.DataAnnotations;

namespace PayGuard.Shared.DTOs;

/// <summary>
/// Request to resolve (grant or deny) a score appeal.
/// </summary>
public record ResolveAppealRequest(
    [StringLength(1000)] string? Notes = null);

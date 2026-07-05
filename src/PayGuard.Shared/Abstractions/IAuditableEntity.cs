/// <summary>
/// Provides audit timestamps (created and last updated) for entities
/// that require change tracking.
/// </summary>
namespace PayGuard.Shared.Abstractions;

public interface IAuditableEntity
{
    DateTime CreatedAt { get; }
    DateTime UpdatedAt { get; }
}

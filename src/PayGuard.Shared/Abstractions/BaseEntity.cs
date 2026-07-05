/// <summary>
/// Base class for all domain entities, providing a unique identifier,
/// creation timestamp, and last-updated timestamp.
/// </summary>
namespace PayGuard.Shared.Abstractions;

public abstract class BaseEntity
{
    public Guid Id { get; protected set; } = Guid.NewGuid();
    public DateTime CreatedAt { get; protected set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; protected set; } = DateTime.UtcNow;

    protected BaseEntity() { }

    protected BaseEntity(Guid id)
    {
        Id = id;
    }

    /// <summary>Sets UpdatedAt to now. Used by background services to mark processing time without changing entity state.</summary>
    public void Touch() => UpdatedAt = DateTime.UtcNow;
}

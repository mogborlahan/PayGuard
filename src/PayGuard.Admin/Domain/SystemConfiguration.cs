using PayGuard.Shared.Abstractions;

namespace PayGuard.Admin.Domain;

public class SystemConfiguration : BaseEntity
{
    public string Key { get; private set; }
    public string Value { get; private set; }
    public string? Description { get; private set; }
    public Guid? UpdatedBy { get; private set; }

    private SystemConfiguration()
    {
        Key = string.Empty;
        Value = string.Empty;
    }

    public SystemConfiguration(string key, string value, string? description = null)
    {
        Key = key;
        Value = value;
        Description = description;
    }

    public void Update(string value, Guid updatedBy, string? description = null)
    {
        Value = value;
        UpdatedBy = updatedBy;
        if (description is not null)
            Description = description;
        UpdatedAt = DateTime.UtcNow;
    }
}

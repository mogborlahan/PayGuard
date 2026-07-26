using PayGuard.Shared.Abstractions;

namespace PayGuard.Escrow.Domain;

/// <summary>
/// Passive, phone-number-keyed rider reputation tracking. No KYC — purely derived from
/// delivery/return outcomes linked to this phone number. Used as an additional input
/// to the fraud detection engine.
/// </summary>
public class RiderReputation : BaseEntity
{
    /// <summary>Unique phone number identifying this rider.</summary>
    public string PhoneNumber { get; private set; } = string.Empty;

    /// <summary>Total number of deliveries associated with this phone number.</summary>
    public int TotalDeliveriesCount { get; private set; }

    /// <summary>Number of deliveries that resulted in a dispute.</summary>
    public int DisputedDeliveriesCount { get; private set; }

    /// <summary>When this rider was last used in a delivery.</summary>
    public DateTime? LastUsedAt { get; private set; }

    /// <summary>When this rider was first seen.</summary>
    public DateTime FirstSeenAt { get; private set; }

    private RiderReputation() { }

    public RiderReputation(string phoneNumber)
    {
        PhoneNumber = phoneNumber;
        FirstSeenAt = DateTime.UtcNow;
        LastUsedAt = DateTime.UtcNow;
        TotalDeliveriesCount = 1;
    }

    /// <summary>
    /// Records a new delivery for this rider.
    /// </summary>
    public void RecordDelivery()
    {
        TotalDeliveriesCount++;
        LastUsedAt = DateTime.UtcNow;
        UpdatedAt = DateTime.UtcNow;
    }

    /// <summary>
    /// Increments the disputed deliveries counter.
    /// </summary>
    public void RecordDispute()
    {
        DisputedDeliveriesCount++;
        UpdatedAt = DateTime.UtcNow;
    }

    /// <summary>
    /// Derived dispute ratio (0.0 to 1.0). Returns 0 if no deliveries recorded.
    /// </summary>
    public decimal DisputeRatio =>
        TotalDeliveriesCount > 0
            ? (decimal)DisputedDeliveriesCount / TotalDeliveriesCount
            : 0m;
}

namespace PayGuard.KYC.Infrastructure;

/// <summary>
/// Configuration options for the KYC document expiry background service.
/// </summary>
public class KycExpiryOptions
{
    /// <summary>
    /// How often the service checks for expired documents. Default: 24 hours.
    /// </summary>
    public TimeSpan CheckInterval { get; set; } = TimeSpan.FromHours(24);

    /// <summary>
    /// The default expiry period for verified KYC documents. Default: 1 year.
    /// </summary>
    public TimeSpan DocumentExpiryPeriod { get; set; } = TimeSpan.FromDays(365);
}

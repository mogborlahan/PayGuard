using PayGuard.Payments.Application;

namespace PayGuard.Web.Models;

/// <summary>
/// View model for the escrow landing page at /pay/{token}.
/// Wraps the PaymentLinkResult with additional UI state.
/// </summary>
public class PaymentLinkLandingViewModel
{
    public PaymentLinkResult Link { get; }
    public bool RedeemedSuccessfully { get; init; }
    public Guid? TransactionId { get; init; }
    public string? ErrorMessage { get; }
    public int? ErrorCode { get; }

    // ── Auth-Gated Access (§4) ──────────────────────────────────────
    /// <summary>True when the link has already been paid (shows already-paid message).</summary>
    public bool AlreadyPaid { get; init; }

    /// <summary>True when authentication is required to view details.</summary>
    public bool RequiresAuth { get; init; }

    public PaymentLinkLandingViewModel(PaymentLinkResult link)
    {
        Link = link;
    }

    public PaymentLinkLandingViewModel(string errorMessage, int errorCode)
    {
        Link = null!;
        ErrorMessage = errorMessage;
        ErrorCode = errorCode;
    }
}

/// <summary>
/// View model for the seller dashboard at /seller/payment-links.
/// </summary>
public class PaymentLinkDashboardViewModel
{
    public List<PaymentLinkListItemResult> Links { get; init; } = [];
    public PaymentLinkAnalyticsResult Analytics { get; init; } = null!;
    public Guid UserId { get; init; }
}

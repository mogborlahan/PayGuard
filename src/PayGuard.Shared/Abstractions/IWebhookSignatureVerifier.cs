namespace PayGuard.Shared.Abstractions;

/// <summary>
/// Abstraction for verifying webhook HMAC signatures (§15).
/// Decouples webhook verification logic from specific payment providers,
/// enabling testing and reuse across adapters (Paystack, Flutterwave, etc.).
/// </summary>
public interface IWebhookSignatureVerifier
{
    /// <summary>
    /// Verifies an HMAC-SHA256 webhook signature against the raw body and shared secret.
    /// Uses constant-time comparison to prevent timing attacks.
    /// </summary>
    bool Verify(string payload, string signature, string secret);
}

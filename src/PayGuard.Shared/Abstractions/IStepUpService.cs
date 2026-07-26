namespace PayGuard.Shared.Abstractions;

/// <summary>
/// Step-up authentication service for high-risk operations (fund release,
/// payout changes, account modifications). Issues a short-lived step-up
/// token after successful OTP or password verification. Step-up tokens
/// expire after a configurable duration (default 5 minutes) and are single-use.
/// Optionally scoped to an action type for finer-grained control.
/// </summary>
public interface IStepUpService
{
    /// <summary>
    /// Initiates a step-up authentication flow by generating an OTP and
    /// sending it via the user's registered delivery channels. Returns
    /// the delivery channels used (e.g., "email", "sms").
    /// </summary>
    Task<string> InitiateStepUpAsync(Guid userId, string email, string phone, CancellationToken cancellationToken = default);

    /// <summary>
    /// Verifies the OTP provided by the user. If valid, issues a short-lived
    /// step-up token and returns it. Returns null if OTP is invalid/expired.
    /// </summary>
    Task<string?> VerifyStepUpOtpAsync(Guid userId, string otp, CancellationToken cancellationToken = default);

    /// <summary>
    /// Validates a step-up token for the given user. Returns true if the token
    /// is valid and has not expired. Consumes the token (single-use) on success.
    /// If actionType is provided, only tokens scoped to that action are accepted.
    /// </summary>
    Task<bool> ValidateStepUpTokenAsync(Guid userId, string token, string? actionType = null, CancellationToken cancellationToken = default);
}

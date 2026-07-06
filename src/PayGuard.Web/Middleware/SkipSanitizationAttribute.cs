namespace PayGuard.Web.Middleware;

/// <summary>
/// Attribute that marks an action or controller to skip input sanitization.
/// Use on auth, webhook, and other endpoints where raw input must be preserved
/// (e.g., password fields, webhook payloads, HMAC signatures).
///
/// Usage:
/// <code>
/// [SkipSanitization]
/// [HttpPost("login")]
/// public async Task&lt;IActionResult&gt; Login(LoginRequest request)
/// </code>
/// </summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class, AllowMultiple = false)]
public class SkipSanitizationAttribute : Attribute
{
}

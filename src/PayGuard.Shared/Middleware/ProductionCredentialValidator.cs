using Microsoft.Extensions.Configuration;

namespace PayGuard.Shared.Middleware;

/// <summary>
/// Validates that the application is not running in Production with test/sandbox credentials.
/// Called during application startup. Refuses to boot if any configured credential
/// matches known test/sandbox key patterns (e.g. sk_test_, pk_test_).
/// Follows the PayGuard Environment Separation Architecture spec (§3).
/// </summary>
public static class ProductionCredentialValidator
{
    /// <summary>
    /// Known test/sandbox key prefixes for integrated providers.
    /// </summary>
    private static readonly Dictionary<string, string[]> TestKeyPatterns = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Paystack:SecretKey"] = ["sk_test_"],
        ["Paystack:PublicKey"] = ["pk_test_"],
        ["Prembly:SecretKey"] = ["test_sk_"],
        ["Prembly:PublicKey"] = ["test_pk_"],
        ["AfricaTalking:ApiKey"] = ["sandbox_"],
        ["Twilio:AccountSid"] = ["AC"],
        ["Firebase:ServerKey"] = ["AAAA"],
    };

    /// <summary>
    /// Validates all configured credentials. Uses Console output since this runs at startup
    /// before the logging infrastructure is fully initialized.
    /// Returns true if validation passes (no test keys in Production, or not Production).
    /// </summary>
    public static bool Validate(IConfiguration configuration, string environmentName)
    {
        if (!string.Equals(environmentName, "Production", StringComparison.OrdinalIgnoreCase))
            return true;

        var hasIssue = false;

        foreach (var (configKey, testPrefixes) in TestKeyPatterns)
        {
            var value = configuration[configKey];
            if (string.IsNullOrEmpty(value)) continue;

            foreach (var prefix in testPrefixes)
            {
                if (value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    var maskedValue = value.Length > 8
                        ? value[..4] + "****" + value[^4..]
                        : "****";
                    Console.Error.WriteLine(
                        $"[FATAL] PRODUCTION STARTUP BLOCKED: {configKey} contains a test/sandbox credential ({maskedValue}). " +
                        $"The application will refuse to start. Set the correct production credential before restarting.");
                    hasIssue = true;
                }
            }
        }

        return !hasIssue;
    }
}

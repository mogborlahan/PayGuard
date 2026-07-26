namespace PayGuard.Identity.Application;

/// <summary>
/// Validates usernames per the username-validation-spec.md specification.
/// Centralized validation for registration and username-change flows.
/// Performs: format validation, confusable character normalization, 
/// reserved word blocking, and suffix/extension blocking.
/// </summary>
public class UsernameValidator
{
    /// <summary>Regex: ^[a-z0-9_-]{3,20}$ — lowercase letters, digits, underscore, hyphen.</summary>
    private static readonly System.Text.RegularExpressions.Regex FormatRegex = new(
        @"^[a-z0-9_-]{3,20}$",
        System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>
    /// Reserved words that cannot appear anywhere in a username (substring match).
    /// These prevent impersonation of official/support accounts.
    /// </summary>
    private static readonly HashSet<string> ReservedWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "admin", "administrator", "support", "escrow", "moderator",
        "system", "official", "staff", "security", "verify", "verified",
        "help", "billing", "payment", "refund", "payguard", "root",
        "superuser", "manager", "operator", "service", "info",
        "contact", "customer", "noreply", "no-reply",
    };

    /// <summary>
    /// Suffixes that, if a username ends with them, cause rejection.
    /// Prevents usernames that imply official/business status.
    /// </summary>
    private static readonly HashSet<string> BlockedSuffixes = new(StringComparer.OrdinalIgnoreCase)
    {
        ".com", ".net", ".org", ".gov", ".edu", ".io",
        "_vip", "_official", "_support", "_admin", "_team",
        "_staff", "_bot", "_system", "_help",
    };

    /// <summary>
    /// Confusable character map for basic homograph normalization.
    /// Folds visually similar characters to canonical forms.
    /// This is a simplified map; production would use ICU4N SpoofChecker.
    /// </summary>
    private static readonly Dictionary<char, string> ConfusablesMap = new()
    {
        // Numbers vs letters
        ['0'] = "o", ['1'] = "l", ['2'] = "z", ['3'] = "e",
        ['4'] = "a", ['5'] = "s", ['6'] = "g", ['7'] = "t",
        ['8'] = "b", ['9'] = "g",
        // Lookalike Latin
        ['l'] = "l", ['I'] = "l", // lowercase L and capital I
        ['|'] = "l", // pipe
        ['!'] = "l",
        ['O'] = "o", // capital O
        ['Q'] = "o",
        // Cyrillic lookalikes (common homoglyphs)
        ['А'] = "a", // Cyrillic А
        ['В'] = "b", // Cyrillic В
        ['Е'] = "e", // Cyrillic Е
        ['К'] = "k", // Cyrillic К
        ['М'] = "m", // Cyrillic М
        ['Н'] = "h", // Cyrillic Н
        ['О'] = "o", // Cyrillic О
        ['Р'] = "p", // Cyrillic Р
        ['С'] = "c", // Cyrillic С
        ['Т'] = "t", // Cyrillic Т
        ['У'] = "y", // Cyrillic У
        ['Х'] = "x", // Cyrillic Х
        ['а'] = "a", // Cyrillic а
        ['е'] = "e", // Cyrillic е
        ['о'] = "o", // Cyrillic о
        ['р'] = "p", // Cyrillic р
        ['с'] = "c", // Cyrillic с
        ['у'] = "y", // Cyrillic у
        ['х'] = "x", // Cyrillic х
        // Greek lookalikes
        ['Α'] = "a", // Greek Alpha
        ['Β'] = "b", // Greek Beta
        ['Ε'] = "e", // Greek Epsilon
        ['Κ'] = "k", // Greek Kappa
        ['Μ'] = "m", // Greek Mu
        ['Ν'] = "n", // Greek Nu
        ['Ο'] = "o", // Greek Omicron
        ['Ρ'] = "p", // Greek Rho
        ['Τ'] = "t", // Greek Tau
        ['Υ'] = "y", // Greek Upsilon
        ['Χ'] = "x", // Greek Chi
    };

    /// <summary>
    /// Validates a username against all rules.
    /// Returns (isValid, errorMessage).
    /// </summary>
    public static (bool IsValid, string? ErrorMessage) Validate(string rawInput)
    {
        if (string.IsNullOrWhiteSpace(rawInput))
            return (false, "Username is required");

        // Step 1: Auto-lowercase and format check
        var normalized = rawInput.Trim().ToLowerInvariant();

        if (!FormatRegex.IsMatch(normalized))
        {
            if (normalized.Length < 3)
                return (false, "Username must be at least 3 characters");
            if (normalized.Length > 20)
                return (false, "Username must be at most 20 characters");
            return (false, "Username can only contain lowercase letters, digits, underscore (_), and hyphen (-)");
        }

        // Step 2: Confusables normalization
        var confusableNormalized = NormalizeConfusables(normalized);

        // Step 3: Reserved word check (on confusable-normalized form)
        foreach (var reserved in ReservedWords)
        {
            if (confusableNormalized.Contains(reserved, StringComparison.OrdinalIgnoreCase))
            {
                return (false, "Username unavailable");  // Generic error — don't reveal which word
            }
        }

        // Step 4: Suffix/extension check (on confusable-normalized form)
        foreach (var suffix in BlockedSuffixes)
        {
            if (confusableNormalized.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                return (false, "Username cannot end with that suffix");
            }
        }

        return (true, null);
    }

    /// <summary>
    /// Normalizes a username by folding confusable characters to their canonical forms.
    /// Used for uniqueness comparison and storage lookup.
    /// </summary>
    public static string NormalizeConfusables(string input)
    {
        if (string.IsNullOrEmpty(input))
            return input;

        var result = new System.Text.StringBuilder(input.Length);
        foreach (var c in input)
        {
            if (ConfusablesMap.TryGetValue(c, out var replacement))
            {
                result.Append(replacement);
            }
            else
            {
                result.Append(c);
            }
        }
        return result.ToString();
    }

    /// <summary>
    /// Computes the canonical storage key for uniqueness checks.
    /// Lowercase, strips separators (_, -), then confusables-normalizes.
    /// </summary>
    public static string ToCanonicalKey(string username)
    {
        if (string.IsNullOrEmpty(username))
            return username;

        // Lowercase
        var lowered = username.Trim().ToLowerInvariant();
        // Strip separators
        var stripped = lowered.Replace("_", "").Replace("-", "");
        // Confusables-normalize
        return NormalizeConfusables(stripped);
    }
}

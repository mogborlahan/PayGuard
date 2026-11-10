using PayGuard.Admin.Domain;

namespace PayGuard.Admin.Infrastructure.Logging;

/// <summary>
/// Maps exception types and ILogger scopes/categories to an <see cref="ErrorCategory"/>.
/// Kept in one place so the HTTP exception middleware and the Serilog error sink
/// classify errors identically for the admin Error Events dashboard.
/// </summary>
public static class ErrorCategoryMapper
{
    /// <summary>
    /// Maps a .NET exception to an <see cref="ErrorCategory"/> using only its type name
    /// (avoids requiring direct package reference checks that might not be loaded).
    /// </summary>
    public static ErrorCategory FromException(Exception? ex)
    {
        if (ex is null) return ErrorCategory.Unknown;

        return ex.GetType().Name switch
        {
            "UnauthorizedAccessException" => ErrorCategory.Authorization,
            "ArgumentException" or "ArgumentNullException" or "ArgumentOutOfRangeException" => ErrorCategory.Validation,
            "SecurityTokenException" or "SecurityTokenExpiredException" or "SecurityTokenSignatureKeyNotFoundException" => ErrorCategory.Authentication,
            "KeyNotFoundException" => ErrorCategory.Internal,
            "TimeoutException" => ErrorCategory.ExternalService,
            "HttpRequestException" => ErrorCategory.ExternalService,
            "InvalidOperationException" => ErrorCategory.Internal,
            "NpgsqlException" or "PostgresException" => ErrorCategory.Database,
            "DbException" => ErrorCategory.Database,
            _ => FromSourceContextHint(ex.Source) ?? ErrorCategory.Unknown,
        };
    }

    /// <summary>
    /// Maps an ILogger source-context (category name such as "PayGuard.Web.Infrastructure.X")
    /// to a functional category, best-effort. Returns null when no keyword matches.
    /// </summary>
    public static ErrorCategory? FromCategoryName(string? categoryName)
    {
        if (string.IsNullOrWhiteSpace(categoryName)) return null;

        var name = categoryName.ToLowerInvariant();
        if (name.Contains("identity") || name.Contains("auth") || name.Contains("session")) return ErrorCategory.Session;
        if (name.Contains("payment") || name.Contains("paystack") || name.Contains("adapter")) return ErrorCategory.Payment;
        if (name.Contains("escrow")) return ErrorCategory.Escrow;
        if (name.Contains("kyc")) return ErrorCategory.KYC;
        if (name.Contains("dispute") || name.Contains("appeal")) return ErrorCategory.Dispute;
        if (name.Contains("notification") || name.Contains("email") || name.Contains("sms") || name.Contains("mail")) return ErrorCategory.Notification;
        if (name.Contains("telephon") || name.Contains("asterisk") || name.Contains("voice") || name.Contains("sip")) return ErrorCategory.Telephony;
        if (name.Contains("config")) return ErrorCategory.Configuration;
        if (name.Contains("validation")) return ErrorCategory.Validation;
        if (name.StartsWith("microsoft.entityframeworkcore", StringComparison.Ordinal))
            return ErrorCategory.Database;
        if (name.Contains("dbcontext") || name.Contains("repository") || name.Contains("npg")) return ErrorCategory.Database;
        return null;
    }

    private static ErrorCategory? FromSourceContextHint(string? source)
    {
        // Exception.Source is rarely populated; fall back to Unknown by default.
        return FromCategoryName(source);
    }
}
using Npgsql;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace PayGuard.Web.Infrastructure;

/// <summary>
/// Custom configuration provider that reads rate limit values from the SuperAdmin
/// Configuration System (admin.system_configurations table) at startup.
///
/// This bridges the gap between the SuperAdmin database config and ASP.NET Core's
/// rate limiter middleware. Rate limit values set in the database via the admin
/// Configuration UI will be picked up on the next application restart.
///
/// Keys matching the pattern "RATE_LIMIT_*" are mapped to "RateLimiting:*" configuration
/// keys that the Program.cs rate limiter setup reads via cfg.GetValue&lt;int&gt;(...).
///
/// See scripts/seed-rate-limit-configs.sql for the config key registry.
/// </summary>
public class DbConfigurationProvider : ConfigurationProvider, IDisposable
{
    private readonly string _connectionString;
    private readonly IDictionary<string, string> _keyMappings;
    private readonly ILogger<DbConfigurationProvider> _logger;
    private bool _disposed;

    /// <summary>
    /// Initializes the provider with the database connection string.
    /// Supports both User API (RATE_LIMIT_USER_*) and Admin API (RATE_LIMIT_ADMIN_*) keys.
    /// </summary>
    public DbConfigurationProvider(string connectionString)
        : this(connectionString, LoggerFactory.Create(logging => logging.AddConsole()).CreateLogger<DbConfigurationProvider>())
    {
    }

    /// <summary>
    /// Initializes the provider with the database connection string and logger.
    /// </summary>
    public DbConfigurationProvider(string connectionString, ILogger<DbConfigurationProvider> logger)
    {
        _connectionString = connectionString;
        _logger = logger;
        _keyMappings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            // User API rate limits
            ["RATE_LIMIT_USER_GLOBAL_PER_MIN"] = "RateLimiting:Global:PermitLimit",
            ["RATE_LIMIT_USER_AUTH_PER_MIN"] = "RateLimiting:Auth:PermitLimit",
            ["RATE_LIMIT_USER_LOGIN_PER_MIN"] = "RateLimiting:AuthLogin:PermitLimit",
            ["RATE_LIMIT_USER_REGISTER_PER_MIN"] = "RateLimiting:AuthRegister:PermitLimit",
            ["RATE_LIMIT_USER_FORGOT_PASSWORD_PER_5MIN"] = "RateLimiting:AuthForgotPassword:PermitLimit",
            ["RATE_LIMIT_USER_RESET_PASSWORD_PER_5MIN"] = "RateLimiting:AuthResetPassword:PermitLimit",
            ["RATE_LIMIT_USER_WEBHOOK_PER_MIN"] = "RateLimiting:Webhook:PermitLimit",
            ["RATE_LIMIT_USER_PAYLINK_PER_MIN"] = "RateLimiting:PayLink:PermitLimit",
            // Buyer ID Lookup rate limits (§5 of buyer lock spec)
            ["RATE_LIMIT_BUYER_ID_LOOKUP_PER_MIN"] = "RateLimiting:BuyerIdLookup:PermitLimit",
            ["RATE_LIMIT_BUYER_ID_LOOKUP_WINDOW_MINUTES"] = "RateLimiting:BuyerIdLookup:WindowMinutes",
            // Admin API rate limits
            ["RATE_LIMIT_ADMIN_GLOBAL_PER_MIN"] = "RateLimiting:Global:PermitLimit",
            ["RATE_LIMIT_ADMIN_LOGIN_PER_MIN"] = "RateLimiting:AdminLogin:PermitLimit",
            // Other security configs
            ["FAILED_LOGIN_LOCKOUT_THRESHOLD"] = "Security:LockoutThreshold",
            ["FAILED_LOGIN_LOCKOUT_WINDOW_MINUTES"] = "Security:LockoutWindowMinutes",
            ["NIN_BVN_MAX_ATTEMPTS_PER_24H"] = "Security:NinBvnMaxAttemptsPer24H",
        };
    }

    /// <summary>
    /// Loads rate limit configuration from the database.
    /// Silently handles connection failures — the rate limiter will use defaults
    /// from Program.cs if the database is unavailable.
    /// </summary>
    public override void Load()
    {
        try
        {
            using var conn = new NpgsqlConnection(_connectionString);
            conn.Open();

            using var cmd = conn.CreateCommand();
            cmd.CommandText = @"
                SELECT ""Key"", ""Value""
                FROM admin.system_configurations
                WHERE ""Key"" LIKE 'RATE_LIMIT_USER_%'
                  OR ""Key"" = 'FAILED_LOGIN_LOCKOUT_THRESHOLD'
                  OR ""Key"" = 'FAILED_LOGIN_LOCKOUT_WINDOW_MINUTES'
                  OR ""Key"" = 'NIN_BVN_MAX_ATTEMPTS_PER_24H'";

            var data = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);

            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var dbKey = reader.GetString(0);
                var dbValue = reader.GetString(1);

                // Map to ASP.NET Core configuration keys
                if (_keyMappings.TryGetValue(dbKey, out var configKey))
                {
                    data[configKey] = dbValue;
                }
            }

            Data = data;
        }
        catch (Exception ex)
        {
            // Database unavailable — rate limiter will use defaults from Program.cs.
            // Log the failure so operators know the system is running with defaults.
            // This is expected during first startup before migrations have run.
            _logger.LogWarning(ex, "DbConfigurationProvider.Load — database unavailable, using rate limiter defaults");
            Data = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        }
    }

    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
        }
        GC.SuppressFinalize(this);
    }
}

/// <summary>
/// Extension method to add the DbConfigurationProvider to the configuration builder.
/// </summary>
public static class DbConfigurationExtensions
{
    /// <summary>
    /// Adds rate limit configuration from the admin.system_configurations database table.
    /// Must be called after the connection string is configured (after AddJsonFile, AddEnvironmentVariables).
    /// </summary>
    public static IConfigurationBuilder AddDbRateLimits(
        this IConfigurationBuilder builder,
        string connectionString)
    {
        if (string.IsNullOrEmpty(connectionString))
            return builder;

        return builder.Add(new DbConfigurationSource(connectionString));
    }
}

/// <summary>
/// Configuration source that creates a DbConfigurationProvider with the given connection string.
/// </summary>
public class DbConfigurationSource : IConfigurationSource
{
    private readonly string _connectionString;

    public DbConfigurationSource(string connectionString)
    {
        _connectionString = connectionString;
    }

    public IConfigurationProvider Build(IConfigurationBuilder builder)
    {
        return new DbConfigurationProvider(_connectionString);
    }
}

using Npgsql;
using Microsoft.Extensions.Configuration;

namespace PayGuard.AdminApi.Infrastructure;

/// <summary>
/// Custom configuration provider that reads rate limit values from the SuperAdmin
/// Configuration System (admin.system_configurations table) at startup.
///
/// This bridges the gap between the SuperAdmin database config and ASP.NET Core's
/// rate limiter middleware. Rate limit values set in the database via the admin
/// Configuration UI will be picked up on the next application restart.
///
/// Keys matching "RATE_LIMIT_ADMIN_*" are mapped to "RateLimiting:*" configuration
/// keys that the Program.cs rate limiter setup reads via cfg.GetValue&lt;int&gt;(...).
///
/// See scripts/seed-rate-limit-configs.sql for the config key registry.
/// </summary>
public class AdminDbConfigurationProvider : ConfigurationProvider, IDisposable
{
    private readonly string _connectionString;
    private readonly IDictionary<string, string> _keyMappings;
    private bool _disposed;

    public AdminDbConfigurationProvider(string connectionString)
    {
        _connectionString = connectionString;
        _keyMappings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["RATE_LIMIT_ADMIN_GLOBAL_PER_MIN"] = "RateLimiting:Global:PermitLimit",
            ["RATE_LIMIT_ADMIN_LOGIN_PER_MIN"] = "RateLimiting:AdminLogin:PermitLimit",
        };
    }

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
                WHERE ""Key"" LIKE 'RATE_LIMIT_ADMIN_%'
                  OR ""Key"" = 'FAILED_LOGIN_LOCKOUT_THRESHOLD'
                  OR ""Key"" = 'FAILED_LOGIN_LOCKOUT_WINDOW_MINUTES'";

            var data = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);

            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var dbKey = reader.GetString(0);
                var dbValue = reader.GetString(1);

                if (_keyMappings.TryGetValue(dbKey, out var configKey))
                {
                    data[configKey] = dbValue;
                }
            }

            Data = data;
        }
        catch (Exception)
        {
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

public class AdminDbConfigurationSource : IConfigurationSource
{
    private readonly string _connectionString;

    public AdminDbConfigurationSource(string connectionString)
    {
        _connectionString = connectionString;
    }

    public IConfigurationProvider Build(IConfigurationBuilder builder)
    {
        return new AdminDbConfigurationProvider(_connectionString);
    }
}

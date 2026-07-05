using System.Net;

namespace PayGuard.Web.Middleware;

/// <summary>
/// Restricts access to admin routes (paths starting with /api/admin or /admin)
/// to requests originating from localhost or a configured list of trusted
/// private network ranges (CIDR notation). This provides defense-in-depth
/// beyond role-based authorization — even if an attacker obtains valid Admin
/// JWT credentials, they cannot reach admin endpoints from the public internet.
///
/// Uses .NET 10's built-in <see cref="System.Net.IPNetwork"/> for CIDR matching.
/// </summary>
public class AdminHostRestrictionMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<AdminHostRestrictionMiddleware> _logger;
    private readonly List<IPNetwork> _allowedNetworks;

    /// <summary>
    /// Default private network ranges allowed to access admin routes.
    /// Loopback (127.0.0.0/8, ::1) is always allowed via IPAddress.IsLoopback()
    /// and does not need to be listed here.
    /// Override via configuration: AdminAccess:AllowedNetworks
    /// </summary>
    private static readonly string[] DefaultCidrRanges =
    [
        "10.0.0.0/8",      // Corporate VPN, VPC, Tailscale, etc.
        "172.16.0.0/12",   // Private networks
        "192.168.0.0/16",  // Docker networks, LAN
        "172.17.0.0/16",   // Docker host bridge
    ];

    public AdminHostRestrictionMiddleware(
        RequestDelegate next,
        IConfiguration configuration,
        ILogger<AdminHostRestrictionMiddleware> logger)
    {
        _next = next;
        _logger = logger;

        var networks = new List<IPNetwork>();

        // Parse default CIDR ranges
        foreach (var cidr in DefaultCidrRanges)
        {
            if (IPNetwork.TryParse(cidr, out var network))
                networks.Add(network);
        }

        // Add any custom networks from configuration
        var configuredNetworks = configuration.GetSection("AdminAccess:AllowedNetworks").Get<string[]>();
        if (configuredNetworks is not null)
        {
            foreach (var cidr in configuredNetworks)
            {
                if (IPNetwork.TryParse(cidr, out var network))
                    networks.Add(network);
                else
                    _logger.LogWarning("Invalid CIDR in AdminAccess:AllowedNetworks: {Cidr}", cidr);
            }
        }

        _allowedNetworks = networks;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        var path = context.Request.Path.Value;

        // Only intercept admin routes
        if (path is not null && IsAdminRoute(path))
        {
            var remoteIp = context.Connection.RemoteIpAddress;

            if (remoteIp is null || !IsAllowedNetwork(remoteIp))
            {
                _logger.LogWarning(
                    "Blocked admin request from {RemoteIp} to {Path}",
                    remoteIp,
                    path);

                context.Response.StatusCode = 403;
                context.Response.ContentType = "application/json";
                await context.Response.WriteAsync(
                    """{"error":"Forbidden","message":"Admin routes are only accessible from internal networks (localhost/VPN)."}""");
                return;
            }
        }

        await _next(context);
    }

    private static bool IsAdminRoute(string path)
    {
        return path.StartsWith("/api/admin", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("/admin", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("/hubs/admin", StringComparison.OrdinalIgnoreCase);
    }

    private bool IsAllowedNetwork(IPAddress address)
    {
        // Localhost is always allowed
        if (IPAddress.IsLoopback(address))
            return true;

        // Check against all configured private network ranges
        foreach (var network in _allowedNetworks)
        {
            if (network.Contains(address))
                return true;
        }

        return false;
    }
}

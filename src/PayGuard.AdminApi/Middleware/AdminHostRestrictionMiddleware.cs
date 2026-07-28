using System.Net;

namespace PayGuard.AdminApi.Middleware;

/// <summary>
/// Restricts access to admin routes to localhost or trusted private network ranges.
/// Defense-in-depth beyond role-based authorization.
/// </summary>
public class AdminHostRestrictionMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<AdminHostRestrictionMiddleware> _logger;
    private readonly List<IPNetwork> _allowedNetworks;
    private readonly IHostEnvironment _env;

    private static readonly string[] DefaultCidrRanges =
    [
        "10.0.0.0/8",
        "172.16.0.0/12",
        "192.168.0.0/16",
        "172.17.0.0/16",
    ];

    public AdminHostRestrictionMiddleware(
        RequestDelegate next,
        IConfiguration configuration,
        IHostEnvironment env,
        ILogger<AdminHostRestrictionMiddleware> logger)
    {
        _next = next;
        _logger = logger;
        _env = env;

        var networks = new List<IPNetwork>();
        foreach (var cidr in DefaultCidrRanges)
        {
            if (IPNetwork.TryParse(cidr, out var network))
                networks.Add(network);
        }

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
        // Allow all requests in non-production environments (Development, Test, Staging)
        if (!_env.IsProduction())
        {
            await _next(context);
            return;
        }

        var path = context.Request.Path.Value;

        if (path is not null && IsAdminRoute(path))
        {
            var remoteIp = context.Connection.RemoteIpAddress;

            if (remoteIp is null || !IsAllowedNetwork(remoteIp))
            {
                _logger.LogWarning(
                    "Blocked admin request from {RemoteIp} to {Path}",
                    remoteIp, path);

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
        // Match /api/admin, /api/v1/admin, /api/v2/admin, etc.
        if (path.StartsWith("/api/", StringComparison.OrdinalIgnoreCase))
        {
            var afterApi = path.AsSpan("/api/".Length);
            // Skip version prefix if present: api/v1/admin -> admin
            if (afterApi.Length > 2 && afterApi[0] == 'v' && afterApi[1] == '/')
                afterApi = afterApi[2..]; // Remove "vN/"
            if (afterApi.StartsWith("admin", StringComparison.OrdinalIgnoreCase))
                return true;
        }
        // Match /admin (static files) and /hubs/admin (SignalR)
        return path.StartsWith("/admin", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("/hubs/admin", StringComparison.OrdinalIgnoreCase);
    }

    private bool IsAllowedNetwork(IPAddress address)
    {
        if (IPAddress.IsLoopback(address))
            return true;

        foreach (var network in _allowedNetworks)
        {
            if (network.Contains(address))
                return true;
        }

        return false;
    }
}

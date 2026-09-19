using System.Net;

namespace PayGuard.AdminApi.Middleware;

/// <summary>
/// Network-level admission control for the entire Admin API host: only requests from
/// localhost or a trusted private network range may reach a privileged endpoint.
///
/// This is deliberately HOST-WIDE rather than path-based. The previous version matched only
/// "/admin*" and "/api[/vN]/admin*", which left every privileged controller whose route does
/// not start with "admin" open to the public internet — api/Adapter, api/credential-admin,
/// api/delegation-admin, api/Rules, api/ScoreAppealAdmin, api/ScoringConfigAdmin and
/// api/SplitAdmin (several of them gated only by ConfigEdit). This process serves admin
/// traffic only, so the default is deny and only probe paths are exempt.
///
/// Configuration:
///   AdminAccess:AllowedNetworks            — extra CIDRs (in addition to the RFC1918 defaults)
///   AdminAccess:EnforceNetworkRestriction  — explicit true/false; defaults to on outside Development/Test
///   AdminAccess:TrustedProxies             — CIDRs whose X-Forwarded-For header may be believed
/// </summary>
public class AdminHostRestrictionMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<AdminHostRestrictionMiddleware> _logger;
    private readonly List<IPNetwork> _allowedNetworks;
    private readonly List<IPNetwork> _trustedProxies;
    private readonly List<string> _publicPathPrefixes;
    private readonly bool _enabled;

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

        _allowedNetworks = ParseNetworks(
            DefaultCidrRanges.Concat(configuration.GetSection("AdminAccess:AllowedNetworks").Get<string[]>() ?? []),
            "AdminAccess:AllowedNetworks");

        // Empty by default: unless an operator names the proxy, X-Forwarded-For is ignored.
        // Believing it unconditionally would let any caller forge its own source address and
        // walk straight through the allowlist.
        _trustedProxies = ParseNetworks(
            configuration.GetSection("AdminAccess:TrustedProxies").Get<string[]>() ?? [],
            "AdminAccess:TrustedProxies");

        _publicPathPrefixes = ["/api/health"];
        if (!env.IsProduction())
            _publicPathPrefixes.Add("/swagger");

        var configured = configuration.GetValue<bool?>("AdminAccess:EnforceNetworkRestriction");
        _enabled = configured ?? !(env.IsDevelopment() || env.IsEnvironment("Test"));

        if (configured == false)
            _logger.LogWarning(
                "Admin network restriction is DISABLED (AdminAccess:EnforceNetworkRestriction=false). " +
                "Every admin endpoint is reachable from any network — only run this way behind an " +
                "authenticating proxy.");
        else if (_enabled)
            _logger.LogInformation(
                "Admin network restriction is ENFORCED; allowed networks: {Networks}; trusted proxies: {Proxies}",
                string.Join(", ", _allowedNetworks), string.Join(", ", _trustedProxies));
    }

    public async Task InvokeAsync(HttpContext context)
    {
        if (!_enabled || IsPublicPath(context.Request.Path))
        {
            await _next(context);
            return;
        }

        var remoteIp = GetClientIp(context);
        if (remoteIp is null || !IsAllowedNetwork(remoteIp))
        {
            _logger.LogWarning(
                "Blocked admin request from {RemoteIp} to {Method} {Path}",
                remoteIp, context.Request.Method, context.Request.Path);

            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            context.Response.ContentType = "application/json";
            await context.Response.WriteAsync(
                """{"error":"Forbidden","message":"This API is only reachable from internal networks (localhost/VPN)."}""");
            return;
        }

        await _next(context);
    }

    /// <summary>Liveness/readiness probes and (outside Production) Swagger stay reachable.</summary>
    private bool IsPublicPath(PathString path)
    {
        foreach (var prefix in _publicPathPrefixes)
        {
            if (path.StartsWithSegments(prefix, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    /// <summary>
    /// The address the allowlist is judged against. X-Forwarded-For is honoured only when the
    /// immediate peer is an explicitly configured trusted proxy.
    /// </summary>
    private IPAddress? GetClientIp(HttpContext context)
    {
        var remote = Normalize(context.Connection.RemoteIpAddress);
        if (remote is null)
            return null;

        if (_trustedProxies.Count > 0 && _trustedProxies.Any(n => n.Contains(remote)))
        {
            var forwarded = context.Request.Headers["X-Forwarded-For"].FirstOrDefault();
            var first = forwarded?.Split(',')[0].Trim();
            if (!string.IsNullOrEmpty(first) && IPAddress.TryParse(first, out var client))
                return Normalize(client);
        }

        return remote;
    }

    /// <summary>Kestrel reports dual-stack IPv4 peers as ::ffff:a.b.c.d, which no IPv4 CIDR matches.</summary>
    private static IPAddress? Normalize(IPAddress? address) =>
        address is null ? null : address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;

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

    private List<IPNetwork> ParseNetworks(IEnumerable<string> cidrs, string settingName)
    {
        var networks = new List<IPNetwork>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var cidr in cidrs)
        {
            if (string.IsNullOrWhiteSpace(cidr) || !seen.Add(cidr.Trim()))
                continue;

            if (IPNetwork.TryParse(cidr.Trim(), out var network))
                networks.Add(network);
            else
                _logger.LogWarning("Invalid CIDR in {Setting}: {Cidr}", settingName, cidr);
        }

        return networks;
    }
}

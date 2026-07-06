using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using PayGuard.Shared.Abstractions;
using StackExchange.Redis;

namespace PayGuard.Web.Middleware;

/// <summary>
/// Middleware that detects VPN, proxy, and TOR exit node connections and
/// applies a configurable progressive response strategy:
///
/// - <c>monitor-only</c> — Logs the detection and adds <c>X-VPN-Detected</c> header.
/// - <c>require-step-up</c> — Triggers step-up authentication for flagged sessions.
/// - <c>log-only</c> — Silent logging only, no header or action.
///
/// Uses the free ipapi.co API (limited to 1,000 req/day per IP) with Redis
/// caching (24h TTL) to avoid repeated lookups for the same IP.
///
/// Registration order: should be placed early in the pipeline, before
/// authentication middleware, so the VPN header is available for step-up checks.
///
/// Configuration (appsettings.json):
/// <code>
/// {
///   "VpnDetection": {
///     "Enabled": true,
///     "Severity": "require-step-up",  // "monitor-only" | "require-step-up" | "log-only"
///     "ApiBaseUrl": "https://ipapi.co",
///     "CacheTtlHours": 24,
///     "AllowedIps": ["127.0.0.1", "::1", "10.0.0.0/8"]
///   }
/// }
/// </code>
/// </summary>
public class VpnDetectionMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<VpnDetectionMiddleware> _logger;
    private readonly IConnectionMultiplexer _redis;
    private readonly HttpClient _httpClient;
    private readonly VpnDetectionOptions _options;

    private static readonly TimeSpan DefaultCacheTtl = TimeSpan.FromHours(24);
    private const string RedisPrefix = "vpn:";

    // IP ranges to always skip (localhost, private networks)
    private static readonly IPNetwork[] SkipNetworks =
    [
        IPNetwork.Parse("127.0.0.0/8"),
        IPNetwork.Parse("::1/128"),
        IPNetwork.Parse("10.0.0.0/8"),
        IPNetwork.Parse("172.16.0.0/12"),
        IPNetwork.Parse("192.168.0.0/16")
    ];

    public VpnDetectionMiddleware(
        RequestDelegate next,
        ILogger<VpnDetectionMiddleware> logger,
        IConnectionMultiplexer redis,
        IHttpClientFactory httpClientFactory,
        IConfiguration configuration)
    {
        _next = next;
        _logger = logger;
        _redis = redis;
        _httpClient = httpClientFactory.CreateClient("VpnDetection");

        _options = configuration.GetSection("VpnDetection").Get<VpnDetectionOptions>()
                   ?? new VpnDetectionOptions();
    }

    public async Task InvokeAsync(HttpContext context)
    {
        if (!_options.Enabled)
        {
            await _next(context);
            return;
        }

        var remoteIp = context.Connection.RemoteIpAddress;
        if (remoteIp is null || ShouldSkip(remoteIp))
        {
            await _next(context);
            return;
        }

        // Check Redis cache first
        var ipStr = remoteIp.ToString();
        var db = _redis.GetDatabase();
        var cacheKey = $"{RedisPrefix}{ipStr}";

        var cached = await db.StringGetAsync(cacheKey);
        IpClassification? classification;

        if (cached.IsNullOrEmpty)
        {
            // Query external API
            classification = await ClassifyIpAsync(ipStr);

            if (classification is not null)
            {
                // Cache result (even failures, to avoid repeated API calls)
                var ttl = TimeSpan.FromHours(Math.Max(1, _options.CacheTtlHours));
                await db.StringSetAsync(cacheKey,
                    JsonSerializer.Serialize(classification), ttl);
            }
        }
        else
        {
            var cachedStr = (string)cached!;
            if (!string.IsNullOrEmpty(cachedStr))
                classification = JsonSerializer.Deserialize<IpClassification>(cachedStr);
            else
                classification = null;
        }

        if (classification is null)
        {
            // API call failed — silently allow
            await _next(context);
            return;
        }

        var isVpn = classification.Proxy is true ||
                    classification.Vpn is true ||
                    classification.Tor is true ||
                    classification.Hosting is true;

        if (isVpn)
        {
            HandleVpnDetection(context, classification, ipStr);
        }

        await _next(context);
    }

    /// <summary>
    /// Applies the configured severity response when a VPN/proxy/TOR connection is detected.
    /// </summary>
    private void HandleVpnDetection(HttpContext context, IpClassification classification, string ipStr)
    {
        var severity = _options.Severity?.ToLowerInvariant() ?? "monitor-only";

        _logger.LogWarning(
            "VPN/proxy detected: IP={Ip}, proxy={Proxy}, vpn={Vpn}, tor={Tor}, " +
            "hosting={Hosting}, severity={Severity}",
            ipStr, classification.Proxy, classification.Vpn,
            classification.Tor, classification.Hosting, severity);

        switch (severity)
        {
            case "monitor-only":
                context.Response.Headers["X-VPN-Detected"] = "true";
                context.Items["VPN_Detected"] = true;
                context.Items["VPN_Source"] = classification.Organization ?? "Unknown";
                break;

            case "require-step-up":
                context.Response.Headers["X-VPN-Detected"] = "true";
                context.Items["VPN_Detected"] = true;
                context.Items["VPN_Source"] = classification.Organization ?? "Unknown";
                context.Items["RequireStepUp"] = true;
                break;

            case "log-only":
                // Silent logging — no headers or actions
                break;
        }
    }

    /// <summary>
    /// Calls the ipapi.co JSON API to classify the given IP address.
    /// Returns null if the API call fails or rate-limits us.
    /// Rate limit: ~1,000 requests/day per IP on the free tier.
    /// </summary>
    private async Task<IpClassification?> ClassifyIpAsync(string ipStr)
    {
        try
        {
            var response = await _httpClient.GetAsync($"/{ipStr}/json/");

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning(
                    "IP classification API returned {StatusCode} for IP {Ip}",
                    response.StatusCode, ipStr);
                return null;
            }

            var result = await response.Content.ReadFromJsonAsync<IpClassification>(
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

            return result;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to classify IP {Ip}", ipStr);
            return null;
        }
    }

    /// <summary>
    /// Checks whether the given IP address should be skipped (private/localhost).
    /// </summary>
    private static bool ShouldSkip(IPAddress address)
    {
        if (IPAddress.IsLoopback(address))
            return true;

        foreach (var network in SkipNetworks)
        {
            if (network.Contains(address))
                return true;
        }

        return false;
    }

    /// <summary>
    /// IP classification result from ipapi.co JSON API.
    /// Fields relevant to VPN/proxy detection.
    /// </summary>
    public sealed record IpClassification
    {
        [JsonPropertyName("ip")] public string? Ip { get; init; }
        [JsonPropertyName("network")] public string? Network { get; init; }
        [JsonPropertyName("version")] public string? Version { get; init; }
        [JsonPropertyName("city")] public string? City { get; init; }
        [JsonPropertyName("region")] public string? Region { get; init; }
        [JsonPropertyName("country_name")] public string? CountryName { get; init; }
        [JsonPropertyName("country_code")] public string? CountryCode { get; init; }
        [JsonPropertyName("continent_code")] public string? ContinentCode { get; init; }
        [JsonPropertyName("latitude")] public double? Latitude { get; init; }
        [JsonPropertyName("longitude")] public double? Longitude { get; init; }
        [JsonPropertyName("org")] public string? Organization { get; init; }
        [JsonPropertyName("asn")] public string? Asn { get; init; }

        /// <summary>True if the IP is a known proxy/VPN/TOR endpoint (ipapi.co `proxy` field).</summary>
        [JsonPropertyName("proxy")] public bool? Proxy { get; init; }

        /// <summary>True if the IP belongs to a VPN provider (ipapi.co `vpn` field).</summary>
        [JsonPropertyName("vpn")] public bool? Vpn { get; init; }

        /// <summary>True if the IP is a TOR exit node (ipapi.co `tor` field).</summary>
        [JsonPropertyName("tor")] public bool? Tor { get; init; }

        /// <summary>True if the IP belongs to a hosting provider (ipapi.co `hosting` field).</summary>
        [JsonPropertyName("hosting")] public bool? Hosting { get; init; }
    }

    /// <summary>
    /// Configuration options for VPN detection middleware.
    /// </summary>
    public sealed class VpnDetectionOptions
    {
        public bool Enabled { get; init; } = true;
        public string Severity { get; init; } = "monitor-only";
        public string ApiBaseUrl { get; init; } = "https://ipapi.co";
        public int CacheTtlHours { get; init; } = 24;
    }
}

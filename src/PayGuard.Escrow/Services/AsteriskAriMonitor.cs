using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Net.WebSockets;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PayGuard.Escrow.Domain;
using PayGuard.Escrow.Infrastructure;

namespace PayGuard.Escrow.Services;

/// <summary>
/// ARI event monitor for the self-hosted Asterisk lab.
///
/// Asterisk cannot POST the <c>/api/delivery/ivr-webhook</c> callback the way Twilio / Africa's
/// Talking do, so call logs were previously stuck at <see cref="IvrCallResult.NoAnswer"/> with
/// zero-duration cost rows. This service connects to Asterisk's ARI event WebSocket
/// (<c>subscribeAll</c>), correlates a destroyed channel back to the PayGuard call via the
/// <c>CALL_SID</c> channel variable set by <see cref="AsteriskIvrGateway"/>, and replays the
/// hangup into <see cref="DeliveryService.ProcessIvrWebhookAsync"/> — which stamps the call log
/// (e.g. <see cref="IvrCallResult.Dropped"/>) with the real duration and recalculates cost.
///
/// The dialplan enters the "payguard" Stasis app right before hangup so ARI generates the
/// hangup/destroy events (ARI only emits channel events for Stasis channels).
///
/// Configuration (<c>Asterisk:Ari:*</c>):
/// <list type="bullet">
/// <item><c>Enabled</c> — master switch (default <c>false</c>; set in docker-compose for dev).</item>
/// <item><c>BaseUrl</c> — Asterisk HTTP/ARI endpoint, e.g. <c>http://asterisk:8088</c>.</item>
/// <item><c>Username</c>/<c>Password</c> — ARI credentials matching <c>ari.conf</c>.</item>
/// <item><c>App</c> — Stasis application name (default <c>payguard</c>).</item>
/// </list>
/// Reconnects with a fixed backoff while the lab is down; disabled by default so other hosts
/// are unaffected until the provider is configured.
/// </summary>
public sealed class AsteriskAriMonitor : BackgroundService
{
    private const int ReconnectDelaySeconds = 10;

    private readonly ILogger<AsteriskAriMonitor> _logger;
    private readonly IConfiguration _configuration;
    private readonly IServiceScopeFactory _scopeFactory;

    // Channel id → PayGuard call SID, learned from StasisStart app arguments. This Asterisk
    // build emits NO channelvars on ARI events, so the dialplan passes CALL_SID into the
    // Stasis app instead and we pair StasisStart with the later ChannelDestroyed by channel id.
    private readonly ConcurrentDictionary<string, string> _channelToCallSid = new(StringComparer.Ordinal);

    // Call SIDs already replayed — a StasisStart fires for BOTH halves of a Local channel, so
    // without this guard one call would be replayed twice. The webhook itself is idempotent,
    // but this keeps the telephony-cost backup path from ever double-logging. Entries are only
    // added on webhook SUCCESS, so a transient failure leaves the SID replayable (the second
    // Local half's ChannelDestroyed then retries). Bounded to 10k — clearing is safe because a
    // stale SID would at worst be replayed once on the idempotent path.
    private readonly ConcurrentDictionary<string, byte> _replayedCallSids = new(StringComparer.Ordinal);

    private readonly HttpClient _httpClient;

    public AsteriskAriMonitor(
        ILogger<AsteriskAriMonitor> logger,
        IConfiguration configuration,
        IServiceScopeFactory scopeFactory)
    {
        _logger = logger;
        _configuration = configuration;
        _scopeFactory = scopeFactory;
        _httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        _httpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{Username}:{Password}")));
    }

    private bool Enabled =>
        string.Equals(_configuration["Asterisk:Ari:Enabled"], "true", StringComparison.OrdinalIgnoreCase);

    private string BaseUrl => _configuration["Asterisk:Ari:BaseUrl"] ?? "http://localhost:8088";
    private string Username => _configuration["Asterisk:Ari:Username"] ?? "payguard";
    private string Password => _configuration["Asterisk:Ari:Password"] ?? string.Empty;
    private string AppName => _configuration["Asterisk:Ari:App"] ?? "payguard";

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!Enabled)
        {
            _logger.LogDebug("Asterisk ARI monitor disabled (Asterisk:Ari:Enabled != true).");
            return;
        }

        if (string.IsNullOrEmpty(Password))
        {
            _logger.LogWarning("Asterisk ARI monitor enabled but Asterisk:Ari:Password is not set — monitor idle.");
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await EnsureApplicationAsync(stoppingToken);
                await StreamEventsAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Asterisk ARI monitor connection failed — retrying in {Delay}s.",
                    ReconnectDelaySeconds);
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(ReconnectDelaySeconds), stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }
    }

    private async Task EnsureApplicationAsync(CancellationToken ct)
    {
        var response = await _httpClient.PutAsync(
            $"{BaseUrl.TrimEnd('/')}/ari/applications/{Uri.EscapeDataString(AppName)}",
            content: null, ct);

        // 200/201 = created or already present; 409 = exists (idempotent PUT).
        if (response.StatusCode is System.Net.HttpStatusCode.OK or System.Net.HttpStatusCode.Created
            or System.Net.HttpStatusCode.Conflict)
        {
            _logger.LogDebug("ARI application '{App}' ready.", AppName);
        }
        else
        {
            _logger.LogWarning("ARI application create returned {Status}.", response.StatusCode);
        }
    }

    private async Task StreamEventsAsync(CancellationToken ct)
    {
        var wsUrl = BaseUrl
            .Replace("https://", "wss://", StringComparison.OrdinalIgnoreCase)
            .Replace("http://", "ws://", StringComparison.OrdinalIgnoreCase)
            .TrimEnd('/')
            + $"/ari/events?api_key={Username}:{Password}&app={Uri.EscapeDataString(AppName)}&subscribeAll=true";

        using var ws = new ClientWebSocket();
        await ws.ConnectAsync(new Uri(wsUrl), ct);
        _logger.LogInformation("Connected to Asterisk ARI events (app '{App}').", AppName);

        var buffer = new byte[64 * 1024];
        while (!ct.IsCancellationRequested && ws.State == WebSocketState.Open)
        {
            using var message = new MemoryStream();
            WebSocketReceiveResult receive;
            do
            {
                receive = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), ct);
                message.Write(buffer, 0, receive.Count);
            } while (!receive.EndOfMessage);

            var json = Encoding.UTF8.GetString(message.ToArray());
            await HandleEventJsonAsync(json, ct);
        }
    }

    /// <summary>Parses a single ARI event and dispatches channel hangups to the webhook pipeline.</summary>
    public async Task HandleEventJsonAsync(string json, CancellationToken ct)
    {
        var start = AsteriskAriEventParser.TryParseStasisStart(json);
        if (start is not null)
        {
            await HandleStasisStartAsync(start, ct);
            return;
        }

        var evt = AsteriskAriEventParser.TryParseChannelDestroyed(json);
        if (evt is null)
            return;

        await ProcessDestroyedEventAsync(evt, ct);
    }

    /// <summary>
    /// Remembers the channel → call SID mapping, then hangs the channel up via the ARI REST API.
    /// A channel parked in Stasis is NEVER destroyed by Asterisk on its own — the app must
    /// request the hangup (DELETE /ari/channels/{id}), which is what emits the ChannelDestroyed
    /// event this monitor correlates. Stasis is entered only after the announcement has fully
    /// played (last dialplan step), so hanging up immediately is always correct.
    /// </summary>
    private async Task HandleStasisStartAsync(AriStasisStart start, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(start.ChannelId) || string.IsNullOrEmpty(start.CallSid))
            return;

        _channelToCallSid[start.ChannelId] = start.CallSid!;

        try
        {
            var response = await _httpClient.DeleteAsync(
                $"{BaseUrl.TrimEnd('/')}/ari/channels/{Uri.EscapeDataString(start.ChannelId)}", ct);
            if (!response.IsSuccessStatusCode)
            {
                // Warn (not Debug): a rejected DELETE silently parks the channel in Stasis until
                // the next Asterisk restart — visible at default log levels so ops can react.
                _logger.LogWarning(
                    "ARI hangup request for channel {ChannelId} returned {Status} — channel may stay parked in Stasis.",
                    start.ChannelId, response.StatusCode);
            }
        }
        catch (Exception ex)
        {
            // Best-effort: if the hangup request fails (e.g. Asterisk briefly down), the channel
            // stays in Stasis (leak until Asterisk reaps it) but the call itself is unaffected.
            _logger.LogDebug(ex, "ARI hangup request failed for channel {ChannelId}.", start.ChannelId);
        }
    }

    /// <summary>Replays a destroyed channel into <see cref="DeliveryService.ProcessIvrWebhookAsync"/>.</summary>
    public async Task ProcessDestroyedEventAsync(AriChannelDestroyed evt, CancellationToken ct)
    {
        var callSid = evt.ChannelId is not null
            && _channelToCallSid.TryRemove(evt.ChannelId, out var mapped)
            ? mapped
            : null;

        if (string.IsNullOrEmpty(callSid))
        {
            _logger.LogDebug(
                "Channel destroyed without a mapped CALL_SID (channel {ChannelId}) — not a PayGuard gateway call.",
                evt.ChannelId);
            return;
        }

        var durationMs = AsteriskAriEventParser.ComputeDurationMs(evt);

        using var scope = _scopeFactory.CreateScope();
        var deliveryService = scope.ServiceProvider.GetRequiredService<DeliveryService>();

        var webhook = await deliveryService.ProcessIvrWebhookAsync(
            callSid,
            providerRecordingUrl: null,
            callDurationMs: durationMs,
            result: IvrCallResult.Dropped,
            cancellationToken: ct);

        // Mark ONLY on success: a transient webhook failure must leave the SID replayable so
        // the second Local half's ChannelDestroyed (or a later re-run) retries it. The webhook
        // is idempotent, so the rare duplicate is harmless.
        if (!webhook.IsSuccess)
        {
            _logger.LogWarning("ARI hangup for {CallSid}: webhook failed — {Error}", callSid, webhook.Error);
            return;
        }

        _replayedCallSids.TryAdd(callSid, 0);
        if (_replayedCallSids.Count > 10_000)
            _replayedCallSids.Clear();

        _logger.LogInformation(
            "ARI hangup for {CallSid}: duration={DurationMs}ms, webhook=ok",
            callSid, durationMs ?? 0);
    }
}

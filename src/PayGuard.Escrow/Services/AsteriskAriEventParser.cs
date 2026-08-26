using System.Globalization;
using System.Text.Json;

namespace PayGuard.Escrow.Services;

/// <summary>
/// A <c>StasisStart</c> event — the channel entered the "payguard" Stasis app. The dialplan
/// passes the PayGuard call SID as the app's first argument (<c>Stasis(payguard,${CALL_SID})</c>),
/// so <see cref="CallSid"/> is the correlation key.
/// </summary>
public sealed record AriStasisStart(string ChannelId, string? CallSid);

/// <summary>
/// Minimal slice of an Asterisk ARI <c>ChannelDestroyed</c> event, used to correlate a hangup
/// back to the PayGuard call and compute its duration.
/// </summary>
public sealed record AriChannelDestroyed(
    string? ChannelId,
    DateTimeOffset? EventTimestamp,
    DateTimeOffset? ChannelCreationTime);

/// <summary>
/// Parses Asterisk ARI event JSON (System.Text.Json, no external dependency).
///
/// Correlation strategy: the dialplan enters Stasis with the call SID as the app argument
/// (<c>Stasis(payguard,${CALL_SID})</c>). The monitor pairs each <see cref="TryParseStasisStart"/>
/// (channel id → call SID) with the later <see cref="TryParseChannelDestroyed"/> for the same
/// channel id. This does NOT rely on ARI <c>channelvars</c> — the Asterisk 22 build used in the
/// lab emits <c>channelvars: null</c> on every event (verified empirically), so reading them
/// would silently lose every correlation.
/// </summary>
public static class AsteriskAriEventParser
{
    public static AriStasisStart? TryParseStasisStart(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (!root.TryGetProperty("type", out var type) || type.GetString() != "StasisStart")
                return null;

            string? callSid = null;
            if (root.TryGetProperty("args", out var args)
                && args.ValueKind == JsonValueKind.Array
                && args.GetArrayLength() > 0)
            {
                callSid = args[0].GetString();
            }

            return new AriStasisStart(GetChannelId(root) ?? string.Empty, callSid);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static AriChannelDestroyed? TryParseChannelDestroyed(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (!root.TryGetProperty("type", out var type) || type.GetString() != "ChannelDestroyed")
                return null;

            DateTimeOffset? eventTimestamp = TryGetDateTimeOffset(root, "timestamp");

            DateTimeOffset? creationTime = null;
            if (root.TryGetProperty("channel", out var channel))
                creationTime = TryGetDateTimeOffset(channel, "creationtime");

            return new AriChannelDestroyed(GetChannelId(root), eventTimestamp, creationTime);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Call duration in whole milliseconds from channel creation to the destroy event.
    /// Returns null when either timestamp is missing or the delta is negative.
    /// </summary>
    public static int? ComputeDurationMs(AriChannelDestroyed evt)
    {
        if (evt.EventTimestamp is null || evt.ChannelCreationTime is null)
            return null;

        var ms = (int)(evt.EventTimestamp.Value - evt.ChannelCreationTime.Value).TotalMilliseconds;
        return ms >= 0 ? ms : null;
    }

    private static string? GetChannelId(JsonElement root)
    {
        if (!root.TryGetProperty("channel", out var channel)
            || !channel.TryGetProperty("id", out var id)
            || string.IsNullOrEmpty(id.GetString()))
        {
            return null;
        }

        return id.GetString();
    }

    private static DateTimeOffset? TryGetDateTimeOffset(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var value) || value.ValueKind != JsonValueKind.String)
            return null;

        var raw = value.GetString();
        if (string.IsNullOrEmpty(raw))
            return null;

        // ARI timestamps look like "2015-02-02T18:40:00.000+0000" — DateTimeOffset handles the
        // "+0000" offset form, but normalize a missing seconds fraction defensively.
        return DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
            ? parsed
            : null;
    }
}

using Microsoft.Extensions.Logging.Abstractions;
using PayGuard.Shared.Abstractions;

namespace PayGuard.Shared.Tests;

/// <summary>
/// Regression tests for the config-read path behind every adapter selector (payment, identity,
/// IVR, email).
///
/// The bug these pin down was invisible until a CI-shaped environment ran without the
/// `payment.active_provider` config row that the compose seed happens to insert:
/// `GetConfigAsync` caches an absent key as <see cref="string.Empty"/>, and `GetStringAsync`
/// returned that cached value verbatim, so the *fallback* default only applied on the first read
/// of each 30-second window. Every subsequent read handed the selector `""`, which then threw
/// "Provider '' is not registered for prefix 'payment'" — reported to the client as an opaque
/// 409 CONFLICT on /payments/verify, with the real cause visible only in the error-events sink.
/// </summary>
public class AdapterConfigurationProviderTests
{
    private const string Key = "payment.active_provider";

    // ── Absent key ───────────────────────────────────────────────────────────

    [Fact]
    public async Task GetStringAsync_AbsentKey_ReturnsDefaultOnEveryReadIncludingCachedOnes()
    {
        var reads = 0;
        var provider = new AdapterConfigurationProvider(_ =>
        {
            reads++;
            return Task.FromResult<string?>(null);
        });

        Assert.Equal("paystack", await provider.GetStringAsync(Key, "paystack"));

        // The second read is served from the TTL cache, which stores "" for an absent key.
        // Before the fix this returned "" and the caller's default was silently discarded.
        Assert.Equal("paystack", await provider.GetStringAsync(Key, "paystack"));
        Assert.Equal(1, reads); // still one backend read — the TTL cache is honoured
    }

    // ── Empty value ──────────────────────────────────────────────────────────

    [Fact]
    public async Task GetStringAsync_EmptyValue_ReturnsDefault()
    {
        var provider = new AdapterConfigurationProvider(_ => Task.FromResult<string?>(""));

        Assert.Equal("paystack", await provider.GetStringAsync(Key, "paystack"));
    }

    [Fact]
    public async Task GetStringAsync_WhitespaceValue_ReturnsDefault()
    {
        var provider = new AdapterConfigurationProvider(_ => Task.FromResult<string?>("   "));

        Assert.Equal("paystack", await provider.GetStringAsync(Key, "paystack"));
    }

    // ── Real value ───────────────────────────────────────────────────────────

    [Fact]
    public async Task GetStringAsync_ConfiguredValue_Wins()
    {
        var provider = new AdapterConfigurationProvider(_ => Task.FromResult<string?>("flutterwave"));

        Assert.Equal("flutterwave", await provider.GetStringAsync(Key, "paystack"));
    }

    // ── Selector: blank vs genuinely unknown provider ────────────────────────

    private static ConfigDrivenAdapterSelector<FakeAdapter> CreateSelector(
        Func<string, Task<string?>> reader) =>
        new(
            new[] { new FakeAdapter("paystack"), new FakeAdapter("flutterwave") },
            a => a.Name,
            healthCheck: null,
            new AdapterConfigurationProvider(reader),
            NullLogger.Instance,
            configPrefix: "payment",
            defaultProvider: "paystack");

    [Fact]
    public void GetActiveAdapter_BlankConfiguredProvider_FallsBackToDefault()
    {
        // A blank name means "unset" — it must resolve the registered default, not throw.
        var selector = CreateSelector(key => Task.FromResult<string?>(key == Key ? "" : null));

        Assert.Equal("paystack", selector.GetActiveAdapter().Name);
    }

    [Fact]
    public void GetActiveAdapter_AbsentProviderKey_FallsBackToDefault()
    {
        var selector = CreateSelector(_ => Task.FromResult<string?>(null));

        Assert.Equal("paystack", selector.GetActiveAdapter().Name);
    }

    [Fact]
    public void GetActiveAdapter_UnknownConfiguredProvider_StillThrows()
    {
        // An explicit, non-empty name that is not registered is a real misconfiguration: fail
        // loudly rather than silently routing payments to a different provider.
        var selector = CreateSelector(key =>
            Task.FromResult<string?>(key == Key ? "not-a-provider" : null));

        var ex = Assert.Throws<InvalidOperationException>(() => selector.GetActiveAdapter());
        Assert.Contains("not-a-provider", ex.Message);
    }

    private sealed record FakeAdapter(string Name);
}

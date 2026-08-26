using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace PayGuard.AdminApi.Tests.UnitTests;

/// <summary>
/// Regression tests for the Adapters-page 409 CONFLICT bug (Aug 6, 2026).
///
/// The AdminApi registers the email adapter selector as a SINGLETON
/// (AddSingleton&lt;IAdapterSelector&lt;IEmailService&gt;&gt;) while
/// ConfigurationService is SCOPED. The original factory resolved
/// ConfigurationService from the factory's provider — which, for a singleton
/// factory, IS the root provider — throwing
/// InvalidOperationException "Cannot resolve scoped service ... from root provider".
/// The AdminApi exception middleware maps that to HTTP 409 CONFLICT with the
/// message "This action conflicts with the current state of the resource.",
/// so opening the Adapters page failed on every load.
///
/// The fix resolves the scoped config service lazily INSIDE the writeConfig
/// delegate through a fresh scope. These tests mirror the Program.cs
/// registration shape (stand-in scoped sink in place of ConfigurationService —
/// the lifetime relationship is what matters) and prove:
///   1. the buggy shape throws (the failure the user saw), and
///   2. the fixed shape resolves from the root provider and survives a config write.
/// </summary>
public class EmailAdapterSelectorDiTests
{
    // Stand-in for the scoped PayGuard.Admin.Infrastructure.ConfigurationService.
    public interface IConfigSink { void Write(string key, string value); }
    private sealed class ConfigSink : IConfigSink
    {
        public void Write(string key, string value) { /* no-op — persistence not under test */ }
    }

    private sealed class FakeEmailService : IEmailService
    {
        public Task SendEmailAsync(string to, string subject, string htmlBody, CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public Task SendTemplatedEmailAsync(string to, string templateName, IReadOnlyDictionary<string, string> parameters, CancellationToken cancellationToken = default)
            => Task.CompletedTask;
    }

    private static ServiceCollection BuildServices(bool buggyFactory)
    {
        var services = new ServiceCollection();

        // Scoped config service (mirrors ConfigurationService's lifetime).
        services.AddScoped<IConfigSink, ConfigSink>();

        // Singleton email adapters + enumerable (mirrors Identity's registrations).
        services.AddSingleton<IEmailService, FakeEmailService>();
        services.AddSingleton<IEnumerable<IEmailService>>(sp =>
            new IEmailService[] { sp.GetRequiredService<IEmailService>() });

        // Singleton config provider + logger.
        services.AddSingleton(new AdapterConfigurationProvider(_ => Task.FromResult<string?>(null)));
        services.AddSingleton(Mock.Of<ILogger<ConfigDrivenAdapterSelector<IEmailService>>>());

        // The selector registration — same shape as AdminApi Program.cs.
        services.AddSingleton<IAdapterSelector<IEmailService>>(sp =>
        {
            if (buggyFactory)
            {
                // PRE-FIX shape: resolves the scoped service from the root provider
                // at factory time → InvalidOperationException.
                var sink = sp.GetRequiredService<IConfigSink>();
                return new ConfigDrivenAdapterSelector<IEmailService>(
                    sp.GetRequiredService<IEnumerable<IEmailService>>(),
                    _ => "fake",
                    async _ => true,
                    sp.GetRequiredService<AdapterConfigurationProvider>(),
                    sp.GetRequiredService<ILogger<ConfigDrivenAdapterSelector<IEmailService>>>(),
                    configPrefix: "email", defaultProvider: "fake",
                    writeConfig: (key, value) => { sink.Write(key, value); return Task.CompletedTask; });
            }

            // FIXED shape: the scoped service is resolved lazily per write through
            // a fresh scope — the factory itself touches nothing scoped.
            return new ConfigDrivenAdapterSelector<IEmailService>(
                sp.GetRequiredService<IEnumerable<IEmailService>>(),
                _ => "fake",
                async _ => true,
                sp.GetRequiredService<AdapterConfigurationProvider>(),
                sp.GetRequiredService<ILogger<ConfigDrivenAdapterSelector<IEmailService>>>(),
                configPrefix: "email", defaultProvider: "fake",
                writeConfig: async (key, value) =>
                {
                    using var scope = sp.CreateScope();
                    scope.ServiceProvider.GetRequiredService<IConfigSink>().Write(key, value);
                });
        });

        return services;
    }

    // WebApplicationBuilder.Build() validates scopes in Development, which is what
    // made the production bug throw — mirror that so the test reproduces it exactly.
    private static ServiceProvider BuildRoot(bool buggyFactory) =>
        BuildServices(buggyFactory).BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });

    [Fact]
    public void BuggyFactory_ResolvingScopedServiceFromRoot_ThrowsLikeThe409Bug()
    {
        // Documents the failure mode: a singleton factory must never resolve a
        // scoped service from the root provider.
        var provider = BuildRoot(buggyFactory: true);

        var ex = Assert.Throws<InvalidOperationException>(() =>
            provider.GetRequiredService<IAdapterSelector<IEmailService>>());

        Assert.Contains("root provider", ex.Message);
        Assert.Contains("IConfigSink", ex.Message);
    }

    [Fact]
    public async Task FixedFactory_ResolvesFromRootAndPersistsThroughLazyScope()
    {
        // The fix: resolution must succeed (this was the crash point) and the
        // writeConfig path must resolve the scoped service from a fresh scope.
        var provider = BuildRoot(buggyFactory: false);

        var selector = provider.GetRequiredService<IAdapterSelector<IEmailService>>();
        Assert.NotNull(selector);

        // The status-endpoint path (GetAllAdapterInfos → RefreshConfigurationAsync)
        // must not throw either.
        var infos = selector.GetAllAdapterInfos();
        Assert.Single(infos);

        // Exercise writeConfig (SetActiveProviderAsync persists through it).
        await selector.SetActiveProviderAsync("fake", Guid.Empty);
        Assert.Equal("fake", selector.ActiveProviderName);
    }
}

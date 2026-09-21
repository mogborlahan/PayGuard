using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using PayGuard.Admin.Application;
using PayGuard.Admin.Domain;
using PayGuard.Admin.Infrastructure;
using PayGuard.AdminApi.Infrastructure;
using StackExchange.Redis;

namespace PayGuard.AdminApi.Tests.IntegrationTests;

/// <summary>
/// Governance-critical assertions run against a real Postgres and a real Redis (see
/// <see cref="RealStack"/>). Skipped unless <c>PAYGUARD_TEST_REAL_STACK=true</c>.
///
/// These are the checks where the in-memory provider would be actively misleading: masking happens
/// in the repository's projection (so a mock would just re-state the assumption), and the lockdown
/// bypass comparison reads an unmasked value out of a real column.
/// </summary>
public class RealStackGovernanceTests
{
    private static string UniqueKey(string prefix) => $"{prefix}.{Guid.NewGuid():N}";

    private static async Task SeedConfigAsync(
        string key, string value, ConfigTier tier, bool isSecret)
    {
        await RealStack.RunAdminAsync(async sp =>
        {
            var db = sp.GetRequiredService<AdminDbContext>();
            var existing = await db.SystemConfigurations.FirstOrDefaultAsync(c => c.Key == key);
            if (existing is not null)
                db.SystemConfigurations.Remove(existing);

            db.SystemConfigurations.Add(new SystemConfiguration(
                key, value, "real-stack test row", tier, ConfigValueType.String, isSecret, ConfigCategory.Security));
            await db.SaveChangesAsync();
            return 0;
        });
    }

    private static async Task RemoveConfigAsync(string key)
    {
        await RealStack.RunAdminAsync(async sp =>
        {
            var db = sp.GetRequiredService<AdminDbContext>();
            var row = await db.SystemConfigurations.FirstOrDefaultAsync(c => c.Key == key);
            if (row is not null)
            {
                db.SystemConfigurations.Remove(row);
                await db.SaveChangesAsync();
            }

            return 0;
        });
    }

    // ── The unmasked read path ───────────────────────────────────────────────

    [RealStackFact]
    public async Task ASecretIsMaskedOnTheDetailReadButVerbatimOnTheRawRead()
    {
        // The lockdown-bypass fix depends on exactly this split: the ordinary read masks, and the
        // server-side comparison reads the real value. If the raw path ever regressed to the masking
        // one, IsValidLockdownBypassTokenAsync would silently compare against "****" again.
        var key = UniqueKey("test.secret");
        await SeedConfigAsync(key, "s3cret-bypass-value", ConfigTier.Critical, isSecret: true);

        try
        {
            await RealStack.RunAdminAsync(async sp =>
            {
                var detail = await sp.GetRequiredService<ConfigurationService>().GetConfigurationAsync(key);
                Assert.True(detail.IsSuccess, detail.Error);

                Assert.True(detail.Value!.IsSecret);
                // Masked, not merely different: the value is replaced by asterisks (long values keep
                // a recognisable tail), so the secret itself never leaves the database on this path.
                Assert.NotEqual("s3cret-bypass-value", detail.Value.Value);
                Assert.DoesNotContain("s3cret-bypass", detail.Value.Value);
                Assert.Contains("****", detail.Value.Value);

                var raw = await sp.GetRequiredService<AdminRepository>().GetRawConfigurationValueAsync(key);
                Assert.Equal("s3cret-bypass-value", raw);
                return 0;
            });
        }
        finally
        {
            await RemoveConfigAsync(key);
        }
    }

    // ── The lockdown bypass ──────────────────────────────────────────────────

    [RealStackFact]
    public async Task AnUnsetBypassTokenNeverMatches()
    {
        await RemoveConfigAsync(ConfigurationService.LockdownBypassTokenKey);

        await RealStack.RunAdminAsync(async sp =>
        {
            var svc = sp.GetRequiredService<ConfigurationService>();

            Assert.False(await svc.IsValidLockdownBypassTokenAsync(null));
            Assert.False(await svc.IsValidLockdownBypassTokenAsync(string.Empty));
            Assert.False(await svc.IsValidLockdownBypassTokenAsync("anything"));
            return 0;
        });
    }

    [RealStackFact]
    public async Task AnEmptyBypassTokenMeansOffAndTheMaskNeverMatches()
    {
        // Empty is the documented "no bypass" state, so it must not match — not even the mask.
        await SeedConfigAsync(ConfigurationService.LockdownBypassTokenKey, string.Empty, ConfigTier.Critical, isSecret: true);

        try
        {
            await RealStack.RunAdminAsync(async sp =>
            {
                var svc = sp.GetRequiredService<ConfigurationService>();

                Assert.False(await svc.IsValidLockdownBypassTokenAsync("****"));
                Assert.False(await svc.IsValidLockdownBypassTokenAsync(string.Empty));
                Assert.False(await svc.IsValidLockdownBypassTokenAsync("abcd"));
                return 0;
            });
        }
        finally
        {
            await RemoveConfigAsync(ConfigurationService.LockdownBypassTokenKey);
        }
    }

    [RealStackFact]
    public async Task AConfiguredBypassTokenMatchesOnlyItself()
    {
        await SeedConfigAsync(ConfigurationService.LockdownBypassTokenKey, "abcd", ConfigTier.Critical, isSecret: true);

        try
        {
            await RealStack.RunAdminAsync(async sp =>
            {
                var svc = sp.GetRequiredService<ConfigurationService>();

                Assert.True(await svc.IsValidLockdownBypassTokenAsync("abcd"));
                // The fail-open this fix closed: the masked value is what a *short* secret used to
                // be compared against, so "****" bypassed an active lockdown.
                Assert.False(await svc.IsValidLockdownBypassTokenAsync("****"));
                Assert.False(await svc.IsValidLockdownBypassTokenAsync("abce"));
                Assert.False(await svc.IsValidLockdownBypassTokenAsync("ABC"));
                return 0;
            });
        }
        finally
        {
            await RemoveConfigAsync(ConfigurationService.LockdownBypassTokenKey);
        }
    }

    // ── The new-key governance floor ─────────────────────────────────────────

    [RealStackFact]
    public async Task ANewLockdownKeyRequestedAtTierOneIsFlooredAndNotWritten()
    {
        // A maker declaring Tier 1 on a kill-switch key would otherwise have it applied instantly,
        // with no second pair of eyes. It must be floored to Sensitive, which means pending — and
        // nothing may exist in the table until a checker approves it.
        var key = UniqueKey("lockdown.realstack");
        var makerId = Guid.NewGuid();

        await RealStack.RunAdminAsync(async sp =>
        {
            var result = await sp.GetRequiredService<ConfigurationService>().SetConfigurationAsync(
                new SetConfigurationCommand(key, "true", "real-stack tier floor", makerId) { Tier = (int)ConfigTier.Standard });

            Assert.True(result.IsSuccess, result.Error);
            Assert.Equal("pending_approval", result.Value!.Status);
            Assert.Equal(ConfigTier.Sensitive, result.Value.Tier);
            return 0;
        });

        await RealStack.RunAdminAsync(async sp =>
        {
            var row = await sp.GetRequiredService<AdminRepository>().GetConfigurationByKeyAsync(key);
            Assert.Null(row);
            return 0;
        });
    }

    [RealStackFact]
    public async Task ANewCredentialNamedKeyCannotBeCreatedByAnApproval()
    {
        // Secretness is not carried on an approval request, so creating a credential-named key this
        // way would create it NON-secret — readable in plaintext on every read path.
        var key = UniqueKey("paystack.secret_key");

        await RealStack.RunAdminAsync(async sp =>
        {
            var result = await sp.GetRequiredService<ConfigurationService>().ApplyApprovedChangeAsync(
                key, "sk_live_should_never_be_written", ApprovalRequestType.ConfigChangeTier3,
                Guid.NewGuid(), Guid.NewGuid(), "real-stack credential guard");

            Assert.True(result.IsFailure);
            Assert.Contains("credential", result.Error!, StringComparison.OrdinalIgnoreCase);

            var row = await sp.GetRequiredService<AdminRepository>().GetConfigurationByKeyAsync(key);
            Assert.Null(row);
            return 0;
        });
    }

    [RealStackFact]
    public async Task ANewPlainKeyIsCreatedByAnApprovalAndIsThenReadable()
    {
        var key = UniqueKey("test.plain");
        var makerId = Guid.NewGuid();
        var checkerId = Guid.NewGuid();

        try
        {
            await RealStack.RunAdminAsync(async sp =>
            {
                var result = await sp.GetRequiredService<ConfigurationService>().ApplyApprovedChangeAsync(
                    key, "42", ApprovalRequestType.ConfigChangeTier2, makerId, checkerId, "real-stack create");

                Assert.True(result.IsSuccess, result.Error);
                return 0;
            });

            // Read back through a fresh scope: the row is really committed, not just tracked.
            await RealStack.RunAdminAsync(async sp =>
            {
                var detail = await sp.GetRequiredService<ConfigurationService>().GetConfigurationAsync(key);
                Assert.True(detail.IsSuccess, detail.Error);
                Assert.Equal("42", detail.Value!.Value);
                Assert.False(detail.Value.IsSecret);
                return 0;
            });
        }
        finally
        {
            await RemoveConfigAsync(key);
        }
    }

    // ── Redis ────────────────────────────────────────────────────────────────

    [RealStackFact]
    public async Task ARevokedTokenIsRememberedInRedis()
    {
        // The suite mocks IConnectionMultiplexer everywhere else, so this is the only place the real
        // key/TTL behaviour is exercised at all.
        var service = new RedisTokenBlacklistService(
            RealStack.Redis(), NullLogger<RedisTokenBlacklistService>.Instance);
        var jti = $"realstack-{Guid.NewGuid():N}";

        Assert.False(await service.IsJwtBlacklistedAsync(jti));

        await service.BlacklistJwtAsync(jti, TimeSpan.FromMinutes(5));

        Assert.True(await service.IsJwtBlacklistedAsync(jti));

        await service.ClearUserBlacklistAsync(Guid.NewGuid());
    }

    [RealStackFact]
    public async Task BlacklistingAUserTokenRevokesEverySession()
    {
        var service = new RedisTokenBlacklistService(
            RealStack.Redis(), NullLogger<RedisTokenBlacklistService>.Instance);
        var userId = Guid.NewGuid();

        Assert.False(await service.IsUserBlacklistedAsync(userId));

        await service.RevokeAllUserTokensAsync(userId);

        Assert.True(await service.IsUserBlacklistedAsync(userId));

        await service.ClearUserBlacklistAsync(userId);
        Assert.False(await service.IsUserBlacklistedAsync(userId));
    }

    /// <summary>
    /// A migrated database must be usable by the host without the raw bootstrap in Program.cs.
    /// This exists because the opposite was once asserted, from evidence that could not support it:
    /// the harness ran only the Admin migrations, found no dispute table, and recorded the absence
    /// as migration drift. Measured properly — Dispute migrations on the same database — the table
    /// and every hardening column the host reads are there, so the claim is now a test rather than
    /// a comment.
    ///
    /// It migrates a database it creates empty for the occasion. Against the shared test database
    /// the same assertions would hold even if the migrations created nothing, since an earlier run
    /// had already built the schema — a test that cannot fail is worse than no test.
    /// </summary>
    [RealStackFact]
    public async Task MigrationsAloneCreateTheDisputeMessageTable()
    {
        var (database, connectionString) = await RealStack.CreateThrowawayDatabaseAsync();
        try
        {
            var options = new DbContextOptionsBuilder<PayGuard.Dispute.Infrastructure.DisputeDbContext>()
                .UseNpgsql(connectionString)
                .Options;

            await using var db = new PayGuard.Dispute.Infrastructure.DisputeDbContext(options);
            await db.Database.MigrateAsync();

            var tables = await db.Database
                .SqlQuery<string>($@"
                    SELECT table_name AS ""Value""
                    FROM information_schema.tables
                    WHERE table_schema = 'dispute'")
                .ToListAsync();

            Assert.Contains("dispute_messages", tables);
            Assert.Contains("dispute_evidence", tables);
            Assert.Contains("dispute_fault_links", tables);

            var columns = await db.Database
                .SqlQuery<string>($@"
                    SELECT column_name AS ""Value""
                    FROM information_schema.columns
                    WHERE table_schema = 'dispute' AND table_name = 'dispute_messages'")
                .ToListAsync();

            // The columns the hardening work added on top of the original three.
            foreach (var expected in new[]
                     {
                         "Id", "DisputeId", "SenderId", "Message", "CreatedAt",
                         "IsAdminMessage", "SenderRole", "Flagged", "FlaggedReason", "UpdatedAt",
                     })
            {
                Assert.Contains(expected, columns);
            }
        }
        finally
        {
            await RealStack.DropThrowawayDatabaseAsync(database);
        }
    }
}

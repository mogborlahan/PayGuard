using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PayGuard.Admin.Domain;

namespace PayGuard.AdminApi.Tests.IntegrationTests;

public class BreakGlassExpiryRealStackTests
{
    [RealStackFact]
    public async Task ExpireStaleBreakGlassSessionsAsync_ExpiresOnlyStaleActiveSessions()
    {
        var marker = Guid.NewGuid().ToString("N");
        var requestedBy = Guid.NewGuid();
        var now = DateTime.UtcNow;

        var stale = new BreakGlassAccess(requestedBy, BreakGlassAspect.All, $"stale-{marker}");
        var future = new BreakGlassAccess(requestedBy, BreakGlassAspect.All, $"future-{marker}");
        var alreadyExpired = new BreakGlassAccess(requestedBy, BreakGlassAspect.All, $"expired-{marker}");

        Assert.True(alreadyExpired.Expire().IsSuccess);

        try
        {
            await RealStack.RunAdminAsync(async sp =>
            {
                var db = sp.GetRequiredService<AdminDbContext>();
                db.BreakGlassAccesses.AddRange(stale, future, alreadyExpired);
                db.Entry(stale).Property(b => b.ExpiresAt).CurrentValue = now.AddMinutes(-1);
                await db.SaveChangesAsync();

                var repository = sp.GetRequiredService<AdminRepository>();
                await repository.ExpireStaleBreakGlassSessionsAsync();

                db.ChangeTracker.Clear();

                var staleAfter = await db.BreakGlassAccesses.AsNoTracking()
                    .SingleAsync(b => b.Id == stale.Id);
                var futureAfter = await db.BreakGlassAccesses.AsNoTracking()
                    .SingleAsync(b => b.Id == future.Id);
                var alreadyExpiredAfter = await db.BreakGlassAccesses.AsNoTracking()
                    .SingleAsync(b => b.Id == alreadyExpired.Id);

                Assert.Equal(BreakGlassStatus.Expired, staleAfter.Status);
                Assert.NotNull(staleAfter.ResolvedAt);
                Assert.True(staleAfter.ResolvedAt >= now);
                Assert.True(staleAfter.UpdatedAt >= now);

                Assert.Equal(BreakGlassStatus.Active, futureAfter.Status);
                Assert.Null(futureAfter.ResolvedAt);

                Assert.Equal(BreakGlassStatus.Expired, alreadyExpiredAfter.Status);
                Assert.NotNull(alreadyExpiredAfter.ResolvedAt);
                Assert.Equal(
                    alreadyExpired.ResolvedAt!.Value,
                    alreadyExpiredAfter.ResolvedAt!.Value,
                    TimeSpan.FromMilliseconds(1));

                return 0;
            });
        }
        finally
        {
            await RealStack.RunAdminAsync(async sp =>
            {
                var db = sp.GetRequiredService<AdminDbContext>();
                await db.BreakGlassAccesses
                    .Where(b => b.Reason.Contains(marker))
                    .ExecuteDeleteAsync();
                return 0;
            });
        }
    }
}

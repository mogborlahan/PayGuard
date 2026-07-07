using Microsoft.EntityFrameworkCore;
using PayGuard.Notifications.Domain;
using PayGuard.Notifications.Infrastructure;
using PayGuard.Shared.Enums;

namespace PayGuard.Web.Tests.RepositoryTests;

public class NotificationRepositoryTests
{
    private static NotificationDbContext CreateDbContext(string dbName)
    {
        var options = new DbContextOptionsBuilder<NotificationDbContext>()
            .UseInMemoryDatabase(databaseName: dbName)
            .Options;
        return new NotificationDbContext(options);
    }

    [Fact]
    public async Task AddAsync_PersistsNotification()
    {
        using var ctx = CreateDbContext(Guid.NewGuid().ToString());
        var repo = new NotificationRepository(ctx);
        var notification = new Notification(Guid.NewGuid(), NotificationType.Email, "email",
            "user@test.com", "Welcome", "Hello!");

        await repo.AddAsync(notification);

        var saved = await ctx.Notifications.FindAsync(notification.Id);
        Assert.NotNull(saved);
        Assert.Equal("user@test.com", saved!.Recipient);
        Assert.Equal("Welcome", saved.Subject);
        Assert.False(saved.IsSent);
        Assert.False(saved.IsRead);
    }

    [Fact]
    public async Task GetByUserAsync_ReturnsUserNotifications()
    {
        using var ctx = CreateDbContext(Guid.NewGuid().ToString());
        var repo = new NotificationRepository(ctx);
        var userId = Guid.NewGuid();

        for (int i = 0; i < 3; i++)
            ctx.Notifications.Add(new Notification(userId, NotificationType.Email, "email",
                $"user{i}@test.com", $"Subject {i}", $"Body {i}"));

        ctx.Notifications.Add(new Notification(Guid.NewGuid(), NotificationType.SMS, "sms",
            "other@test.com", "Other", "Other"));
        await ctx.SaveChangesAsync();

        var results = await repo.GetByUserAsync(userId, false, 0, 10);

        Assert.Equal(3, results.Count);
        Assert.All(results, n => Assert.Equal(userId, n.UserId));
    }

    [Fact]
    public async Task GetByUserAsync_FiltersUnreadOnly()
    {
        using var ctx = CreateDbContext(Guid.NewGuid().ToString());
        var repo = new NotificationRepository(ctx);
        var userId = Guid.NewGuid();
        var read = new Notification(userId, NotificationType.Email, "email", "u@t.com", "Read", "Body");
        read.MarkRead();
        ctx.Notifications.Add(read);
        ctx.Notifications.Add(new Notification(userId, NotificationType.Email, "email", "u@t.com", "Unread", "Body"));
        await ctx.SaveChangesAsync();

        var all = await repo.GetByUserAsync(userId, false, 0, 10);
        Assert.Equal(2, all.Count);

        var unread = await repo.GetByUserAsync(userId, true, 0, 10);
        Assert.Single(unread);
    }

    [Fact]
    public async Task GetUnreadCountAsync_ReturnsCorrectCount()
    {
        using var ctx = CreateDbContext(Guid.NewGuid().ToString());
        var repo = new NotificationRepository(ctx);
        var userId = Guid.NewGuid();
        var read = new Notification(userId, NotificationType.SMS, "sms", "u@t.com", "Read", "Body");
        read.MarkRead();
        ctx.Notifications.Add(read);
        ctx.Notifications.Add(new Notification(userId, NotificationType.Email, "email", "u@t.com", "Unread1", "Body"));
        ctx.Notifications.Add(new Notification(userId, NotificationType.Push, "push", "u@t.com", "Unread2", "Body"));
        await ctx.SaveChangesAsync();

        var count = await repo.GetUnreadCountAsync(userId);

        Assert.Equal(2, count);
    }

    [Fact]
    public async Task GetByIdAsync_ReturnsNotification()
    {
        using var ctx = CreateDbContext(Guid.NewGuid().ToString());
        var repo = new NotificationRepository(ctx);
        var notification = new Notification(Guid.NewGuid(), NotificationType.InApp, "in-app",
            "u@t.com", "Test", "Body");
        ctx.Notifications.Add(notification);
        await ctx.SaveChangesAsync();

        var result = await repo.GetByIdAsync(notification.Id);

        Assert.NotNull(result);
        Assert.Equal("Test", result!.Subject);
    }

    [Fact]
    public async Task Update_SavesChanges()
    {
        using var ctx = CreateDbContext(Guid.NewGuid().ToString());
        var repo = new NotificationRepository(ctx);
        var notification = new Notification(Guid.NewGuid(), NotificationType.Email, "email",
            "u@t.com", "Test", "Body");
        ctx.Notifications.Add(notification);
        await ctx.SaveChangesAsync();

        notification.MarkRead();
        await ctx.SaveChangesAsync();

        var updated = await repo.GetByIdAsync(notification.Id);
        Assert.NotNull(updated);
        Assert.True(updated!.IsRead);
        Assert.NotNull(updated.ReadAt);
    }
}

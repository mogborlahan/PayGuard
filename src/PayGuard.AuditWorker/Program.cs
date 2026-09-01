using Microsoft.EntityFrameworkCore;
using PayGuard.Admin.Infrastructure;
using PayGuard.Shared.Abstractions;

var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddHttpClient("ImmuDb", client => client.Timeout = TimeSpan.FromSeconds(5));
builder.Services.AddDbContextPool<AdminDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("Default")));
builder.Services.AddSingleton<ImmuDbAuditService>();
builder.Services.AddSingleton<WorkerMetrics>();
builder.Services.AddHostedService<ImmutableAuditOutboxWorker>();

var host = builder.Build();

if (builder.Configuration.GetValue<bool>("Database:ApplyMigrationsOnStartup"))
{
    using var scope = host.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<AdminDbContext>();
    await db.Database.MigrateAsync();
}

await host.RunAsync();

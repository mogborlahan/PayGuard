using System.Collections.Concurrent;
using System.Data;
using Microsoft.EntityFrameworkCore;
using PayGuard.Admin;
using PayGuard.Admin.Domain;
using PayGuard.Admin.Infrastructure;
using PayGuard.Admin.Infrastructure.Logging;
using PayGuard.Shared.Abstractions;
using Serilog;

var builder = Host.CreateApplicationBuilder(args);

// Capture this process's own Error/Fatal log events into the shared error-events
// pipeline so the admin Error Events section shows failures from the audit worker too.
var errorEventQueue = new ConcurrentQueue<ErrorLogEntry>();
Log.Logger = new LoggerConfiguration()
    .ReadFrom.Configuration(builder.Configuration)
    .Enrich.FromLogContext()
    .WriteTo.Sink(new ErrorEventSink(errorEventQueue, ErrorSource.BackgroundService))
    .WriteTo.Console()
    .CreateLogger();
builder.Services.AddSerilog(Log.Logger);

builder.Services.AddHttpClient("ImmuDb", client => client.Timeout = TimeSpan.FromSeconds(5));
builder.Services.AddDbContextPool<AdminDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("Default")));
builder.Services.AddScoped<AdminRepository>();
builder.Services.AddSingleton<ImmuDbAuditService>();
builder.Services.AddSingleton<ImmuDbErrorEventStore>();
builder.Services.AddSingleton<WorkerMetrics>();
builder.Services.AddHostedService<ImmutableAuditOutboxWorker>();
builder.Services.AddErrorEventPersisting(errorEventQueue);

var host = builder.Build();

if (builder.Configuration.GetValue<bool>("Database:ApplyMigrationsOnStartup"))
{
    using var scope = host.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<AdminDbContext>();

    // Same Postgres advisory-lock key the web startup reconciler uses, so a fresh-DB
    // first boot can't race web (or another worker instance) applying AdminDbContext
    // migrations concurrently.
    var connection = db.Database.GetDbConnection();
    var openedHere = connection.State != ConnectionState.Open;
    if (openedHere)
        await connection.OpenAsync();
    try
    {
        await using (var cmd = connection.CreateCommand())
        {
            cmd.CommandText = "SELECT pg_advisory_lock(72420910)";
            await cmd.ExecuteNonQueryAsync();
        }
        await db.Database.MigrateAsync();
    }
    finally
    {
        await using (var cmd = connection.CreateCommand())
        {
            cmd.CommandText = "SELECT pg_advisory_unlock(72420910)";
            await cmd.ExecuteNonQueryAsync();
        }
        if (openedHere)
            await connection.CloseAsync();
    }
}

await host.RunAsync();
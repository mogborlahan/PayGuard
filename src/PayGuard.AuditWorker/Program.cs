using Microsoft.EntityFrameworkCore;
using PayGuard.Admin.Infrastructure;

var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddHttpClient("ImmuDb", client => client.Timeout = TimeSpan.FromSeconds(5));
builder.Services.AddDbContextPool<AdminDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("Default")));
builder.Services.AddSingleton<ImmuDbAuditService>();
builder.Services.AddHostedService<ImmutableAuditOutboxWorker>();

await builder.Build().RunAsync();

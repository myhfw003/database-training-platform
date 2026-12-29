using System.Text;
using Dtp.Api.Data;
using Dtp.Shared;
using Dtp.Shared.Health;
using Microsoft.EntityFrameworkCore;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

builder.Host.UseSerilog((ctx, cfg) => cfg
    .ReadFrom.Configuration(ctx.Configuration)
    .Enrich.FromLogContext()
    .WriteTo.Console());

var metadataCs = builder.Configuration.GetConnectionString("Metadata")
                 ?? "Host=localhost;Port=5432;Database=dtp;Username=dtp;Password=dtp";
var fileStoreEndpoint = builder.Configuration["FileStore:Endpoint"] ?? "http://localhost:8333";

builder.Services.AddDbContext<DtpDbContext>(o =>
    o.UseNpgsql(metadataCs, npg => npg.CommandTimeout(2)));
builder.Services.AddHttpClient("probe", c => c.Timeout = TimeSpan.FromSeconds(2));

var app = builder.Build();

// 07 §2.3：`dotnet Dtp.Api.dll migrate` 执行迁移后退出
if (args.Contains("migrate"))
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<DtpDbContext>();
    await db.Database.MigrateAsync();
    await db.Database.ExecuteSqlRawAsync("""
        INSERT INTO schema_meta (key, value, updated_at)
        VALUES ('schema_version', 'm0', now())
        ON CONFLICT (key) DO UPDATE SET value = EXCLUDED.value, updated_at = now();
        """);
    Console.WriteLine("migrations applied");
    return;
}

await TryMigrateAsync(app);

app.MapGet("/healthz", async (DtpDbContext db, IHttpClientFactory httpFactory) =>
{
    var entries = new List<HealthEntry> { new("self", HealthEntry.Healthy) };

    try
    {
        var ok = await db.Database.CanConnectAsync();
        entries.Add(ok
            ? new("postgres", HealthEntry.Healthy)
            : new("postgres", HealthEntry.Unhealthy, "cannot connect"));
    }
    catch (Exception ex)
    {
        entries.Add(new("postgres", HealthEntry.Unhealthy, ex.GetBaseException().Message));
    }

    try
    {
        var http = httpFactory.CreateClient("probe");
        using var resp = await http.GetAsync(fileStoreEndpoint);
        entries.Add((int)resp.StatusCode < 500
            ? new("seaweedfs", HealthEntry.Healthy, $"HTTP {(int)resp.StatusCode}")
            : new("seaweedfs", HealthEntry.Unhealthy, $"HTTP {(int)resp.StatusCode}"));
    }
    catch (Exception ex)
    {
        entries.Add(new("seaweedfs", HealthEntry.Unhealthy, ex.GetBaseException().Message));
    }

    var json = HealthReport.ToJson("api", entries, DateTimeOffset.UtcNow);
    var code = HealthReport.AggregateStatus(entries) == HealthEntry.Unhealthy ? 503 : 200;
    return Results.Content(json, "application/json", Encoding.UTF8, code);
});

app.MapGet("/api/v1/info", () => Results.Json(new
{
    product = AppInfo.ProductName,
    service = "api",
    version = AppInfo.Version,
}));

app.MapGet("/api/v1/schema", async (DtpDbContext db) =>
{
    var version = await db.SchemaMeta
        .Where(m => m.Key == "schema_version")
        .Select(m => m.Value)
        .FirstOrDefaultAsync();
    return Results.Json(new { schemaVersion = version ?? "unknown" });
});

app.Run();

static async Task TryMigrateAsync(WebApplication app)
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<DtpDbContext>();
    var log = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("Startup");
    for (var attempt = 1; attempt <= 5; attempt++)
    {
        try
        {
            await db.Database.MigrateAsync();
            log.LogInformation("metadata database migrated");
            return;
        }
        catch (Exception ex)
        {
            log.LogWarning("migrate attempt {Attempt} failed: {Message}", attempt, ex.GetBaseException().Message);
            await Task.Delay(TimeSpan.FromSeconds(2));
        }
    }
    log.LogError("migrate gave up; /healthz will report database state");
}

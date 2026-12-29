using System.Text;
using Dtp.Shared;
using Dtp.Shared.Health;
using Docker.DotNet;
using Npgsql;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ASPNETCORE_URLS")))
{
    builder.WebHost.UseUrls("http://0.0.0.0:5101");
}

builder.Host.UseSerilog((ctx, cfg) => cfg
    .ReadFrom.Configuration(ctx.Configuration)
    .Enrich.FromLogContext()
    .WriteTo.Console());

var metadataCs = builder.Configuration.GetConnectionString("Metadata")
                 ?? "Host=localhost;Port=5432;Database=dtp;Username=dtp;Password=dtp";
var socketPath = builder.Configuration["Docker:SocketPath"] ?? "/var/run/docker.sock";

builder.Services.AddSingleton(new DockerProbe(socketPath));
builder.Services.AddHostedService<HeartbeatWorker>();

var app = builder.Build();

app.MapGet("/healthz", async (DockerProbe docker) =>
{
    var entries = new List<HealthEntry> { new("self", HealthEntry.Healthy) };

    try
    {
        var csb = new NpgsqlConnectionStringBuilder(metadataCs) { Timeout = 2, CommandTimeout = 2 };
        await using var conn = new NpgsqlConnection(csb.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand("SELECT 1", conn);
        await cmd.ExecuteScalarAsync();
        entries.Add(new("postgres", HealthEntry.Healthy));
    }
    catch (Exception ex)
    {
        entries.Add(new("postgres", HealthEntry.Unhealthy, ex.GetBaseException().Message));
    }

    var (dockerOk, dockerDetail) = await docker.CheckAsync();
    entries.Add(dockerOk
        ? new("docker", HealthEntry.Healthy, dockerDetail)
        : new("docker", HealthEntry.Unhealthy, dockerDetail));

    var json = HealthReport.ToJson("worker", entries, DateTimeOffset.UtcNow);
    var code = HealthReport.AggregateStatus(entries) == HealthEntry.Unhealthy ? 503 : 200;
    return Results.Content(json, "application/json", Encoding.UTF8, code);
});

app.MapGet("/internal/ping", () => Results.Json(new
{
    product = AppInfo.ProductName,
    service = "worker",
    version = AppInfo.Version,
}));

app.Run();

sealed class HeartbeatWorker(ILogger<HeartbeatWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation("worker heartbeat started (M0 skeleton)");
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            logger.LogDebug("heartbeat");
        }
    }
}

sealed record DockerProbe(string SocketPath)
{
    public async Task<(bool Ok, string? Detail)> CheckAsync()
    {
        try
        {
            using var client = new DockerClientBuilder()
                .WithEndpoint(new Uri("unix://" + SocketPath))
                .WithTimeout(TimeSpan.FromSeconds(3))
                .Build();
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            var version = await client.System.GetVersionAsync(cts.Token);
            return (true, version.Version);
        }
        catch (Exception ex)
        {
            return (false, ex.GetBaseException().Message);
        }
    }
}

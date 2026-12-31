using System.Text;
using Dtp.Shared;
using Dtp.Shared.Health;
using Dtp.Shared.Internal;
using Dtp.Worker.Executor;
using Dtp.Worker.Orchestration;
using Dtp.Worker.Orchestration.Evaluation;
using Dtp.Worker.Orchestration.Faults;
using Dtp.Worker.Sql;
using Dtp.Worker.Terminal;
using Npgsql;
using Serilog;

// 02 §3.3 加固：终端/SQL 路径与编排共用线程池，提高最小线程数，避免心跳续租被饿死
ThreadPool.SetMinThreads(64, 64);

var builder = WebApplication.CreateBuilder(args);

if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ASPNETCORE_URLS")))
{
    builder.WebHost.UseUrls("http://0.0.0.0:5101");
}

builder.Host.UseSerilog((ctx, cfg) =>
{
    var dataDir = ctx.Configuration["Storage:DataDir"] ?? "/data/dtp";
    cfg.ReadFrom.Configuration(ctx.Configuration)
        .Enrich.FromLogContext()
        .WriteTo.Console()
        // 07 §6：滚动文件日志 /data/dtp/logs/worker-*.log，按天滚动，保留 14 天
        .WriteTo.File(Path.Combine(dataDir, "logs", "worker-.log"),
            rollingInterval: RollingInterval.Day,
            retainedFileCountLimit: 14,
            fileSizeLimitBytes: 100L * 1024 * 1024,
            rollOnFileSizeLimit: true,
            outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] {Message:lj}{NewLine}{Exception}");
});

var metadataCs = builder.Configuration.GetConnectionString("Metadata")
                 ?? "Host=localhost;Port=5432;Database=dtp;Username=dtp;Password=dtp";
var hmacKey = builder.Configuration["Internal:HmacKey"];
var ticketKey = builder.Configuration["Jwt:SigningKey"];
if (builder.Environment.IsDevelopment())
{
    hmacKey = string.IsNullOrWhiteSpace(hmacKey) ? "dtp-development-only-hmac-key-change-me-32bytes" : hmacKey;
    ticketKey = string.IsNullOrWhiteSpace(ticketKey) ? "dtp-development-only-signing-key-change-me-32bytes" : ticketKey;
}
if (string.IsNullOrWhiteSpace(hmacKey) || string.IsNullOrWhiteSpace(ticketKey))
{
    throw new InvalidOperationException("缺少 Internal:HmacKey 或 Jwt:SigningKey 配置");
}
if (!builder.Environment.IsDevelopment())
{
    Dtp.Shared.SecretRules.EnsureStrong("Internal:HmacKey", hmacKey);
    Dtp.Shared.SecretRules.EnsureStrong("Jwt:SigningKey", ticketKey);
}

var sandboxOptions = new SandboxOptions
{
    DataDir = builder.Configuration["Storage:DataDir"] ?? "/data/dtp",
    SocketPath = builder.Configuration["Docker:SocketPath"] ?? "/var/run/docker.sock",
    ProvisionConcurrency = int.TryParse(builder.Configuration["Worker:Concurrency"], out var concurrency) ? concurrency : 5,
    // 磁盘配额只在 XFS+pquota 宿主机生效；非 XFS 调试环境可设 0 关闭（见 docs/07 §1.3）
    DiskLimitMiB = long.TryParse(builder.Configuration["Sandbox:DiskLimitMiB"], out var diskLimit) ? diskLimit : 512,
};
var orchestrationOptions = new OrchestrationOptions
{
    WorkerId = builder.Configuration["Worker:Id"] ?? $"{Environment.MachineName}:{Environment.ProcessId}:{Guid.NewGuid():N}",
    ApiBaseUrl = builder.Configuration["Api:InternalBaseUrl"] ?? "http://api:8080",
};
var internalKeys = new InternalKeys(hmacKey!, ticketKey!);

builder.Services.AddSingleton(sandboxOptions);
builder.Services.AddSingleton(orchestrationOptions);
// 编排/判定/注入组件通过 IOptions<T> 注入配置，这里显式包装，避免落到默认值（如 /data/dtp）
builder.Services.AddSingleton<Microsoft.Extensions.Options.IOptions<SandboxOptions>>(
    Microsoft.Extensions.Options.Options.Create(sandboxOptions));
builder.Services.AddSingleton<Microsoft.Extensions.Options.IOptions<OrchestrationOptions>>(
    Microsoft.Extensions.Options.Options.Create(orchestrationOptions));
builder.Services.AddSingleton(internalKeys);
builder.Services.AddSingleton(new WorkerStore(metadataCs));
builder.Services.AddSingleton(new Dtp.Shared.Storage.ObjectStorageClient(new Dtp.Shared.Storage.ObjectStorageSettings(
    Endpoint: builder.Configuration["FileStore:Endpoint"] ?? "http://localhost:9000",
    UseS3: bool.TryParse(builder.Configuration["FileStore:UseS3"], out var fileStoreS3) && fileStoreS3,
    Bucket: builder.Configuration["FileStore:Bucket"] ?? "dtp",
    AccessKey: builder.Configuration["FileStore:AccessKey"] ?? "",
    SecretKey: builder.Configuration["FileStore:SecretKey"] ?? "",
    Region: builder.Configuration["FileStore:Region"] ?? "us-east-1")));
builder.Services.AddSingleton<SandboxRegistry>();
builder.Services.AddSingleton<DockerSandboxClient>();
builder.Services.AddSingleton<SandboxDbClient>();
builder.Services.AddSingleton<ErIntrospector>();
var evaluatorOptions = new EvaluatorOptions
{
    AllowCustomCheck = bool.TryParse(builder.Configuration["Security:AllowCustomCheck"], out var allowCustom) && allowCustom,
    TotalBudgetSeconds = int.TryParse(builder.Configuration["Evaluator:TotalBudgetSeconds"], out var budget) ? budget : 60,
};
builder.Services.AddSingleton(evaluatorOptions);
builder.Services.AddSingleton<Microsoft.Extensions.Options.IOptions<EvaluatorOptions>>(
    Microsoft.Extensions.Options.Options.Create(evaluatorOptions));
builder.Services.AddSingleton(new TerminalTicketService(ticketKey!));
builder.Services.AddHttpClient<InternalEventClient>(http =>
{
    http.BaseAddress = new Uri(orchestrationOptions.ApiBaseUrl);
    http.Timeout = TimeSpan.FromSeconds(10);
});
builder.Services.AddHttpClient<InternalProgressClient>(http =>
{
    http.BaseAddress = new Uri(orchestrationOptions.ApiBaseUrl);
    http.Timeout = TimeSpan.FromSeconds(10);
});
builder.Services.AddSingleton<Evaluator>();
builder.Services.AddSingleton<FaultInjector>();
builder.Services.AddSingleton<PackageProvisioner>();
builder.Services.AddSingleton<AttemptOrchestrator>();
builder.Services.AddHostedService<PeriodicEvaluator>();
builder.Services.AddSingleton<WorkerRuntimeSettings>();
builder.Services.AddHostedService<JobPoller>();
builder.Services.AddHostedService<Reaper>();
builder.Services.AddHostedService<HeartbeatWorker>();

var app = builder.Build();

app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(30) });
app.UseTerminalGateway();
app.UseSqlGateway();

app.MapGet("/healthz", async (DockerSandboxClient docker) =>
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

    try
    {
        var version = await docker.GetEngineVersionAsync();
        entries.Add(new("docker", HealthEntry.Healthy, version));
    }
    catch (Exception ex)
    {
        entries.Add(new("docker", HealthEntry.Unhealthy, ex.GetBaseException().Message));
    }

    var json = HealthReport.ToJson("worker", entries, DateTimeOffset.UtcNow);
    var code = HealthReport.AggregateStatus(entries) == HealthEntry.Unhealthy ? 503 : 200;
    return Results.Content(json, "application/json", Encoding.UTF8, code);
});

app.MapPost("/internal/attempts/{id:long}/containers/{role}/{action}", async (
    long id, string role, string action, HttpContext ctx, InternalKeys keys, SandboxRegistry registry, DockerSandboxClient docker, WorkerStore store, ILogger<Program> logger) =>
{
    var body = await ReadBodyAsync(ctx);
    var timestamp = ctx.Request.Headers[InternalHmac.TimestampHeader].ToString();
    var signature = ctx.Request.Headers[InternalHmac.SignatureHeader].ToString();
    if (!InternalHmac.VerifySignature(keys.HmacKey, "POST", ctx.Request.Path, timestamp, DateTimeOffset.UtcNow.ToUnixTimeSeconds(), body, signature))
    {
        return Results.Json(new { errorCode = "invalid_signature", message = "内部调用签名校验失败" }, statusCode: 401);
    }
    if (!registry.TryGetRole(id, role, out var session))
    {
        return Results.Json(new { errorCode = "session_not_found", message = "沙箱会话不存在（Worker 可能已重启）" }, statusCode: 404);
    }
    var act = action.ToLowerInvariant();
    if (act == "stop")
    {
        await docker.StopContainerAsync(session.ContainerId, ctx.RequestAborted);
    }
    else if (act == "start")
    {
        await docker.StartContainerAsync(session.ContainerId, ctx.RequestAborted);
        // 容器停止时 Docker 的 IP 为 "invalid IP"；启动后刷新会话 IP 并等待网络端点就绪
        for (var i = 0; i < 30; i++)
        {
            var ip = await docker.GetContainerIpAsync(session.ContainerId, session.NetworkName, ctx.RequestAborted);
            if (!string.IsNullOrWhiteSpace(ip) && ip != "invalid IP")
            {
                registry.UpdateIpAddress(id, role, ip);
                break;
            }
            await Task.Delay(100, ctx.RequestAborted);
        }
    }
    else
    {
        return Results.Json(new { errorCode = "invalid_action", message = "action 只能是 start 或 stop" }, statusCode: 400);
    }
    var running = await docker.IsRunningAsync(session.ContainerId, ctx.RequestAborted);
    await store.SetContainerStateAsync(id, role, running ? "ready" : "stopped", removed: false, ctx.RequestAborted);
    logger.LogInformation("attempt {AttemptId} container {Role} {Action} -> running={Running}", id, role, act, running);
    return Results.Json(new { role, action = act, running });
}).AllowAnonymous();

app.MapGet("/internal/ping", () => Results.Json(new
{
    product = AppInfo.ProductName,
    service = "worker",
    version = AppInfo.Version,
}));

app.Run();

static async Task<byte[]> ReadBodyAsync(HttpContext ctx)
{
    using var ms = new MemoryStream();
    await ctx.Request.Body.CopyToAsync(ms, ctx.RequestAborted);
    return ms.ToArray();
}

sealed class HeartbeatWorker(ILogger<HeartbeatWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation("worker heartbeat started");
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

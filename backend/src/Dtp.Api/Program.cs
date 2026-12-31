using System.Text;
using Dtp.Api.Admin;
using Dtp.Api.Attempts;
using Dtp.Api.Auth;
using Dtp.Api.Catalog;
using Dtp.Api.Common;
using Dtp.Api.Data;
using Dtp.Api.Data.Entities;
using Dtp.Api.Er;
using Dtp.Api.Packages;
using Dtp.Api.Realtime;
using Dtp.Shared;
using Dtp.Shared.Storage;
using Dtp.Shared.Health;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

builder.Host.UseSerilog((ctx, cfg) =>
{
    var dataDir = ctx.Configuration["Storage:DataDir"] ?? "/data/dtp";
    cfg.ReadFrom.Configuration(ctx.Configuration)
        .Enrich.FromLogContext()
        .WriteTo.Console()
        // 07 §6：滚动文件日志 /data/dtp/logs/api-*.log，按天滚动，保留 14 天
        .WriteTo.File(Path.Combine(dataDir, "logs", "api-.log"),
            rollingInterval: RollingInterval.Day,
            retainedFileCountLimit: 14,
            fileSizeLimitBytes: 100L * 1024 * 1024,
            rollOnFileSizeLimit: true,
            outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] {Message:lj}{NewLine}{Exception}");
});

var metadataCs = builder.Configuration.GetConnectionString("Metadata")
                 ?? "Host=localhost;Port=5432;Database=dtp;Username=dtp;Password=dtp";

var jwtOptions = new JwtOptions();
builder.Configuration.GetSection(JwtOptions.SectionName).Bind(jwtOptions);
if (string.IsNullOrWhiteSpace(jwtOptions.SigningKey))
{
    if (builder.Environment.IsDevelopment())
    {
        // 仅本地开发兜底；生产必须通过 Jwt__SigningKey 注入（07 §9）
        jwtOptions.SigningKey = "dtp-development-only-signing-key-change-me-32bytes";
    }
    else
    {
        throw new InvalidOperationException("缺少 Jwt:SigningKey 配置（至少 32 字节）");
    }
}
var jwtOptionsInstance = Options.Create(jwtOptions);
var tokenService = new TokenService(jwtOptionsInstance);

var hmacKey = builder.Configuration["Internal:HmacKey"];
if (string.IsNullOrWhiteSpace(hmacKey))
{
    if (builder.Environment.IsDevelopment())
    {
        hmacKey = "dtp-development-only-hmac-key-change-me-32bytes";
    }
    else
    {
        throw new InvalidOperationException("缺少 Internal:HmacKey 配置");
    }
}
if (!builder.Environment.IsDevelopment())
{
    // 公测 P0：生产环境强制强密钥，拒绝开发兜底值、过短密钥与示例占位值
    SecretRules.EnsureStrong("Jwt:SigningKey", jwtOptions.SigningKey);
    SecretRules.EnsureStrong("Internal:HmacKey", hmacKey);
    if (string.Equals(jwtOptions.SigningKey, hmacKey, StringComparison.Ordinal))
    {
        throw new InvalidOperationException("Jwt:SigningKey 与 Internal:HmacKey 不能使用同一个密钥");
    }
}
var internalKeys = new Dtp.Shared.Internal.InternalKeys(hmacKey, jwtOptions.SigningKey);

builder.Services.AddSingleton(jwtOptionsInstance);
builder.Services.AddSingleton(tokenService);
builder.Services.AddSingleton(new Dtp.Shared.Internal.TerminalTicketService(jwtOptions.SigningKey));
builder.Services.AddSingleton(internalKeys);
builder.Services.AddSingleton(BuildObjectStore(builder.Configuration));
builder.Services.AddSingleton<PackageStorage>();
builder.Services.AddSingleton<Dtp.Api.Admin.PlatformSettingsStore>();
builder.Services.AddSingleton(ImageWhitelist.Load(
    builder.Configuration["Security:WhitelistPath"] ?? "/app/config/whitelist.txt",
    LoggerFactory.Create(b => b.AddConsole()).CreateLogger("Whitelist")));
builder.Services.AddScoped<Dtp.Api.Realtime.IRealtimeNotifier, Dtp.Api.Realtime.SignalRNotifier>();
builder.Services.AddHttpClient<WorkerSqlClient>(http =>
{
    http.BaseAddress = new Uri(builder.Configuration["Worker:InternalBaseUrl"] ?? "http://worker:5101");
    http.Timeout = TimeSpan.FromSeconds(40);
});
builder.Services.AddSingleton<IPasswordHasher<User>, PasswordHasher<User>>();

builder.Services.AddDbContext<DtpDbContext>(o => o.UseDtpMetadataDatabase(metadataCs));
builder.Services.AddHttpClient("probe", c => c.Timeout = TimeSpan.FromSeconds(2));

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(o =>
    {
        o.MapInboundClaims = false;
        o.TokenValidationParameters = tokenService.CreateValidationParameters();
        o.Events = new JwtBearerEvents
        {
            // SignalR WebSocket 不能带 Authorization 头，按标准约定从查询串取 access_token（仅 /hubs）
            OnMessageReceived = ctx =>
            {
                var accessToken = ctx.Request.Query["access_token"];
                if (!string.IsNullOrEmpty(accessToken) && ctx.HttpContext.Request.Path.StartsWithSegments("/hubs"))
                {
                    ctx.Token = accessToken;
                }
                return Task.CompletedTask;
            },
            OnChallenge = async ctx =>
            {
                ctx.HandleResponse();
                if (!ctx.Response.HasStarted)
                {
                    await ApiResults.WriteErrorAsync(ctx.HttpContext, StatusCodes.Status401Unauthorized, "unauthorized", "请先登录或登录已过期");
                }
            },
            OnForbidden = async ctx =>
            {
                if (!ctx.Response.HasStarted)
                {
                    await ApiResults.WriteErrorAsync(ctx.HttpContext, StatusCodes.Status403Forbidden, "forbidden", "没有权限访问该资源");
                }
            },
        };
    });

builder.Services.AddAuthorizationBuilder()
    .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build())
    .AddPolicy("Admin", p => p.RequireAuthenticatedUser().RequireClaim(TokenService.AdminClaim, "true"));

builder.Services.AddSignalR();

var app = builder.Build();

// 07 §2.3：`dotnet Dtp.Api.dll migrate` 执行迁移与种子后退出
if (args.Contains("migrate"))
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<DtpDbContext>();
    var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher<User>>();
    var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();
    await db.Database.MigrateAsync();
    await UpdateSchemaVersionAsync(db, "m1");
    await DatabaseSeeder.SeedAsync(db, app.Configuration, hasher, logger);
    Console.WriteLine("migrations applied");
    return;
}

// 08 M8：`dotnet Dtp.Api.dll import-builtin-tasks <目录>` 导入仓库 tasks/ 下的内置任务包后退出
if (args.Contains("import-builtin-tasks"))
{
    var dirIndex = Array.IndexOf(args, "import-builtin-tasks");
    var tasksRoot = dirIndex + 1 < args.Length ? args[dirIndex + 1] : "/tasks";
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<DtpDbContext>();
    var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher<User>>();
    var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();
    var whitelist = scope.ServiceProvider.GetRequiredService<ImageWhitelist>();
    var storage = scope.ServiceProvider.GetRequiredService<PackageStorage>();
    await db.Database.MigrateAsync();
    await DatabaseSeeder.SeedAsync(db, app.Configuration, hasher, logger);
    var summary = await BuiltinPackageImporter.ImportAsync(db, whitelist, storage, tasksRoot, logger, CancellationToken.None);
    Console.WriteLine($"builtin import: imported={summary.Imported} updated={summary.Updated} skipped={summary.Skipped} errors={summary.Errors.Count}");
    foreach (var error in summary.Errors) Console.Error.WriteLine(error);
    if (summary.Errors.Count > 0) Environment.ExitCode = 1;
    return;
}

await TryMigrateAndSeedAsync(app);

// P1 错误文案统一：请求体解析失败与无响应体的 4xx/5xx 统一返回 { errorCode, message }
app.Use(async (ctx, next) =>
{
    try
    {
        await next();
    }
    catch (BadHttpRequestException)
    {
        if (!ctx.Response.HasStarted)
        {
            await ApiResults.WriteErrorAsync(ctx, StatusCodes.Status400BadRequest, "invalid_request", "请求体格式不正确或为空");
        }
    }
});
app.UseStatusCodePages(async statusCtx =>
{
    var ctx = statusCtx.HttpContext;
    if (ctx.Response.HasStarted || ctx.Response.ContentLength is not null || ctx.Response.ContentType is not null)
    {
        return;
    }
    var code = ctx.Response.StatusCode;
    var (errorCode, message) = code switch
    {
        StatusCodes.Status400BadRequest => ("invalid_request", "请求参数不正确"),
        StatusCodes.Status401Unauthorized => ("unauthorized", "请先登录或登录已过期"),
        StatusCodes.Status403Forbidden => ("forbidden", "没有权限访问该资源"),
        StatusCodes.Status404NotFound => ("not_found", "接口或资源不存在"),
        StatusCodes.Status405MethodNotAllowed => ("method_not_allowed", "不支持的请求方法"),
        StatusCodes.Status413PayloadTooLarge => ("payload_too_large", "请求体过大"),
        StatusCodes.Status415UnsupportedMediaType => ("unsupported_media_type", "不支持的请求内容类型"),
        StatusCodes.Status429TooManyRequests => ("rate_limited", "请求过于频繁，请稍后再试"),
        >= 500 => ("internal_error", "服务器内部错误，请稍后重试"),
        _ => ("request_failed", "请求失败"),
    };
    await ApiResults.WriteErrorAsync(ctx, code, errorCode, message);
});
app.UseAuthentication();
app.UseMiddleware<CurrentUserMiddleware>();
app.UseMiddleware<AbuseRateLimitMiddleware>();
app.UseAuthorization();

app.MapGet("/healthz", async (DtpDbContext db, ObjectStorageClient objectStore, IHttpClientFactory httpFactory, HttpContext httpContext) =>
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

    if (objectStore.Enabled)
    {
        try
        {
            var bucketOk = await objectStore.HeadBucketAsync(httpContext.RequestAborted);
            entries.Add(bucketOk
                ? new("minio", HealthEntry.Healthy, $"bucket {objectStore.Bucket} ok")
                : new("minio", HealthEntry.Unhealthy, $"bucket {objectStore.Bucket} 不存在或不可访问"));
        }
        catch (Exception ex)
        {
            entries.Add(new("minio", HealthEntry.Unhealthy, ex.GetBaseException().Message));
        }
    }
    else
    {
        try
        {
            var dataDir = builder.Configuration["Storage:DataDir"] ?? "/data/dtp";
            Directory.CreateDirectory(dataDir);
            entries.Add(new("storage", HealthEntry.Healthy, "本地文件存储"));
        }
        catch (Exception ex)
        {
            entries.Add(new("storage", HealthEntry.Unhealthy, ex.GetBaseException().Message));
        }
    }

    var json = HealthReport.ToJson("api", entries, DateTimeOffset.UtcNow);
    var code = HealthReport.AggregateStatus(entries) == HealthEntry.Unhealthy ? 503 : 200;
    return Results.Content(json, "application/json", Encoding.UTF8, code);
}).AllowAnonymous();

app.MapGet("/api/v1/info", () => Results.Json(new
{
    product = AppInfo.ProductName,
    service = "api",
    version = AppInfo.Version,
})).AllowAnonymous();

app.MapGet("/api/v1/schema", async (DtpDbContext db) =>
{
    var version = await db.SchemaMeta
        .Where(m => m.Key == "schema_version")
        .Select(m => m.Value)
        .FirstOrDefaultAsync();
    return Results.Json(new { schemaVersion = version ?? "unknown" });
}).AllowAnonymous();

app.MapAuthEndpoints();
app.MapCatalogEndpoints();
app.MapAdminEndpoints();
app.MapAdminOpsEndpoints();
app.MapMetricsEndpoints();
app.MapPublishingQueryEndpoints();
app.MapAttemptEndpoints();
app.MapAttemptTopologyEndpoints();
app.MapAttemptProgressEndpoints();
app.MapFeatureEndpoints();
app.MapErEndpoints();
app.MapPackageEndpoints();
app.MapInternalEndpoints();
app.MapInternalProgressEndpoints();
app.MapHub<AttemptsHub>("/hubs/attempts");

app.Run();

static async Task EnsureBucketWithRetryAsync(ObjectStorageClient objectStore, Microsoft.Extensions.Logging.ILogger log)
{
    for (var attempt = 1; attempt <= 5; attempt++)
    {
        try
        {
            await objectStore.EnsureBucketAsync(CancellationToken.None);
            log.LogInformation("object storage bucket {Bucket} ready", objectStore.Bucket);
            return;
        }
        catch (Exception ex)
        {
            log.LogWarning("ensure bucket {Bucket} attempt {Attempt} failed: {Message}", objectStore.Bucket, attempt, ex.GetBaseException().Message);
            await Task.Delay(TimeSpan.FromSeconds(2));
        }
    }
    log.LogError("object storage bucket {Bucket} could not be ensured; uploads will fail until storage is reachable", objectStore.Bucket);
}

static async Task UpdateSchemaVersionAsync(DtpDbContext db, string version)
{
    await db.Database.ExecuteSqlRawAsync("""
        INSERT INTO schema_meta (key, value, updated_at)
        VALUES ('schema_version', {0}, now())
        ON CONFLICT (key) DO UPDATE SET value = EXCLUDED.value, updated_at = now();
        """, version);
}

static async Task TryMigrateAndSeedAsync(WebApplication app)
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<DtpDbContext>();
    var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher<User>>();
    var log = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("Startup");
    for (var attempt = 1; attempt <= 5; attempt++)
    {
        try
        {
            await db.Database.MigrateAsync();
            await UpdateSchemaVersionAsync(db, "m1");
            await DatabaseSeeder.SeedAsync(db, app.Configuration, hasher, log);
            var objectStore = scope.ServiceProvider.GetRequiredService<ObjectStorageClient>();
            if (objectStore.Enabled)
            {
                await EnsureBucketWithRetryAsync(objectStore, log);
            }
            log.LogInformation("metadata database migrated and seeded");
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

static Dtp.Shared.Storage.ObjectStorageClient BuildObjectStore(IConfiguration config) =>
    new(new Dtp.Shared.Storage.ObjectStorageSettings(
        Endpoint: config["FileStore:Endpoint"] ?? "http://localhost:9000",
        UseS3: bool.TryParse(config["FileStore:UseS3"], out var useS3) && useS3,
        Bucket: config["FileStore:Bucket"] ?? "dtp",
        AccessKey: config["FileStore:AccessKey"] ?? "",
        SecretKey: config["FileStore:SecretKey"] ?? "",
        Region: config["FileStore:Region"] ?? "us-east-1"));


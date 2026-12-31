using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Dtp.Api.Auth;
using Dtp.Api.Data.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Dtp.Api.Data;

/// <summary>启动时的幂等种子（场景、故障目录、占位实验与案例、内置作者、可选管理员引导）。</summary>
public static class DatabaseSeeder
{
    public const string BuiltinAuthorUsername = "dtp_builtin";
    private const string BuiltinVersion = "1.0.0";

    public static async Task SeedAsync(DtpDbContext db, IConfiguration config, IPasswordHasher<User> hasher, ILogger logger)
    {
        var now = DateTimeOffset.UtcNow;

        // 1) 七个场景：按 slug upsert
        var existingScenarios = await db.Scenarios.ToDictionaryAsync(s => s.Slug);
        foreach (var seed in SeedData.Scenarios)
        {
            if (!existingScenarios.TryGetValue(seed.Slug, out var row))
            {
                db.Scenarios.Add(new Scenario
                {
                    Slug = seed.Slug,
                    Name = seed.Name,
                    Description = seed.Description,
                    Seq = seed.Seq,
                    Icon = seed.Icon,
                });
            }
            else if (row.Name != seed.Name || row.Description != seed.Description || row.Seq != seed.Seq || row.Icon != seed.Icon)
            {
                row.Name = seed.Name;
                row.Description = seed.Description;
                row.Seq = seed.Seq;
                row.Icon = seed.Icon;
            }
        }
        await db.SaveChangesAsync();

        // 2) 故障目录最小集
        var existingFaults = await db.FaultCatalog.Select(f => f.FaultId).ToListAsync();
        var faultSet = existingFaults.ToHashSet();
        foreach (var f in SeedData.Faults.Where(f => !faultSet.Contains(f.FaultId)))
        {
            db.FaultCatalog.Add(new FaultCatalogEntry
            {
                FaultId = f.FaultId,
                CatalogVersion = 1,
                Name = f.Name,
                Category = f.Category,
                Executor = f.Executor,
                RequiresFile = f.RequiresFile,
                AllowedTopologies = f.AllowedTopologies,
                ParamsSchema = JsonDocument.Parse(f.ParamsSchemaJson),
                DefaultTimeoutSeconds = f.DefaultTimeoutSeconds,
                CreatedAt = now,
            });
        }
        await db.SaveChangesAsync();

        // 3) 内置作者（不可登录）与可选管理员引导
        var author = await EnsureBuiltinAuthorAsync(db, hasher, now);
        await EnsureBootstrapAdminAsync(db, config, hasher, logger, now);
        await EnsureQuickLoginTestUsersAsync(db, config, hasher, logger, now);

        // 4) 22 个占位实验（version 1.0.0，state=published）
        var scenarioBySlug = await db.Scenarios.ToDictionaryAsync(s => s.Slug, s => s.Id);
        var existingTasks = await db.Tasks.ToDictionaryAsync(t => t.Slug);
        foreach (var seed in SeedData.Tasks)
        {
            if (existingTasks.ContainsKey(seed.Slug))
            {
                continue; // M3 起真实任务包导入负责更新版本，不在这里覆盖
            }

            var task = new TrainingTask
            {
                Slug = seed.Slug,
                ScenarioId = scenarioBySlug[seed.ScenarioSlug],
                AuthorUserId = author.Id,
                Seq = SeedData.Tasks.Where(t => t.ScenarioSlug == seed.ScenarioSlug).ToList().FindIndex(t => t.Slug == seed.Slug) + 1,
                CreatedAt = now,
                UpdatedAt = now,
            };
            var manifest = BuildSeedManifest(seed);
            var version = new TaskVersion
            {
                Task = task,
                Version = BuiltinVersion,
                State = TaskState.Published,
                SchemaVersion = 1,
                ContentHash = Sha256Hex($"builtin-seed:{seed.Slug}:{BuiltinVersion}"),
                PackageObjectKey = $"task-packages/{seed.Slug}/{BuiltinVersion}/package.zip",
                Title = seed.Title,
                Summary = seed.Summary,
                Difficulty = seed.Difficulty,
                EstimatedMinutes = seed.EstimatedMinutes,
                DbEngine = seed.DbEngine,
                Topology = seed.Topology,
                Tags = seed.Tags,
                KnowledgePoints = [],
                Manifest = JsonDocument.Parse(manifest),
                CheckpointCount = 0,
                TrialSeed = 0,
                TrialResult = JsonDocument.Parse("""{"completion":100,"failedCheckpointIds":[],"finishedAt":"2026-01-01T00:00:00Z"}"""),
                TrialPassedAt = now,
                PublishedBy = author.Id,
                PublishedAt = now,
            };
            db.Tasks.Add(task);
            db.TaskVersions.Add(version);
            await db.SaveChangesAsync();
            task.ActiveVersionId = version.Id;
            task.UpdatedAt = now;
            await db.SaveChangesAsync();
            existingTasks[seed.Slug] = task;
        }

        // 5) 故障案例入口
        var existingCases = await db.Cases.ToDictionaryAsync(c => c.Slug);
        var taskBySlug = await db.Tasks.ToDictionaryAsync(t => t.Slug, t => t.Id);
        foreach (var c in SeedData.Cases)
        {
            if (existingCases.ContainsKey(c.Slug))
            {
                continue;
            }
            if (!taskBySlug.TryGetValue(c.TaskSlug, out var taskId))
            {
                continue;
            }
            db.Cases.Add(new FaultCase
            {
                Slug = c.Slug,
                Title = c.Title,
                Symptom = c.Symptom,
                FaultId = c.FaultId,
                TaskId = taskId,
                Seq = c.Seq,
                Published = true,
                CreatedAt = now,
            });
        }
        await db.SaveChangesAsync();
    }

    private static async Task<User> EnsureBuiltinAuthorAsync(DtpDbContext db, IPasswordHasher<User> hasher, DateTimeOffset now)
    {
        var author = await db.Users.FirstOrDefaultAsync(u => u.Username == BuiltinAuthorUsername);
        if (author is not null)
        {
            return author;
        }
        author = new User
        {
            Username = BuiltinAuthorUsername,
            DisplayName = "内置实验",
            IsAdmin = false,
            Interests = [],
            CreatedAt = now,
            UpdatedAt = now,
        };
        // 随机口令且不保存明文，账号不可登录
        author.PasswordHash = hasher.HashPassword(author, Convert.ToHexString(RandomNumberGenerator.GetBytes(32)));
        db.Users.Add(author);
        await db.SaveChangesAsync();
        return author;
    }

    private static async Task EnsureBootstrapAdminAsync(
        DtpDbContext db, IConfiguration config, IPasswordHasher<User> hasher, ILogger logger, DateTimeOffset now)
    {
        var username = config["BootstrapAdmin:Username"];
        var password = config["BootstrapAdmin:Password"];
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password))
        {
            return;
        }
        if (!AuthRules.IsValidUsername(username) || !AuthRules.IsValidPassword(password))
        {
            logger.LogWarning("BootstrapAdmin 配置不合法（用户名 3–32 位字母数字下划线，密码至少 8 位），已跳过");
            return;
        }
        if (await db.Users.AnyAsync(u => u.Username.ToLower() == username.ToLower()))
        {
            return; // 已存在则不覆盖密码
        }
        var admin = new User
        {
            Username = username.Trim(),
            DisplayName = username.Trim(),
            IsAdmin = true,
            Interests = [],
            CreatedAt = now,
            UpdatedAt = now,
        };
        admin.PasswordHash = hasher.HashPassword(admin, password);
        db.Users.Add(admin);
        await db.SaveChangesAsync();
        logger.LogInformation("已按 BootstrapAdmin 配置创建管理员账号 {Username}", admin.Username);
    }

    /// <summary>开发/测试快捷登录：开启时确保各测试账号存在（默认 demo/teacher/student1/student2，口令 Demo12345，均可在 .env 配置）。</summary>
    private static async Task EnsureQuickLoginTestUsersAsync(
        DtpDbContext db, IConfiguration config, IPasswordHasher<User> hasher, ILogger logger, DateTimeOffset now)
    {
        if (!bool.TryParse(config["QuickLogin:Enabled"], out var enabled) || !enabled)
        {
            return;
        }
        var password = config["QuickLogin:DemoPassword"] ?? "Demo12345";
        if (!AuthRules.IsValidPassword(password))
        {
            logger.LogWarning("QuickLogin 测试账号口令配置不合法，已跳过创建");
            return;
        }
        var usernames = AuthRules.ParseQuickLoginTestUsernames(
            config["QuickLogin:TestUsernames"],
            (config["QuickLogin:DemoUsername"] ?? "demo").Trim());
        foreach (var username in usernames)
        {
            if (await db.Users.AnyAsync(u => u.Username.ToLower() == username.ToLower()))
            {
                continue; // 已存在则不覆盖密码
            }
            var user = new User
            {
                Username = username,
                DisplayName = AuthRules.QuickLoginDisplayName(username),
                IsAdmin = false,
                Interests = [],
                CreatedAt = now,
                UpdatedAt = now,
            };
            user.PasswordHash = hasher.HashPassword(user, password);
            db.Users.Add(user);
            await db.SaveChangesAsync();
            logger.LogInformation("已创建快捷登录测试账号 {Username}", user.Username);
        }
    }

    private static string BuildSeedManifest(SeedData.TaskSeed seed)
    {
        var image = seed.DbEngine switch
        {
            "mysql" => "mysql:8.4",
            "postgresql" => "postgres:16",
            _ => "",
        };
        var manifest = new
        {
            schemaVersion = 1,
            id = seed.Slug,
            version = BuiltinVersion,
            title = seed.Title,
            summary = seed.Summary,
            tags = seed.Tags,
            difficulty = seed.Difficulty,
            estimatedMinutes = seed.EstimatedMinutes,
            db = new { engine = seed.DbEngine, image },
            topology = seed.Topology,
            knowledgePoints = Array.Empty<string>(),
            checkpoints = Array.Empty<object>(),
        };
        return JsonSerializer.Serialize(manifest);
    }

    private static string Sha256Hex(string text) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
}

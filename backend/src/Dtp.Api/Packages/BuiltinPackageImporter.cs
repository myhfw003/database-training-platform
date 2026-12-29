using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Dtp.Api.Attempts;
using Dtp.Api.Data;
using Dtp.Api.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace Dtp.Api.Packages;

/// <summary>
/// 内置任务包导入（04 §2.2、08 M8）：仓库 tasks/{id}/{version}/ 打包后走与上传相同的静态校验，
/// 以内置作者入库并标记为已发布（试点门禁由仓库测试 BuiltinPackagesTests 与上线前实测保证）。
/// </summary>
public static class BuiltinPackageImporter
{
    public sealed record ImportSummary(int Imported, int Updated, int Skipped, List<string> Errors);

    public static async Task<ImportSummary> ImportAsync(
        DtpDbContext db, ImageWhitelist whitelist, PackageStorage storage, string tasksRoot, ILogger logger, CancellationToken ct)
    {
        var imported = 0;
        var updated = 0;
        var skipped = 0;
        var errors = new List<string>();

        if (!Directory.Exists(tasksRoot))
        {
            errors.Add($"tasks 目录不存在：{tasksRoot}");
            return new ImportSummary(0, 0, 0, errors);
        }

        var author = await db.Users.FirstOrDefaultAsync(u => u.Username == DatabaseSeeder.BuiltinAuthorUsername, ct);
        if (author is null)
        {
            errors.Add($"缺少内置作者 {DatabaseSeeder.BuiltinAuthorUsername}，请先执行 migrate 种子");
            return new ImportSummary(0, 0, 0, errors);
        }
        var scenarioIds = await db.Scenarios.AsNoTracking().ToDictionaryAsync(s => s.Slug, s => s.Id, ct);
        var now = DateTimeOffset.UtcNow;

        foreach (var taskDir in Directory.GetDirectories(tasksRoot).OrderBy(x => x, StringComparer.Ordinal))
        {
            var slug = Path.GetFileName(taskDir);
            foreach (var verDir in Directory.GetDirectories(taskDir).OrderBy(x => x, StringComparer.Ordinal))
            {
                var version = Path.GetFileName(verDir);
                var zip = ZipDirectory(verDir, slug);
                var validation = PackageValidator.Validate(zip, whitelist);
                if (!validation.Ok)
                {
                    errors.Add($"{slug}@{version}: {string.Join("; ", validation.Errors)}");
                    logger.LogWarning("builtin package {Slug}@{Version} failed validation: {Errors}", slug, version, string.Join("; ", validation.Errors));
                    continue;
                }

                var task = await db.Tasks.FirstOrDefaultAsync(t => t.Slug == slug, ct);
                if (task is null)
                {
                    var scenarioSlug = SeedData.Tasks.FirstOrDefault(x => x.Slug == slug)?.ScenarioSlug;
                    if (scenarioSlug is null || !scenarioIds.TryGetValue(scenarioSlug, out var scenarioId))
                    {
                        errors.Add($"{slug}@{version}: 找不到任务记录且无法从 SeedData 推断场景，请先补充内置任务清单");
                        continue;
                    }
                    var maxSeq = await db.Tasks.Where(t => t.ScenarioId == scenarioId).MaxAsync(t => (int?)t.Seq, ct) ?? 0;
                    task = new TrainingTask
                    {
                        Slug = slug,
                        ScenarioId = scenarioId,
                        AuthorUserId = author.Id,
                        Seq = maxSeq + 1,
                        CreatedAt = now,
                        UpdatedAt = now,
                    };
                    db.Tasks.Add(task);
                    await db.SaveChangesAsync(ct);
                }

                var contentHash = PackageValidator.Sha256Hex(zip);
                var existing = await db.TaskVersions.FirstOrDefaultAsync(v => v.TaskId == task.Id && v.Version == version, ct);
                // 迁移种子创建的占位版本（packageObjectKey 以 task-packages/ 开头）与历史内置导入版本允许原地更新；
                // 用户上传并发布的版本保持不可变。
                var isPlaceholder = existing is not null && existing.PackageObjectKey.StartsWith("task-packages/", StringComparison.Ordinal);
                var isBuiltinManaged = existing?.TrialResult is { } tr
                    && tr.RootElement.ValueKind == JsonValueKind.Object
                    && tr.RootElement.TryGetProperty("source", out var src)
                    && src.GetString() == "builtin_import";
                var mutable = isPlaceholder || isBuiltinManaged;
                if (existing is not null && existing.ContentHash == contentHash
                    && existing.State is TaskState.Published or TaskState.Deprecated)
                {
                    if (existing.State == TaskState.Published && task.ActiveVersionId != existing.Id)
                    {
                        task.ActiveVersionId = existing.Id;
                        task.UpdatedAt = now;
                        await db.SaveChangesAsync(ct);
                    }
                    skipped++;
                    continue;
                }
                if (existing is not null && !mutable && existing.State is TaskState.Published or TaskState.Deprecated)
                {
                    errors.Add($"{slug}@{version}: 已发布版本内容不可变，已跳过（如需更新请提升版本号）");
                    continue;
                }

                var manifest = validation.Manifest!;
                var entity = existing ?? new TaskVersion
                {
                    TaskId = task.Id,
                    Version = version,
                    SchemaVersion = 1,
                };
                entity.State = TaskState.Published;
                entity.ContentHash = contentHash;
                entity.PackageObjectKey = $"{slug}/{version}/package.zip";
                entity.Title = manifest["title"]?.ToString() ?? slug;
                entity.Summary = manifest["summary"]?.ToString() ?? "";
                entity.Difficulty = (short)ToInt(manifest["difficulty"], 1);
                entity.EstimatedMinutes = ToInt(manifest["estimatedMinutes"], 30);
                entity.DbEngine = (manifest["db"] as JsonObject)?["engine"]?.ToString() ?? "";
                entity.Topology = manifest["topology"]?.ToString() ?? "";
                entity.Tags = (manifest["tags"] as JsonArray)?.Select(x => x?.ToString() ?? "").Where(x => x.Length > 0).ToArray() ?? [];
                entity.KnowledgePoints = (manifest["knowledgePoints"] as JsonArray)?.Select(x => x?.ToString() ?? "").Where(x => x.Length > 0).ToArray() ?? [];
                entity.Manifest = JsonDocument.Parse(validation.ManifestJson!);
                entity.CheckpointCount = (manifest["checkpoints"] as JsonArray)?.Count ?? 0;
                entity.TrialSeed = 0;
                entity.TrialPassedAt = now;
                entity.TrialResult = JsonDocument.Parse(JsonSerializer.Serialize(new { source = "builtin_import", taskSlug = slug, version, contentHash }));
                entity.PublishedBy = author.Id;
                entity.PublishedAt = now;
                if (existing is null) db.TaskVersions.Add(entity);
                await db.SaveChangesAsync(ct);
                await storage.SaveAsync(slug, version, zip, ct);
                task.ActiveVersionId = entity.Id;
                task.UpdatedAt = now;
                await db.SaveChangesAsync(ct);
                if (existing is null) imported++; else updated++;
                logger.LogInformation("builtin package imported {Slug}@{Version}", slug, version);
            }
        }
        return new ImportSummary(imported, updated, skipped, errors);
    }

    private static int ToInt(JsonNode? node, int fallback)
    {
        if (node is not JsonValue v) return fallback;
        var text = v.ToJsonString();
        if (int.TryParse(text, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var i)) return i;
        if (double.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d)) return (int)d;
        return fallback;
    }

    private static byte[] ZipDirectory(string dir, string prefix)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var file in Directory.GetFiles(dir, "*", SearchOption.AllDirectories).OrderBy(x => x, StringComparer.Ordinal))
            {
                var rel = Path.GetRelativePath(dir, file).Replace('\\', '/');
                // 与上传格式一致：task.yaml 与 files/ 位于 zip 根目录；固定时间戳保证 content_hash 可复现
                var entry = zip.CreateEntry(rel);
                entry.LastWriteTime = new DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.Zero);
                using var entryStream = entry.Open();
                using var fs = File.OpenRead(file);
                fs.CopyTo(entryStream);
            }
        }
        return ms.ToArray();
    }
}

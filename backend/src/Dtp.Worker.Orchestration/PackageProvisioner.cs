using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using Dtp.Shared.Tasks;
using Dtp.Worker.Executor;
using Dtp.Worker.Orchestration.Faults;
using Dtp.Worker.Orchestration.Generation;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Dtp.Worker.Orchestration;

/// <summary>
/// 任务包初始化（04 §6.4、§6.5）：解包 files（排除 solution）→ init SQL → seedData 生成器写入并记录真值。
/// 之后才向 API 报告 ready，保证用户拿到环境时数据已就绪。
/// </summary>
public sealed class PackageProvisioner(
    WorkerStore store,
    SandboxDbClient db,
    SandboxRegistry registry,
    FaultInjector faultInjector,
    IOptions<SandboxOptions> sandboxOptions,
    ILogger<PackageProvisioner> logger)
{
    private readonly SandboxOptions _sandbox = sandboxOptions.Value;

    public async Task RunAsync(AttemptProvisionInfo info, CancellationToken ct)
    {
        using var manifestDoc = JsonDocument.Parse(info.ManifestJson);
        var manifest = manifestDoc.RootElement;

        JsonObject? parameters = null;
        try
        {
            parameters = JsonNode.Parse(info.DerivedParamsJson) as JsonObject ?? new JsonObject();
        }
        catch (JsonException)
        {
            parameters = new JsonObject();
        }

        var packageRoot = ExtractPackage(info);
        if (packageRoot is not null)
        {
            await RunInitAsync(info, manifest, parameters, ct);
            await RunSeedAsync(info, manifest, parameters, packageRoot, ct);
        }
        else if (HasAny(manifest, "init") || HasAny(manifest, "seedData") || HasAny(manifest, "injections"))
        {
            throw new InvalidOperationException($"任务包文件缺失：{info.PackageObjectKey}");
        }
        // 05 §1.2：注入在 Ready 之前、seed 之后执行；失败抛异常由编排层置 Failed
        await faultInjector.InjectAsync(info, manifest, parameters, packageRoot, ct);
    }

    private string? ExtractPackage(AttemptProvisionInfo info)
    {
        if (string.IsNullOrWhiteSpace(info.PackageObjectKey)) return null;
        var packagesRoot = Path.GetFullPath(Path.Combine(_sandbox.DataDir, "packages"));
        var zipPath = Path.GetFullPath(Path.Combine(packagesRoot, info.PackageObjectKey.Replace('\\', '/')));
        if (!zipPath.StartsWith(packagesRoot, StringComparison.Ordinal) || !File.Exists(zipPath)) return null;

        var workspace = SandboxPaths.WorkspaceDir(_sandbox.DataDir, info.AttemptId);
        var target = Path.Combine(workspace, ".dtp", "pkg");
        var dtpDir = Path.Combine(workspace, ".dtp");
        if (Directory.Exists(dtpDir)) Directory.Delete(dtpDir, recursive: true);
        Directory.CreateDirectory(target);

        var targetRoot = Path.GetFullPath(target);
        using var archive = ZipFile.OpenRead(zipPath);
        foreach (var entry in archive.Entries)
        {
            var normalized = entry.FullName.Replace('\\', '/');
            if (string.IsNullOrWhiteSpace(normalized) || normalized.EndsWith('/')) continue;
            if (normalized.StartsWith("files/solution/", StringComparison.Ordinal)) continue; // solution 永不进入用户工作区
            // 只解出运行时需要的目录（init/seed/checks）；另外允许 task.yaml 以外文件忽略
            if (!(normalized.StartsWith("files/init/", StringComparison.Ordinal)
                  || normalized.StartsWith("files/seed/", StringComparison.Ordinal)
                  || normalized.StartsWith("files/checks/", StringComparison.Ordinal)
                  || normalized.StartsWith("files/injections/", StringComparison.Ordinal)))
            {
                continue;
            }
            var dest = Path.GetFullPath(Path.Combine(targetRoot, normalized));
            if (!dest.StartsWith(targetRoot + Path.DirectorySeparatorChar, StringComparison.Ordinal)) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            entry.ExtractToFile(dest, overwrite: true);
        }
        return target;
    }

    private async Task RunInitAsync(AttemptProvisionInfo info, JsonElement manifest, JsonObject parameters, CancellationToken ct)
    {
        if (!manifest.TryGetProperty("init", out var init) || init.ValueKind != JsonValueKind.Array) return;
        foreach (var step in init.EnumerateArray())
        {
            var role = step.TryGetProperty("role", out var r) && r.ValueKind == JsonValueKind.String ? r.GetString()! : "primary";
            var timeout = Math.Clamp(step.TryGetProperty("timeoutSeconds", out var t) && t.TryGetInt32(out var tv) ? tv : 60, 1, 600);
            if (!registry.TryGetRole(info.AttemptId, role, out var session))
            {
                throw new InvalidOperationException($"init 步骤引用未知角色：{role}");
            }
            if (!step.TryGetProperty("files", out var files) || files.ValueKind != JsonValueKind.Array) continue;
            foreach (var fileEl in files.EnumerateArray())
            {
                var file = fileEl.GetString();
                if (string.IsNullOrWhiteSpace(file)) continue;
                var path = ResolvePackageFile(info, file);
                if (path is null || !File.Exists(path)) throw new InvalidOperationException($"init 文件不存在：{file}");
                var sql = await File.ReadAllTextAsync(path, ct);
                sql = PlaceholderRenderer.Render(sql, parameters);
                logger.LogInformation("attempt {AttemptId} init {File} ({Length} chars) on {Role}", info.AttemptId, file, sql.Length, role);
                await db.ExecuteAsync(session, sql, TimeSpan.FromSeconds(timeout), ct);
            }
        }
    }

    private async Task RunSeedAsync(AttemptProvisionInfo info, JsonElement manifest, JsonObject parameters, string packageRoot, CancellationToken ct)
    {
        if (!manifest.TryGetProperty("seedData", out var seedData) || seedData.ValueKind != JsonValueKind.Array) return;
        var seed32 = (uint)(info.Seed & 0xFFFFFFFFL);
        foreach (var step in seedData.EnumerateArray())
        {
            var role = step.TryGetProperty("role", out var r) && r.ValueKind == JsonValueKind.String ? r.GetString()! : "primary";
            var timeout = Math.Clamp(step.TryGetProperty("timeoutSeconds", out var t) && t.TryGetInt32(out var tv) ? tv : 120, 1, 1200);
            var file = step.TryGetProperty("file", out var f) && f.ValueKind == JsonValueKind.String ? f.GetString() : null;
            if (string.IsNullOrWhiteSpace(file)) throw new InvalidOperationException("seedData 缺少 file");
            if (!registry.TryGetRole(info.AttemptId, role, out var session))
            {
                throw new InvalidOperationException($"seedData 引用未知角色：{role}");
            }
            var path = ResolvePackageFile(info, file);
            if (path is null || !File.Exists(path)) throw new InvalidOperationException($"seed 文件不存在：{file}");

            var yaml = PlaceholderRenderer.Render(await File.ReadAllTextAsync(path, ct), parameters);
            var root = DataGenerator.ParseYaml(yaml);
            var datasets = root is JsonObject obj && obj["datasets"] is JsonArray arr
                ? arr.ToList()
                : [root];

            foreach (var datasetNode in datasets)
            {
                if (datasetNode is null) continue;
                var generated = DataGenerator.Generate(datasetNode, seed32);
                var mysql = session.Engine == "mysql";
                logger.LogInformation(
                    "attempt {AttemptId} seed dataset {Dataset} rows={Rows} table={Table} engine={Engine}",
                    info.AttemptId, generated.Dataset, generated.Rows.Count, generated.Table, session.Engine);
                foreach (var statement in DataGenerator.BuildWriteStatements(generated, mysql))
                {
                    await db.ExecuteAsync(session, statement, TimeSpan.FromSeconds(timeout), ct);
                }
                await store.MergeTruthAsync(info.AttemptId, generated.Truth.ToJsonString(), ct);
            }
        }
    }

    private string? ResolvePackageFile(AttemptProvisionInfo info, string file)
    {
        var workspace = SandboxPaths.WorkspaceDir(_sandbox.DataDir, info.AttemptId);
        var root = Path.GetFullPath(Path.Combine(workspace, ".dtp", "pkg"));
        var candidate = Path.GetFullPath(Path.Combine(root, file.Replace('\\', '/')));
        return candidate.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal) ? candidate : null;
    }

    private static bool HasAny(JsonElement manifest, string property) =>
        manifest.ValueKind == JsonValueKind.Object
        && manifest.TryGetProperty(property, out var value)
        && value.ValueKind == JsonValueKind.Array
        && value.GetArrayLength() > 0;
}

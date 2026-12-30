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
/// 任务包初始化（04 §6.4、§6.5）：解包 files（排除 solution）→ topologySetup → init SQL → seedData 生成器写入并记录真值 → 故障注入。
/// 之后才向 API 报告 ready，保证用户拿到环境时数据已就绪。
/// </summary>
public sealed class PackageProvisioner(
    WorkerStore store,
    SandboxDbClient db,
    SandboxRegistry registry,
    DockerSandboxClient docker,
    FaultInjector faultInjector,
    Dtp.Shared.Storage.ObjectStorageClient objectStore,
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

        var packageRoot = await ExtractPackageAsync(info, ct);
        // 04 §6.5：topologySetup → init → seedData → injections → Ready
        await RunTopologySetupAsync(info, manifest, parameters, ct);
        if (packageRoot is not null)
        {
            await RunInitAsync(info, manifest, parameters, ct);
            await RunSeedAsync(info, manifest, parameters, packageRoot, ct);
        }
        else if (HasAny(manifest, "init") || HasAny(manifest, "seedData"))
        {
            throw new InvalidOperationException($"任务包文件缺失：{info.PackageObjectKey}");
        }
        // 公测 P1：故障注入前按任务包声明生成逻辑备份（备份恢复类实验需要）
        await RunPreFaultBackupAsync(info, manifest, ct);
        // 05 §1.2：注入在 Ready 之前、seed 之后执行；失败抛异常由编排层置 Failed
        await faultInjector.InjectAsync(info, manifest, parameters, packageRoot, ct);
    }

    /// <summary>
    /// 任务包可选字段 preFaultBackup：{ role, file }，在 seed 之后、故障注入之前把 database 逻辑备份到 /workspace。
    /// 目前支持 mysql（mysqldump）与 postgresql（pg_dump），供备份恢复类实验通过终端恢复。
    /// </summary>
    private async Task RunPreFaultBackupAsync(AttemptProvisionInfo info, JsonElement manifest, CancellationToken ct)
    {
        if (manifest.ValueKind != JsonValueKind.Object
            || !manifest.TryGetProperty("preFaultBackup", out var backup)
            || backup.ValueKind != JsonValueKind.Object)
        {
            return;
        }
        var role = backup.TryGetProperty("role", out var roleEl) && roleEl.ValueKind == JsonValueKind.String
            ? roleEl.GetString() ?? "primary"
            : "primary";
        var file = backup.TryGetProperty("file", out var fileEl) && fileEl.ValueKind == JsonValueKind.String
            ? fileEl.GetString() ?? "/workspace/backup/database.sql"
            : "/workspace/backup/database.sql";
        if (!registry.TryGetRole(info.AttemptId, role, out var session))
        {
            throw new InvalidOperationException($"preFaultBackup 引用未知角色：{role}");
        }
        var dir = file.Contains('/') ? file[..file.LastIndexOf('/')] : "/workspace/backup";
        var dump = session.Engine == "mysql"
            ? $"MYSQL_PWD='{session.RootPassword}' mysqldump -u root --no-tablespaces --skip-comments --skip-triggers '{session.Database}' > '{file}'"
            : $"PGPASSWORD='{session.RootPassword}' pg_dump -h 127.0.0.1 -U postgres -d '{session.Database}' -f '{file}'";
        var command = $"mkdir -p '{dir}' && {dump} && stat -c%s '{file}'";
        var result = await docker.ExecShellAsync(session.ContainerId, ["sh", "-c", command], TimeSpan.FromSeconds(120), ct);
        if (result.TimedOut || result.ExitCode != 0)
        {
            var tail = result.Output.Length > 500 ? result.Output[^500..] : result.Output;
            throw new InvalidOperationException($"preFaultBackup 失败（exit={result.ExitCode}）：{tail}");
        }
        if (!long.TryParse(result.Output.Trim(), out var bytes) || bytes <= 0)
        {
            throw new InvalidOperationException($"preFaultBackup 生成的文件为空：{file}");
        }
        logger.LogInformation("attempt {AttemptId} pre-fault backup written to {File} ({Bytes} bytes)",
            info.AttemptId, file, bytes);
    }

    private async Task<string?> ExtractPackageAsync(AttemptProvisionInfo info, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(info.PackageObjectKey)) return null;
        var packagesRoot = Path.GetFullPath(Path.Combine(_sandbox.DataDir, "packages"));
        var zipPath = Path.GetFullPath(Path.Combine(packagesRoot, info.PackageObjectKey.Replace('\\', '/')));
        if (!zipPath.StartsWith(packagesRoot, StringComparison.Ordinal)) return null;
        if (objectStore.Enabled)
        {
            // 公测 P0：对象存储为权威副本，Worker 本地仅作缓存；同 slug@version 内容更新（内置包重新导入）时必须刷新缓存
            var bytes = await objectStore.GetAsync(info.PackageObjectKey, ct);
            if (bytes is not null)
            {
                var needsWrite = !File.Exists(zipPath)
                    || !(await File.ReadAllBytesAsync(zipPath, ct)).AsSpan().SequenceEqual(bytes);
                if (needsWrite)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(zipPath)!);
                    var tmp = zipPath + ".part";
                    await File.WriteAllBytesAsync(tmp, bytes, ct);
                    File.Move(tmp, zipPath, overwrite: true);
                }
            }
        }
        if (!File.Exists(zipPath)) return null;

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
                  || normalized.StartsWith("files/injections/", StringComparison.Ordinal)
                  || normalized.StartsWith("files/topology/", StringComparison.Ordinal)))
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

    private async Task RunTopologySetupAsync(AttemptProvisionInfo info, JsonElement manifest, JsonObject parameters, CancellationToken ct)
    {
        if (!manifest.TryGetProperty("topologySetup", out var setup) || setup.ValueKind != JsonValueKind.Array) return;
        foreach (var step in setup.EnumerateArray())
        {
            var role = step.TryGetProperty("role", out var r) && r.ValueKind == JsonValueKind.String ? r.GetString()! : "primary";
            var timeout = Math.Clamp(step.TryGetProperty("timeoutSeconds", out var t) && t.TryGetInt32(out var tv) ? tv : 180, 1, 600);
            var scriptRef = step.TryGetProperty("script", out var sc) && sc.ValueKind == JsonValueKind.String ? sc.GetString() : null;
            if (string.IsNullOrWhiteSpace(scriptRef)) throw new InvalidOperationException("topologySetup 步骤缺少 script");
            if (!registry.TryGetRole(info.AttemptId, role, out var session))
            {
                throw new InvalidOperationException($"topologySetup 引用未知角色：{role}");
            }

            string name;
            string script;
            if (scriptRef.StartsWith("builtin:", StringComparison.Ordinal))
            {
                name = scriptRef["builtin:".Length..];
                script = TopologyScripts.Get(name) ?? throw new InvalidOperationException($"未知内置拓扑脚本：{name}");
            }
            else
            {
                var path = ResolvePackageFile(info, scriptRef);
                if (path is null || !File.Exists(path)) throw new InvalidOperationException($"topologySetup 脚本不存在：{scriptRef}");
                script = PlaceholderRenderer.Render(await File.ReadAllTextAsync(path, ct), parameters);
                name = Path.GetFileNameWithoutExtension(scriptRef);
            }

            var args = BuildTopologyArgs(info.AttemptId, role, session);
            logger.LogInformation("attempt {AttemptId} topologySetup {Script} on {Role}", info.AttemptId, name, role);
            await TopologyScripts.RunAsync(docker, _sandbox, info.AttemptId, session, name, script, args, timeout, ct);
        }

        // 拓扑脚本可能启动了此前未运行的从库（pg-reset-standby），确认所有角色可连接
        var sessions = registry.Get(info.AttemptId);
        if (sessions is null) return;
        foreach (var session in sessions.Values)
        {
            var deadline = DateTimeOffset.UtcNow.AddSeconds(60);
            Exception? last = null;
            while (true)
            {
                try
                {
                    await db.ExecuteAsync(session, "SELECT 1", TimeSpan.FromSeconds(3), ct);
                    break;
                }
                catch (SandboxDbException ex)
                {
                    last = ex;
                    if (DateTimeOffset.UtcNow >= deadline) throw new InvalidOperationException($"拓扑角色 {session.Role} 在 60 秒内未就绪：{last.Message}");
                    await Task.Delay(1000, ct);
                }
            }
        }
    }

    private string[] BuildTopologyArgs(long attemptId, string role, SandboxRoleSession session)
    {
        var sessions = registry.Get(attemptId);
        SandboxRoleSession? Peer(string peerRole) =>
            sessions is not null && sessions.TryGetValue(peerRole, out var s) ? s : null;
        return role switch
        {
            "replica" => Peer("master") is { } master ? [master.IpAddress, master.RootPassword] : [session.IpAddress, session.RootPassword],
            "standby" => Peer("primary") is { } primary ? [primary.IpAddress, primary.RootPassword, primary.Port.ToString()] : [session.IpAddress, session.RootPassword, session.Port.ToString()],
            _ => [session.RootPassword],
        };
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

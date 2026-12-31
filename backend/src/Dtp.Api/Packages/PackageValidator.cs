using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Dtp.Api.Attempts;

namespace Dtp.Api.Packages;

public sealed record PackageValidationResult(
    bool Ok,
    List<string> Errors,
    string? TaskSlug,
    string? Version,
    string? ManifestJson,
    JsonObject? Manifest,
    byte[]? ZipBytes);

/// <summary>
/// 实验包上传静态检查（04 §3、§6）：zip 结构、task.yaml 字段、引用完整性、参数声明、校验器类型、镜像白名单。
/// 不含沙箱执行（试运行由 trial-run 完成）。
/// </summary>
public static partial class PackageValidator
{
    public const int MaxZipBytes = 20 * 1024 * 1024;

    private static readonly string[] ValidatorTypes =
    [
        "sqlAssert", "schemaAssert", "erModelAssert", "fileExists", "fileContent", "fileHash",
        "processCheck", "replicationLag", "customCheck",
    ];

    private static readonly string[] KnownTopologies = ["single", "mysql-replication", "pg-replication", "migration"];

    [GeneratedRegex("^[a-z][a-z0-9-]{2,48}$")]
    private static partial Regex SlugRegex();

    [GeneratedRegex(@"^\d+\.\d+\.\d+(?:-[0-9A-Za-z.-]+)?$")]
    private static partial Regex SemverRegex();

    [GeneratedRegex(@"\$\{([a-z]+):([^}]+)\}")]
    private static partial Regex PlaceholderRegex();

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };

    public static PackageValidationResult Validate(byte[] zipBytes, ImageWhitelist whitelist)
    {
        var errors = new List<string>();
        if (zipBytes.Length == 0) return Fail(errors, "上传文件为空");
        if (zipBytes.Length > MaxZipBytes) return Fail(errors, $"安装包超过 20 MB 上限（{zipBytes.Length} 字节）");

        Dictionary<string, byte[]> files;
        try
        {
            files = ReadZip(zipBytes, errors);
        }
        catch (InvalidDataException ex)
        {
            return Fail(errors, $"不是有效的 zip 文件：{ex.Message}");
        }
        if (errors.Count > 0) return Failed(errors);

        // 定位 task.yaml：根目录或单一顶层目录
        string? rootPrefix = null;
        string? manifestPath = null;
        if (files.ContainsKey("task.yaml"))
        {
            rootPrefix = "";
            manifestPath = "task.yaml";
        }
        else
        {
            var candidates = files.Keys.Where(k => k.EndsWith("/task.yaml", StringComparison.Ordinal) && k.Count(c => c == '/') == 1).ToList();
            if (candidates.Count == 1)
            {
                manifestPath = candidates[0];
                rootPrefix = manifestPath[..^"task.yaml".Length];
            }
        }
        if (manifestPath is null || rootPrefix is null)
        {
            return Fail(errors, "zip 内未找到 task.yaml（需位于根目录或单一顶层目录）");
        }

        var packageFiles = files
            .Where(kv => kv.Key.StartsWith(rootPrefix, StringComparison.Ordinal) && kv.Key != manifestPath)
            .ToDictionary(kv => kv.Key[rootPrefix.Length..], kv => kv.Value);

        string yamlText;
        try
        {
            yamlText = System.Text.Encoding.UTF8.GetString(files[manifestPath]);
        }
        catch (Exception ex)
        {
            return Fail(errors, $"task.yaml 读取失败：{ex.Message}");
        }

        JsonObject? manifest;
        try
        {
            manifest = YamlToJson(yamlText) as JsonObject;
        }
        catch (Exception ex)
        {
            return Fail(errors, $"task.yaml 不是合法 YAML：{ex.Message}");
        }
        if (manifest is null)
        {
            return Fail(errors, "task.yaml 顶层必须是映射（对象）");
        }

        // 基本字段
        var schemaVersion = IntOf(manifest["schemaVersion"]);
        if (schemaVersion != 1) errors.Add("schemaVersion 必须为 1");

        var slug = StrOf(manifest["id"]);
        if (string.IsNullOrWhiteSpace(slug) || !SlugRegex().IsMatch(slug))
        {
            errors.Add("id 需为 3–49 位小写字母、数字或连字符，且以字母开头");
        }
        var version = StrOf(manifest["version"]);
        if (string.IsNullOrWhiteSpace(version) || !SemverRegex().IsMatch(version))
        {
            errors.Add("version 需为语义化版本（如 1.0.0）");
        }
        if (string.IsNullOrWhiteSpace(StrOf(manifest["title"])) || StrOf(manifest["title"])!.Length > 100)
        {
            errors.Add("title 必填且不超过 100 字符");
        }
        if (string.IsNullOrWhiteSpace(StrOf(manifest["summary"])) || StrOf(manifest["summary"])!.Length > 500)
        {
            errors.Add("summary 必填且不超过 500 字符");
        }
        var difficulty = IntOf(manifest["difficulty"]);
        if (difficulty is null || difficulty < 1 || difficulty > 5) errors.Add("difficulty 需为 1–5");
        var minutes = IntOf(manifest["estimatedMinutes"]);
        if (minutes is null || minutes < 1 || minutes > 240) errors.Add("estimatedMinutes 需为 1–240");

        // db
        var db = manifest["db"] as JsonObject;
        var engine = StrOf(db?["engine"])?.ToLowerInvariant();
        if (engine is not ("mysql" or "postgresql" or "both"))
        {
            errors.Add("db.engine 需为 mysql / postgresql / both");
        }
        var image = StrOf(db?["image"]);
        if (engine is "mysql" or "postgresql" && string.IsNullOrWhiteSpace(image))
        {
            errors.Add($"db.engine 为 {engine} 时必须声明 db.image");
        }
        else if (!string.IsNullOrWhiteSpace(image) && !whitelist.IsAllowed(image))
        {
            errors.Add($"db.image 不在平台白名单中：{image}");
        }

        // topology
        var topology = StrOf(manifest["topology"]);
        if (topology is null || !KnownTopologies.Contains(topology))
        {
            errors.Add($"topology 需为：{string.Join(" / ", KnownTopologies)}");
        }
        var roles = manifest["roles"] as JsonObject;
        if (topology is "mysql-replication" or "pg-replication")
        {
            var expected = topology == "mysql-replication" ? "mysql" : "postgresql";
            if (engine != expected) errors.Add($"{topology} 拓扑要求 db.engine 为 {expected}");
        }
        else if (topology == "migration")
        {
            if (roles is null)
            {
                errors.Add("migration 拓扑需要在 roles 中声明 source 与 target 的 engine/image");
            }
            else
            {
                var engines = new HashSet<string>(StringComparer.Ordinal);
                foreach (var role in new[] { "source", "target" })
                {
                    var r = roles[role] as JsonObject;
                    var re = StrOf(r?["engine"])?.ToLowerInvariant();
                    var ri = StrOf(r?["image"]);
                    if (re is not ("mysql" or "postgresql"))
                    {
                        errors.Add($"roles.{role}.engine 需为 mysql / postgresql");
                    }
                    else
                    {
                        engines.Add(re);
                    }
                    if (string.IsNullOrWhiteSpace(ri) || !whitelist.IsAllowed(ri))
                    {
                        errors.Add($"roles.{role}.image 不在平台白名单中：{ri}");
                    }
                }
                if (engines.Count == 1) errors.Add("migration 拓扑的 source 与 target 引擎需不同");
            }
        }
        else if (roles is not null)
        {
            foreach (var (roleName, node) in roles)
            {
                if (node is not JsonObject ro) continue;
                var ri = StrOf(ro["image"]);
                if (!string.IsNullOrWhiteSpace(ri) && !whitelist.IsAllowed(ri))
                {
                    errors.Add($"roles.{roleName}.image 不在平台白名单中：{ri}");
                }
            }
        }

        // params
        var paramNames = new HashSet<string>(StringComparer.Ordinal);
        if (manifest["params"] is JsonArray paramArr)
        {
            foreach (var p in paramArr.OfType<JsonObject>())
            {
                var name = StrOf(p["name"]);
                var type = StrOf(p["type"]);
                if (string.IsNullOrWhiteSpace(name) || !Regex.IsMatch(name, "^[A-Za-z_][A-Za-z0-9_]{0,31}$"))
                {
                    errors.Add("params 中的 name 不合法");
                    continue;
                }
                if (!paramNames.Add(name)) errors.Add($"params 名称重复：{name}");
                if (type is not ("int" or "choice" or "string" or "datetime" or "name" or "text" or "bool"))
                {
                    errors.Add($"参数 {name} 的 type 不支持：{type}");
                }
                if (type == "int" && IntOf(p["min"]) > IntOf(p["max"])) errors.Add($"参数 {name} 的 min 大于 max");
                if (type == "choice" && (p["options"] is not JsonArray opts || opts.Count == 0)) errors.Add($"参数 {name} 需要非空 options");
            }
        }
        else if (manifest["params"] is not null)
        {
            errors.Add("params 需为数组");
        }

        // limits
        if (manifest["limits"] is JsonObject limits)
        {
            if (limits["timeoutSeconds"] is not null && (IntOf(limits["timeoutSeconds"]) is not { } ts || ts < 60 || ts > 86400))
            {
                errors.Add("limits.timeoutSeconds 需为 60–86400");
            }
            if (limits["hintPenalty"] is not null && (NumOf(limits["hintPenalty"]) is not { } hp || hp < 0 || hp > 1))
            {
                errors.Add("limits.hintPenalty 需在 0–1 之间");
            }
        }

        // checkpoints
        var checkpoints = manifest["checkpoints"] as JsonArray;
        if (checkpoints is null || checkpoints.Count == 0)
        {
            errors.Add("checkpoints 至少需要 1 个检查点");
        }
        else if (checkpoints.Count > 50)
        {
            errors.Add("checkpoints 最多 50 个");
        }
        else
        {
            var cpIds = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < checkpoints.Count; i++)
            {
                if (checkpoints[i] is not JsonObject cp)
                {
                    errors.Add($"checkpoints[{i}] 不是对象");
                    continue;
                }
                var cpId = StrOf(cp["id"]);
                if (string.IsNullOrWhiteSpace(cpId) || !Regex.IsMatch(cpId, "^[a-z][a-z0-9-]{1,48}$"))
                {
                    errors.Add($"checkpoints[{i}].id 不合法");
                }
                else if (!cpIds.Add(cpId))
                {
                    errors.Add($"checkpoints id 重复：{cpId}");
                }
                if (string.IsNullOrWhiteSpace(StrOf(cp["title"]))) errors.Add($"checkpoint {cpId ?? i.ToString()} 缺少 title");
                if (NumOf(cp["weight"]) is not { } weight || weight <= 0) errors.Add($"checkpoint {cpId ?? i.ToString()} 的 weight 必须大于 0");
                if (cp["validator"] is not JsonObject validator || !ValidatorTypes.Contains(StrOf(validator["type"])))
                {
                    errors.Add($"checkpoint {cpId ?? i.ToString()} 的 validator.type 不受支持");
                }
                else
                {
                    ValidateValidator(validator, cpId ?? i.ToString(), errors);
                }
                ValidateCheckpointGuide(cp, cpId ?? i.ToString(), errors);
            }
        }
        ValidateTaskGuide(manifest, errors);

        // 文件引用与 placeholder 引用
        var referencedFiles = new HashSet<string>(StringComparer.Ordinal);
        var topLevelTexts = new List<string>();
        var validatorTexts = new List<string>();
        CollectStrings(manifest, "", topLevelTexts, validatorTexts);
        foreach (var text in topLevelTexts)
        {
            foreach (Match m in PlaceholderRegex().Matches(text))
            {
                var kind = m.Groups[1].Value;
                var key = m.Groups[2].Value;
                switch (kind)
                {
                    case "param":
                        if (!paramNames.Contains(key)) errors.Add($"引用了未声明的参数：{key}");
                        break;
                    case "file":
                        if (key.Contains("..", StringComparison.Ordinal) || Path.IsPathRooted(key)) errors.Add($"文件引用路径不合法：{key}");
                        else if (!packageFiles.ContainsKey(key.TrimStart('/'))) errors.Add($"引用的文件不存在：{key}");
                        else referencedFiles.Add(key.TrimStart('/'));
                        break;
                    case "truth":
                        errors.Add($"${{truth:{key}}} 只允许出现在校验器期望值中");
                        break;
                    default:
                        errors.Add($"未知占位符类型：{kind}");
                        break;
                }
            }
        }
        foreach (var text in validatorTexts)
        {
            foreach (Match m in PlaceholderRegex().Matches(text))
            {
                var kind = m.Groups[1].Value;
                var key = m.Groups[2].Value;
                if (kind == "param" && !paramNames.Contains(key)) errors.Add($"校验器引用了未声明的参数：{key}");
                else if (kind == "file")
                {
                    if (key.Contains("..", StringComparison.Ordinal) || Path.IsPathRooted(key)) errors.Add($"文件引用路径不合法：{key}");
                    else if (!packageFiles.ContainsKey(key.TrimStart('/'))) errors.Add($"校验器引用的文件不存在：{key}");
                }
                else if (kind is not ("truth" or "param" or "file"))
                {
                    errors.Add($"未知占位符类型：{kind}");
                }
            }
        }

        // init / seedData / topologySetup / injections 引用文件存在性
        foreach (var section in new[] { "init", "seedData", "topologySetup" })
        {
            if (manifest[section] is not JsonArray steps) continue;
            foreach (var step in steps.OfType<JsonObject>())
            {
                if (step["files"] is JsonArray fs)
                {
                    foreach (var f in fs.Select(StrOf).Where(x => !string.IsNullOrWhiteSpace(x)))
                    {
                        if (!packageFiles.ContainsKey(f!) && !f!.Contains("${", StringComparison.Ordinal)) errors.Add($"{section} 引用的文件不存在：{f}");
                    }
                }
                var single = StrOf(step["file"]);
                if (!string.IsNullOrWhiteSpace(single) && !single.Contains("${", StringComparison.Ordinal) && !packageFiles.ContainsKey(single))
                {
                    errors.Add($"{section} 引用的文件不存在：{single}");
                }
            }
        }
        if (manifest["topologySetup"] is not null && manifest["topologySetup"] is not JsonArray)
        {
            errors.Add("topologySetup 需为数组");
        }
        else if (manifest["topologySetup"] is JsonArray topoSetup)
        {
            var topoRoles = topology switch
            {
                "single" => new[] { "primary" },
                "mysql-replication" => ["master", "replica"],
                "pg-replication" => ["primary", "standby"],
                "migration" => ["source", "target"],
                _ => [],
            };
            foreach (var step in topoSetup.OfType<JsonObject>())
            {
                var role = StrOf(step["role"]) ?? "primary";
                if (!topoRoles.Contains(role)) errors.Add($"topologySetup 引用了拓扑 {topology} 中不存在的角色：{role}");
                var script = StrOf(step["script"]);
                if (string.IsNullOrWhiteSpace(script))
                {
                    errors.Add("topologySetup 步骤缺少 script");
                }
                else if (script.StartsWith("builtin:", StringComparison.Ordinal))
                {
                    var builtin = script["builtin:".Length..];
                    if (!Dtp.Shared.Tasks.TopologyContract.BuiltinScripts.Contains(builtin))
                    {
                        errors.Add($"未知内置拓扑脚本：{builtin}");
                    }
                }
                else if (!script.Contains("${", StringComparison.Ordinal) && !packageFiles.ContainsKey(script))
                {
                    errors.Add($"topologySetup 引用的文件不存在：{script}");
                }
            }
        }
        if (manifest["injections"] is JsonArray injections)
        {
            foreach (var inj in injections.OfType<JsonObject>())
            {
                var faultId = StrOf(inj["faultId"]);
                if (string.IsNullOrWhiteSpace(faultId)) errors.Add("injections 条目缺少 faultId");
                var at = StrOf(inj["at"]);
                if (at is not null && at != "prep") errors.Add($"injections 的 at 只支持 prep（当前：{at}）");
                var file = StrOf(inj["file"]);
                if (!string.IsNullOrWhiteSpace(file) && !packageFiles.ContainsKey(file)) errors.Add($"injections 引用的文件不存在：{file}");
            }
        }

        if (errors.Count > 0) return Failed(errors);

        return new PackageValidationResult(
            true, errors, slug, version, manifest.ToJsonString(JsonOptions), manifest, zipBytes);
    }

    private static void ValidateValidator(JsonObject validator, string cpId, List<string> errors)
    {
        var type = StrOf(validator["type"]);
        switch (type)
        {
            case "sqlAssert":
                if (string.IsNullOrWhiteSpace(StrOf(validator["query"]))) errors.Add($"checkpoint {cpId} 的 sqlAssert 缺少 query");
                if (validator["expect"] is not JsonObject) errors.Add($"checkpoint {cpId} 的 sqlAssert 缺少 expect");
                break;
            case "schemaAssert":
                if (string.IsNullOrWhiteSpace(StrOf(validator["object"]))) errors.Add($"checkpoint {cpId} 的 schemaAssert 缺少 object");
                if (validator["expect"] is not JsonObject) errors.Add($"checkpoint {cpId} 的 schemaAssert 缺少 expect");
                break;
            case "erModelAssert":
                if (validator["expectModel"] is null && validator["path"] is null) errors.Add($"checkpoint {cpId} 的 erModelAssert 需要 expectModel 或 path");
                break;
            case "fileExists":
                if (string.IsNullOrWhiteSpace(StrOf(validator["glob"]))) errors.Add($"checkpoint {cpId} 的 fileExists 缺少 glob");
                break;
            case "fileContent":
                if (validator["path"] is null && validator["glob"] is null) errors.Add($"checkpoint {cpId} 的 fileContent 需要 path 或 glob");
                if (string.IsNullOrWhiteSpace(StrOf(validator["pattern"]))) errors.Add($"checkpoint {cpId} 的 fileContent 缺少 pattern");
                break;
            case "fileHash":
                if (string.IsNullOrWhiteSpace(StrOf(validator["path"]))) errors.Add($"checkpoint {cpId} 的 fileHash 缺少 path");
                break;
            case "processCheck":
                if (validator["check"] is null && validator["command"] is null) errors.Add($"checkpoint {cpId} 的 processCheck 需要 check 或 command");
                break;
            case "replicationLag":
                break;
            case "customCheck":
                if (string.IsNullOrWhiteSpace(StrOf(validator["script"]))) errors.Add($"checkpoint {cpId} 的 customCheck 缺少 script");
                break;
        }
    }

    private static Dictionary<string, byte[]> ReadZip(byte[] zipBytes, List<string> errors)
    {
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        long total = 0;
        using var ms = new MemoryStream(zipBytes);
        using var archive = new ZipArchive(ms, ZipArchiveMode.Read);
        foreach (var entry in archive.Entries)
        {
            var name = entry.FullName.Replace('\\', '/');
            if (name.EndsWith('/')) continue;
            if (string.IsNullOrWhiteSpace(name) || name.StartsWith('/') || name.Contains("..", StringComparison.Ordinal))
            {
                errors.Add($"zip 内含非法路径：{name}");
                continue;
            }
            if (entry.Length > 10 * 1024 * 1024)
            {
                errors.Add($"文件过大（>10 MB）：{name}");
                continue;
            }
            total += entry.Length;
            if (total > MaxZipBytes)
            {
                errors.Add("解压后总大小超过 20 MB 上限");
                break;
            }
            using var es = entry.Open();
            using var buffer = new MemoryStream();
            es.CopyTo(buffer);
            files[name] = buffer.ToArray();
        }
        return files;
    }


    // 04 §10：学习引导字段（可选）。只做结构与长度校验，不参与判定。
    private static void ValidateTaskGuide(JsonObject manifest, List<string> errors)
    {
        if (manifest["guide"] is null) return;
        if (manifest["guide"] is not JsonObject guide)
        {
            errors.Add("guide 必须是对象");
            return;
        }
        if (guide["enabled"] is not null
            && (guide["enabled"] is not JsonValue ev
                || ev.GetValueKind() is not (System.Text.Json.JsonValueKind.True or System.Text.Json.JsonValueKind.False)))
        {
            errors.Add("guide.enabled 必须是布尔值");
        }
        ValidateText(guide["background"], "guide.background", 1000, errors);
        ValidateStringArray(guide["prerequisites"], "guide.prerequisites", 20, 200, errors);
        ValidateStringArray(guide["goals"], "guide.goals", 20, 200, errors);
        if (guide["review"] is not null)
        {
            if (guide["review"] is not JsonObject review)
            {
                errors.Add("guide.review 必须是对象");
            }
            else
            {
                ValidateText(review["summary"], "guide.review.summary", 4000, errors);
                ValidateText(review["reference"], "guide.review.reference", 4000, errors);
                ValidateStringArray(review["pitfalls"], "guide.review.pitfalls", 20, 300, errors);
            }
        }
    }

    private static void ValidateCheckpointGuide(JsonObject cp, string cpId, List<string> errors)
    {
        if (cp["guide"] is not null)
        {
            if (cp["guide"] is not JsonObject guide)
            {
                errors.Add($"checkpoint {cpId} 的 guide 必须是对象");
            }
            else
            {
                ValidateText(guide["goal"], $"checkpoint {cpId} 的 guide.goal", 500, errors);
                ValidateText(guide["how"], $"checkpoint {cpId} 的 guide.how", 1000, errors);
                ValidateStringArray(guide["points"], $"checkpoint {cpId} 的 guide.points", 10, 300, errors);
            }
        }
        if (cp["hints"] is not null)
        {
            if (cp["hints"] is not JsonObject hints)
            {
                errors.Add($"checkpoint {cpId} 的 hints 必须是对象");
            }
            else
            {
                foreach (var level in new[] { "direction", "method", "answer" })
                {
                    ValidateText(hints[level], $"checkpoint {cpId} 的 hints.{level}", 2000, errors);
                }
            }
        }
        ValidateText(cp["hint"], $"checkpoint {cpId} 的 hint", 2000, errors);
    }

    private static void ValidateText(JsonNode? node, string field, int maxLength, List<string> errors)
    {
        if (node is null) return;
        if (node is not JsonValue v || v.GetValueKind() != System.Text.Json.JsonValueKind.String)
        {
            errors.Add($"{field} 必须是字符串");
            return;
        }
        var text = v.GetValue<string>();
        if (text.Length > maxLength) errors.Add($"{field} 不能超过 {maxLength} 字");
    }

    private static void ValidateStringArray(JsonNode? node, string field, int maxItems, int maxLength, List<string> errors)
    {
        if (node is null) return;
        if (node is not JsonArray arr)
        {
            errors.Add($"{field} 必须是字符串数组");
            return;
        }
        if (arr.Count > maxItems) errors.Add($"{field} 最多 {maxItems} 项");
        for (var i = 0; i < arr.Count; i++)
        {
            if (arr[i] is not JsonValue v || v.GetValueKind() != System.Text.Json.JsonValueKind.String)
            {
                errors.Add($"{field}[{i}] 必须是字符串");
                continue;
            }
            if (v.GetValue<string>().Length > maxLength) errors.Add($"{field}[{i}] 不能超过 {maxLength} 字");
        }
    }

    private static void CollectStrings(JsonNode? node, string path, List<string> topLevel, List<string> validators)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var kv in obj) CollectStrings(kv.Value, path + "/" + kv.Key, topLevel, validators);
                break;
            case JsonArray arr:
                foreach (var item in arr) CollectStrings(item, path + "[]", topLevel, validators);
                break;
            case JsonValue value when value.TryGetValue<string>(out var s):
                if (path.Contains("/validator", StringComparison.Ordinal)) validators.Add(s);
                else topLevel.Add(s);
                break;
        }
    }

    // ---- YAML → JSON ----

    public static JsonNode? YamlToJson(string yaml) => Dtp.Shared.YamlJson.Parse(yaml);

    private static string? StrOf(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    private static int? IntOf(JsonNode? node)
    {
        if (node is not JsonValue v) return null;
        if (v.TryGetValue<int>(out var i)) return i;
        if (v.TryGetValue<long>(out var l) && l is >= int.MinValue and <= int.MaxValue) return (int)l;
        return null;
    }

    private static decimal? NumOf(JsonNode? node)
    {
        if (node is not JsonValue v) return null;
        if (v.TryGetValue<decimal>(out var d)) return d;
        if (v.TryGetValue<long>(out var l)) return l;
        if (v.TryGetValue<int>(out var i)) return i;
        if (v.TryGetValue<double>(out var dbl)) return (decimal)dbl;
        return null;
    }

    private static PackageValidationResult Failed(List<string> errors) =>
        new(false, errors, null, null, null, null, null);

    private static PackageValidationResult Fail(List<string> errors, string message)
    {
        errors.Add(message);
        return new PackageValidationResult(false, errors, null, null, null, null, null);
    }

    public static string Sha256Hex(byte[] bytes) => System.Convert.ToHexStringLower(SHA256.HashData(bytes));
}

public sealed class PackageStorage(
    IConfiguration configuration,
    Dtp.Shared.Storage.ObjectStorageClient objectStore)
{
    public string RootDir => configuration["Storage:PackageDir"]
                             ?? Path.Combine(configuration["Storage:DataDir"] ?? "/data/dtp", "packages");

    public string PathOf(string slug, string version) => Path.Combine(RootDir, slug, version, "package.zip");

    public async Task SaveAsync(string slug, string version, byte[] zipBytes, CancellationToken ct)
    {
        if (objectStore.Enabled)
        {
            // 公测 P0：对象存储启用时写入 S3 兼容存储（MinIO），本地磁盘仅作缓存/开发回退
            await objectStore.PutAsync($"{slug}/{version}/package.zip", zipBytes, "application/zip", ct);
            return;
        }
        var path = PathOf(slug, version);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllBytesAsync(path, zipBytes, ct);
    }
}

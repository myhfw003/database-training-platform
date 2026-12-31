using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Dtp.Shared.Completion;
using Dtp.Shared.Tasks;
using Dtp.Worker.Executor;

namespace Dtp.Worker.Orchestration.Evaluation;

/// <summary>
/// 九种校验器的分发与执行（04 §8.3、06 §4）：sqlAssert / schemaAssert / erModelAssert / fileExists /
/// fileContent / fileHash / processCheck / replicationLag / customCheck。全部只读、幂等、受超时限制。
/// </summary>
public static class CheckpointValidators
{
    private static readonly Regex ReadOnlyFirstKeyword = new(
        @"^\s*(?:/\*.*?\*/\s*)*(?:--[^\n]*\n\s*)*(SELECT|WITH|SHOW|EXPLAIN|TABLE|VALUES)\b",
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);

    private static readonly HashSet<string> AllowedProcessCommands = new(StringComparer.Ordinal)
    {
        "mysqladmin", "mysql", "pg_isready", "psql", "df", "test", "stat", "cat", "ls", "date",
    };

    public static async Task<ValidatorOutcome> EvaluateAsync(JsonElement validator, EvaluationContext ctx, CancellationToken ct)
    {
        if (validator.ValueKind != JsonValueKind.Object)
        {
            return ValidatorOutcome.Failed("validator 声明不是对象");
        }
        var type = Str(validator, "type");
        return type switch
        {
            "sqlAssert" => await SqlAssertAsync(validator, ctx, ct),
            "schemaAssert" => await SchemaAssertValidator.EvaluateAsync(validator, ctx, ct),
            "erModelAssert" => await ErModelAssertAsync(validator, ctx, ct),
            "fileExists" => await FileExistsAsync(validator, ctx, ct),
            "fileContent" => await FileContentAsync(validator, ctx, ct),
            "fileHash" => await FileHashAsync(validator, ctx, ct),
            "processCheck" => await ProcessCheckAsync(validator, ctx, ct),
            "replicationLag" => await ReplicationLagAsync(validator, ctx, ct),
            "customCheck" => await CustomCheckAsync(validator, ctx, ct),
            _ => ValidatorOutcome.Failed($"不支持的校验器类型：{type ?? "(缺失)"}"),
        };
    }

    // ---------- sqlAssert ----------

    private static async Task<ValidatorOutcome> SqlAssertAsync(JsonElement v, EvaluationContext ctx, CancellationToken ct)
    {
        var role = Str(v, "role") ?? "primary";
        var rawQuery = Str(v, "query");
        if (string.IsNullOrWhiteSpace(rawQuery))
        {
            return ValidatorOutcome.Failed("sqlAssert 缺少 query");
        }
        if (!v.TryGetProperty("expect", out var rawExpect) || rawExpect.ValueKind != JsonValueKind.Object)
        {
            return ValidatorOutcome.Failed("sqlAssert 缺少 expect");
        }
        string query;
        JsonElement expect;
        try
        {
            query = PlaceholderRenderer.Render(rawQuery, ctx.Parameters);
            expect = RenderExpect(rawExpect, ctx);
        }
        catch (FormatException ex)
        {
            return ValidatorOutcome.Failed(ex.Message);
        }
        if (!ReadOnlyFirstKeyword.IsMatch(query))
        {
            return ValidatorOutcome.Failed("sqlAssert 只允许只读查询（SELECT/WITH/SHOW/EXPLAIN/TABLE/VALUES）");
        }
        if (!ctx.TryGetSession(role, out var session))
        {
            return ValidatorOutcome.Failed("沙箱会话不存在");
        }
        var timeoutSeconds = Math.Clamp(Int(v, "timeoutSeconds") ?? 15, 1, 60);
        var result = await ctx.Db.QueryReadOnlyAsync(session, query, TimeSpan.FromSeconds(timeoutSeconds), ct);
        var evaluation = ExpectationEvaluator.Evaluate(expect, result.Columns, result.Rows);
        var actualJson = BuildActualJson(result.Columns, result.Rows);
        return new ValidatorOutcome(evaluation.Met, evaluation.Detail, actualJson, Error: false, Truncated: result.Rows.Count > 5);
    }

    private static string BuildActualJson(List<string> columns, List<object?[]> rows)
    {
        try
        {
            var preview = rows.Take(5).Select(r => r.Select(x => x switch
            {
                null => null,
                string s when s.Length > 200 => s[..200],
                string s => s,
                decimal or int or long or short or byte or double or float or bool => x,
                _ => x.ToString(),
            }).ToArray()).ToArray();
            return JsonSerializer.Serialize(new { columns, rows = preview, totalRows = rows.Count });
        }
        catch
        {
            return "{}";
        }
    }

    // ---------- erModelAssert ----------

    private static async Task<ValidatorOutcome> ErModelAssertAsync(JsonElement v, EvaluationContext ctx, CancellationToken ct)
    {
        var modelJson = await ctx.Store.GetLatestErModelJsonAsync(ctx.AttemptId, ct);
        using var modelDoc = JsonDocument.Parse(string.IsNullOrWhiteSpace(modelJson) ? "{}" : modelJson);
        var model = modelDoc.RootElement;

        if (v.TryGetProperty("path", out var pathEl) && pathEl.ValueKind == JsonValueKind.String)
        {
            if (!v.TryGetProperty("expect", out var rawExpect) || rawExpect.ValueKind != JsonValueKind.Object)
            {
                return ValidatorOutcome.Failed("erModelAssert 使用 path 时缺少 expect");
            }
            var node = ResolveJsonPointer(model, pathEl.GetString()!);
            JsonElement expect;
            try
            {
                expect = RenderExpect(rawExpect, ctx);
            }
            catch (FormatException ex)
            {
                return ValidatorOutcome.Failed(ex.Message);
            }
            var op = expect.TryGetProperty("operator", out var o) && o.ValueKind == JsonValueKind.String ? o.GetString() : null;
            var value = node is null ? null : JsonNodeToObject(node);
            var expectedEl = expect.TryGetProperty("value", out var expVal) ? expVal : default;
            var met = ExpectationEvaluator.Compare(value, op, expectedEl);
            return new ValidatorOutcome(met, $"模型 {pathEl.GetString()} 实际 {NodePreview(node)} 期望 {op} {expectedEl.GetRawText()}");
        }

        if (v.TryGetProperty("expectModel", out var expectModel) && expectModel.ValueKind == JsonValueKind.Object)
        {
            var match = Str(v, "match") ?? "exact";
            var met = StructuralEquals(model, expectModel, match == "subset", path: "$", allowSubset: match == "subset");
            return new ValidatorOutcome(met, $"ER 模型比对（{match}）：{(met ? "一致" : "不一致")}");
        }

        return ValidatorOutcome.Failed("erModelAssert 需要 expectModel 或 path + expect");
    }

    private static object? JsonNodeToObject(JsonNode? node)
    {
        if (node is null) return null;
        if (node is JsonValue value)
        {
            if (value.TryGetValue<string>(out var s)) return s;
            if (value.TryGetValue<bool>(out var b)) return b;
            if (value.TryGetValue<decimal>(out var d)) return d;
            if (value.TryGetValue<long>(out var l)) return l;
            if (value.TryGetValue<double>(out var dbl)) return dbl;
            return value.ToJsonString();
        }
        return node.ToJsonString();
    }

    private static string NodePreview(JsonNode? node) => node is null ? "NULL" : node is JsonValue v && v.TryGetValue<string>(out var s) ? $"'{s}'" : node.ToJsonString()[..Math.Min(80, node.ToJsonString().Length)];

    public static JsonNode? ResolveJsonPointer(JsonElement root, string pointer)
    {
        if (!pointer.StartsWith('/')) return null;
        JsonNode? current;
        try
        {
            current = JsonNode.Parse(root.GetRawText());
        }
        catch
        {
            return null;
        }
        foreach (var raw in pointer.Split('/').Skip(1))
        {
            var token = raw.Replace("~1", "/").Replace("~0", "~");
            if (current is JsonObject obj)
            {
                if (!obj.TryGetPropertyValue(token, out current)) return null;
            }
            else if (current is JsonArray arr && int.TryParse(token, out var index) && index >= 0 && index < arr.Count)
            {
                current = arr[index];
            }
            else
            {
                return null;
            }
        }
        return current;
    }

    /// <summary>expectModel 比对：subset 时期望对象/数组的每个键只要求实际包含（数组要求同序子集）。</summary>
    public static bool StructuralEquals(JsonElement actual, JsonElement expected, bool subsetObject, string path, bool allowSubset)
    {
        switch (expected.ValueKind)
        {
            case JsonValueKind.Object:
                if (actual.ValueKind != JsonValueKind.Object) return false;
                foreach (var prop in expected.EnumerateObject())
                {
                    if (!actual.TryGetProperty(prop.Name, out var actualProp)) return false;
                    if (!StructuralEquals(actualProp, prop.Value, subsetObject, $"{path}.{prop.Name}", allowSubset)) return false;
                }
                if (!subsetObject && actual.EnumerateObject().Any(p => !expected.TryGetProperty(p.Name, out _))) return false;
                return true;
            case JsonValueKind.Array:
                if (actual.ValueKind != JsonValueKind.Array) return false;
                var actualItems = actual.EnumerateArray().ToList();
                var expectedItems = expected.EnumerateArray().ToList();
                if (!subsetObject)
                {
                    return actualItems.Count == expectedItems.Count
                           && actualItems.Zip(expectedItems).All(pair => StructuralEquals(pair.First, pair.Second, false, path + "[]", false));
                }
                // 子集：按顺序在 actual 中找到每个期望元素
                var cursor = 0;
                foreach (var item in expectedItems)
                {
                    var found = false;
                    while (cursor < actualItems.Count)
                    {
                        if (StructuralEquals(actualItems[cursor], item, true, path + "[]", true))
                        {
                            found = true;
                            cursor++;
                            break;
                        }
                        cursor++;
                    }
                    if (!found) return false;
                }
                return true;
            default:
                return JsonElementEquals(actual, expected);
        }
    }

    private static bool JsonElementEquals(JsonElement a, JsonElement b)
    {
        if (a.ValueKind == JsonValueKind.Number && b.ValueKind == JsonValueKind.Number)
        {
            return a.TryGetDecimal(out var da) && b.TryGetDecimal(out var db) && da == db;
        }
        if (a.ValueKind != b.ValueKind) return false;
        return a.ValueKind switch
        {
            JsonValueKind.String => string.Equals(a.GetString(), b.GetString(), StringComparison.Ordinal),
            JsonValueKind.True or JsonValueKind.False => true,
            JsonValueKind.Null or JsonValueKind.Undefined => true,
            _ => string.Equals(a.GetRawText(), b.GetRawText(), StringComparison.Ordinal),
        };
    }

    // ---------- fileExists / fileContent / fileHash ----------

    private static string? StripWorkspacePrefix(string path)
    {
        var p = path.Replace('\\', '/');
        if (p.StartsWith("/workspace/", StringComparison.Ordinal)) return p["/workspace/".Length..];
        if (p == "/workspace") return "";
        if (p.StartsWith("workspace/", StringComparison.Ordinal)) return p["workspace/".Length..];
        if (!p.StartsWith('/')) return p;
        return null; // 容器内其它路径
    }

    private static IEnumerable<(string Rel, string Full)> EnumerateWorkspaceFiles(string workspaceDir)
    {
        var root = Path.GetFullPath(workspaceDir);
        if (!Directory.Exists(root)) yield break;
        var rootWithSep = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
        foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (rel == ".dtp" || rel.StartsWith(".dtp/", StringComparison.Ordinal)) continue;
            string resolved;
            try
            {
                var info = new FileInfo(file);
                resolved = info.LinkTarget is null ? Path.GetFullPath(file) : (info.ResolveLinkTarget(true)?.FullName ?? file);
            }
            catch
            {
                continue;
            }
            if (!Path.GetFullPath(resolved).StartsWith(rootWithSep, StringComparison.Ordinal)) continue; // 符号链接逃逸
            yield return (rel, Path.GetFullPath(file));
        }
    }

    private static string ForContainer(string path) =>
        path.StartsWith('/') ? path : "/workspace/" + path.TrimStart('/');

    private static async Task<ValidatorOutcome> FileExistsAsync(JsonElement v, EvaluationContext ctx, CancellationToken ct)
    {
        var glob = Str(v, "glob");
        if (string.IsNullOrWhiteSpace(glob)) return ValidatorOutcome.Failed("fileExists 缺少 glob");
        var minBytes = Long(v, "minBytes") ?? 0;
        var maxAgeSeconds = Long(v, "maxAgeSeconds");
        var relPattern = StripWorkspacePrefix(glob);

        if (relPattern is null)
        {
            // 容器内路径：交给容器 sh 判断
            if (!ctx.TryGetSession(Str(v, "role") ?? "primary", out var session)) return ValidatorOutcome.Failed("沙箱会话不存在");
            var cmd = new List<string> { "sh", "-c", $"ls -1 {ForContainer(glob)} 2>/dev/null | head -1" };
            var exec = await ctx.Docker.ExecShellAsync(session.ContainerId, cmd, TimeSpan.FromSeconds(10), ct);
            var found = !string.IsNullOrWhiteSpace(exec.Output);
            return new ValidatorOutcome(found, found ? "容器内存在匹配文件" : "容器内未找到匹配文件");
        }

        var candidates = EnumerateWorkspaceFiles(ctx.WorkspaceDir)
            .Where(f => GlobMatcher.IsMatch(relPattern, f.Rel)).ToList();
        foreach (var (rel, full) in candidates)
        {
            var info = new FileInfo(full);
            if (info.Length < minBytes) continue;
            if (maxAgeSeconds is { } age && DateTimeOffset.UtcNow - info.LastWriteTimeUtc > TimeSpan.FromSeconds(age)) continue;
            return ValidatorOutcome.Pass($"匹配文件 {rel}（{info.Length} 字节）", JsonSerializer.Serialize(new { file = rel, sizeBytes = info.Length }));
        }
        return ValidatorOutcome.Fail(candidates.Count == 0 ? "未找到匹配文件" : "存在匹配文件但不满足大小/时间条件");
    }

    private static async Task<ValidatorOutcome> FileContentAsync(JsonElement v, EvaluationContext ctx, CancellationToken ct)
    {
        var path = Str(v, "path");
        var glob = Str(v, "glob");
        if (string.IsNullOrWhiteSpace(path) && string.IsNullOrWhiteSpace(glob))
        {
            return ValidatorOutcome.Failed("fileContent 需要 path 或 glob");
        }
        var mode = Str(v, "mode") ?? "contains";
        var rawPattern = Str(v, "pattern");
        if (rawPattern is null) return ValidatorOutcome.Failed("fileContent 缺少 pattern");
        if (mode is not ("contains" or "notContains" or "matches")) return ValidatorOutcome.Failed("fileContent mode 不合法");
        var maxBytes = Long(v, "maxBytes") ?? 10 * 1024 * 1024;
        string pattern;
        try
        {
            pattern = PlaceholderRenderer.Render(rawPattern, ctx.Parameters);
        }
        catch (FormatException ex)
        {
            return ValidatorOutcome.Failed(ex.Message);
        }

        string? content = null;
        string? matchedFile = null;
        if (!string.IsNullOrWhiteSpace(path))
        {
            var rel = StripWorkspacePrefix(path);
            if (rel is null)
            {
                if (!ctx.TryGetSession(Str(v, "role") ?? "primary", out var session)) return ValidatorOutcome.Failed("沙箱会话不存在");
                var exec = await ctx.Docker.ExecShellAsync(session.ContainerId, ["sh", "-c", $"head -c {maxBytes + 1} {ForContainer(path)} 2>/dev/null"], TimeSpan.FromSeconds(10), ct);
                if (exec.Output.Length == 0) return ValidatorOutcome.Fail("文件不存在或为空");
                content = exec.Output;
                matchedFile = path;
            }
            else
            {
                var full = SafeJoin(ctx.WorkspaceDir, rel);
                if (full is null || !File.Exists(full)) return ValidatorOutcome.Fail($"文件不存在：{rel}");
                var info = new FileInfo(full);
                if (info.Length > maxBytes) return ValidatorOutcome.Fail($"文件超过 maxBytes（{info.Length} > {maxBytes}）");
                content = await File.ReadAllTextAsync(full, Encoding.UTF8, ct);
                matchedFile = rel;
            }
        }
        else
        {
            var relPattern = StripWorkspacePrefix(glob!);
            if (relPattern is null) return ValidatorOutcome.Failed("glob 仅支持 /workspace 下的路径");
            var files = EnumerateWorkspaceFiles(ctx.WorkspaceDir)
                .Where(f => GlobMatcher.IsMatch(relPattern, f.Rel)).ToList();
            if (files.Count == 0) return ValidatorOutcome.Fail("未找到匹配文件");
            // 优先检查包含 pattern 的文件（contains/notContains 场景）
            if (mode == "matches")
            {
                foreach (var (rel, full) in files)
                {
                    if (new FileInfo(full).Length > maxBytes) continue;
                    var text = await File.ReadAllTextAsync(full, Encoding.UTF8, ct);
                    if (Regex.IsMatch(text, pattern, RegexOptions.None, TimeSpan.FromSeconds(1)))
                    {
                        return ValidatorOutcome.Pass($"文件 {rel} 匹配正则");
                    }
                }
                return ValidatorOutcome.Fail("没有匹配文件满足正则");
            }
            foreach (var (rel, full) in files)
            {
                if (new FileInfo(full).Length > maxBytes) continue;
                var text = await File.ReadAllTextAsync(full, Encoding.UTF8, ct);
                var contains = text.Contains(pattern, StringComparison.Ordinal);
                if (mode == "contains" && contains) return ValidatorOutcome.Pass($"文件 {rel} 包含目标文本");
                if (mode == "notContains" && !contains) return ValidatorOutcome.Pass($"文件 {rel} 不包含目标文本");
            }
            return ValidatorOutcome.Fail(mode == "contains" ? "匹配文件中未找到目标文本" : "匹配文件均包含不应出现的文本");
        }

        var ok = mode switch
        {
            "contains" => content!.Contains(pattern, StringComparison.Ordinal),
            "notContains" => !content!.Contains(pattern, StringComparison.Ordinal),
            _ => Regex.IsMatch(content!, pattern, RegexOptions.None, TimeSpan.FromSeconds(1)),
        };
        return new ValidatorOutcome(ok, ok ? $"文件 {matchedFile} 满足 {mode} 判定" : $"文件 {matchedFile} 不满足 {mode} 判定");
    }

    private static string? SafeJoin(string workspaceDir, string relative)
    {
        if (relative.Length == 0) return null;
        var root = Path.GetFullPath(workspaceDir);
        var candidate = Path.GetFullPath(Path.Combine(root, relative));
        var rootWithSep = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
        if (!candidate.StartsWith(rootWithSep, StringComparison.Ordinal)) return null;
        if (File.Exists(candidate))
        {
            try
            {
                var info = new FileInfo(candidate);
                var resolved = info.LinkTarget is null ? candidate : (info.ResolveLinkTarget(true)?.FullName ?? candidate);
                if (!Path.GetFullPath(resolved).StartsWith(rootWithSep, StringComparison.Ordinal)) return null;
            }
            catch
            {
                return null;
            }
        }
        return candidate;
    }

    private static async Task<ValidatorOutcome> FileHashAsync(JsonElement v, EvaluationContext ctx, CancellationToken ct)
    {
        var path = Str(v, "path");
        if (string.IsNullOrWhiteSpace(path)) return ValidatorOutcome.Failed("fileHash 缺少 path");
        var expectedSha = Str(v, "sha256");
        try
        {
            expectedSha = expectedSha is null ? null : PlaceholderRenderer.Render(expectedSha, ctx.Parameters);
        }
        catch (FormatException ex)
        {
            return ValidatorOutcome.Failed(ex.Message);
        }
        var minBytes = Long(v, "minBytes") ?? 1;
        var maxBytes = Long(v, "maxBytes") ?? long.MaxValue;

        string? sha;
        long size;
        var rel = StripWorkspacePrefix(path);
        if (rel is null)
        {
            if (!ctx.TryGetSession(Str(v, "role") ?? "primary", out var session)) return ValidatorOutcome.Failed("沙箱会话不存在");
            var exec = await ctx.Docker.ExecShellAsync(session.ContainerId, ["sh", "-c", $"sha256sum {ForContainer(path)} 2>/dev/null"], TimeSpan.FromSeconds(10), ct);
            var token = exec.Output.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
            if (string.IsNullOrEmpty(token)) return ValidatorOutcome.Fail("文件不存在或无法计算哈希");
            return new ValidatorOutcome(expectedSha is null || string.Equals(expectedSha, token, StringComparison.OrdinalIgnoreCase),
                $"容器内文件 sha256={token}");
        }
        var full = SafeJoin(ctx.WorkspaceDir, rel);
        if (full is null || !File.Exists(full)) return ValidatorOutcome.Fail($"文件不存在：{rel}");
        var info = new FileInfo(full);
        size = info.Length;
        if (size < minBytes || size > maxBytes) return ValidatorOutcome.Fail($"文件大小 {size} 不满足约束");
        await using (var stream = File.OpenRead(full))
        {
            var hash = await System.Security.Cryptography.SHA256.HashDataAsync(stream, ct);
            sha = Convert.ToHexStringLower(hash);
        }
        var met = expectedSha is null || string.Equals(expectedSha, sha, StringComparison.OrdinalIgnoreCase);
        return new ValidatorOutcome(met, $"文件 {rel} sha256={sha} 大小={size}", JsonSerializer.Serialize(new { file = rel, sha256 = sha, sizeBytes = size }));
    }

    // ---------- processCheck ----------

    private static async Task<ValidatorOutcome> ProcessCheckAsync(JsonElement v, EvaluationContext ctx, CancellationToken ct)
    {
        var role = Str(v, "role") ?? "primary";
        if (!ctx.TryGetSession(role, out var session)) return ValidatorOutcome.Failed("沙箱会话不存在");

        List<string> argv;
        var named = Str(v, "check");
        if (!string.IsNullOrEmpty(named))
        {
            switch (named)
            {
                case "mysql-ping":
                    argv = session.Engine == "mysql"
                        ? ["mysqladmin", "ping", "-h", "127.0.0.1", "-uroot", $"-p{session.RootPassword}", "--silent"]
                        : ["pg_isready", "-h", "127.0.0.1"];
                    break;
                case "mysql-version":
                    argv = ["mysql", "--version"];
                    break;
                case "pg-ready":
                    argv = ["pg_isready", "-h", "127.0.0.1"];
                    break;
                case "pg-recovery-status":
                    if (session.Engine != "postgresql") return ValidatorOutcome.Failed("pg-recovery-status 仅适用于 PostgreSQL");
                    var inRecovery = await ctx.Db.QueryReadOnlyAsync(session, "SELECT pg_is_in_recovery()", TimeSpan.FromSeconds(10), ct);
                    var flag = inRecovery.Rows.FirstOrDefault()?.FirstOrDefault()?.ToString()?.ToLowerInvariant() == "true" ? "t" : "f";
                    return ApplyExpect(v, ctx, flag, $"pg_is_in_recovery={flag}");
                case "df-usage":
                    argv = ["df", "-P", Str(v, "path") ?? "/workspace"];
                    break;
                case "path-exists":
                    argv = ["test", "-e", Str(v, "path") ?? "/workspace"];
                    break;
                case "path-absent":
                    return (await ctx.Docker.ExecShellAsync(session.ContainerId,
                        ["test", "-e", Str(v, "path") ?? "/workspace"], TimeSpan.FromSeconds(10), ct)).ExitCode != 0
                        ? new ValidatorOutcome(true, "路径不存在")
                        : new ValidatorOutcome(false, $"路径仍存在：{Str(v, "path")}");
                default:
                    return ValidatorOutcome.Failed($"未知的具名检查：{named}");
            }
        }
        else if (v.TryGetProperty("command", out var cmdEl))
        {
            if (cmdEl.ValueKind == JsonValueKind.String)
            {
                argv = SplitCommand(PlaceholderRenderer.Render(cmdEl.GetString()!, ctx.Parameters));
            }
            else if (cmdEl.ValueKind == JsonValueKind.Array)
            {
                argv = cmdEl.EnumerateArray().Select(x => PlaceholderRenderer.Render(x.GetString() ?? "", ctx.Parameters)).ToList();
            }
            else
            {
                return ValidatorOutcome.Failed("processCheck.command 格式不合法");
            }
            if (argv.Count == 0) return ValidatorOutcome.Failed("processCheck.command 为空");
            if (!AllowedProcessCommands.Contains(argv[0]))
            {
                return ValidatorOutcome.Failed($"processCheck 命令不在白名单：{argv[0]}");
            }
        }
        else
        {
            return ValidatorOutcome.Failed("processCheck 需要 check 或 command");
        }

        var timeout = TimeSpan.FromSeconds(Math.Clamp(Int(v, "timeoutSeconds") ?? 15, 1, 60));
        var exec = await ctx.Docker.ExecShellAsync(session.ContainerId, argv, timeout, ct);
        if (v.TryGetProperty("expect", out var expectEl) && expectEl.ValueKind == JsonValueKind.Object)
        {
            return ApplyExpect(v, ctx, exec.Output.Trim(), $"exit={exec.ExitCode} output={Preview(exec.Output.Trim())}");
        }
        var namedCheck = Str(v, "check");
        if (namedCheck == "mysql-version")
        {
            return new ValidatorOutcome(exec.ExitCode == 0 && exec.Output.Contains("Ver", StringComparison.OrdinalIgnoreCase), Preview(exec.Output.Trim()));
        }
        if (namedCheck == "df-usage")
        {
            // df -P 最后一列 Use% 前的百分比数字
            var percent = ParseDfPercent(exec.Output);
            return new ValidatorOutcome(percent is { } p && p < 100, $"df 使用率 {percent?.ToString() ?? "未知"}%");
        }
        return new ValidatorOutcome(exec.ExitCode == 0, $"exit={exec.ExitCode} output={Preview(exec.Output.Trim())}");
    }

    private static ValidatorOutcome ApplyExpect(JsonElement v, EvaluationContext ctx, string actualText, string detail)
    {
        if (!v.TryGetProperty("expect", out var rawExpect) || rawExpect.ValueKind != JsonValueKind.Object)
        {
            return new ValidatorOutcome(true, detail);
        }
        JsonElement expect;
        try
        {
            expect = RenderExpect(rawExpect, ctx);
        }
        catch (FormatException ex)
        {
            return ValidatorOutcome.Failed(ex.Message);
        }
        var op = expect.TryGetProperty("operator", out var o) && o.ValueKind == JsonValueKind.String ? o.GetString()! : "equals";
        var expected = expect.TryGetProperty("value", out var val) ? val : default;
        var met = ExpectationEvaluator.Compare(actualText, op, expected);
        return new ValidatorOutcome(met, $"{detail} 期望 {op} {expected.GetRawText()}");
    }

    private static int? ParseDfPercent(string output)
    {
        var lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (lines.Length < 2) return null;
        var parts = lines[^1].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 5) return null;
        var pct = parts[4].TrimEnd('%');
        return int.TryParse(pct, out var value) ? value : null;
    }

    private static List<string> SplitCommand(string command)
    {
        var result = new List<string>();
        var sb = new StringBuilder();
        var quote = '\0';
        foreach (var c in command)
        {
            if (quote != '\0')
            {
                if (c == quote) quote = '\0';
                else sb.Append(c);
            }
            else if (c is '\'' or '"')
            {
                quote = c;
            }
            else if (char.IsWhiteSpace(c))
            {
                if (sb.Length > 0)
                {
                    result.Add(sb.ToString());
                    sb.Clear();
                }
            }
            else
            {
                sb.Append(c);
            }
        }
        if (sb.Length > 0) result.Add(sb.ToString());
        return result;
    }

    // ---------- replicationLag ----------

    private static async Task<ValidatorOutcome> ReplicationLagAsync(JsonElement v, EvaluationContext ctx, CancellationToken ct)
    {
        var role = Str(v, "role") ?? "replica";
        if (!ctx.TryGetSession(role, out var session)) return ValidatorOutcome.Failed("沙箱会话不存在");
        var maxLag = Long(v, "maxLagSeconds") ?? 10;
        var mustIo = Bool(v, "mustHaveIoRunning") ?? true;

        if (session.Engine == "mysql")
        {
            var status = await ctx.Db.QueryReadOnlyAsync(session, "SHOW REPLICA STATUS", TimeSpan.FromSeconds(10), ct);
            if (status.Rows.Count == 0)
            {
                // MySQL 8.0 之前/别名
                status = await ctx.Db.QueryReadOnlyAsync(session, "SHOW SLAVE STATUS", TimeSpan.FromSeconds(10), ct);
            }
            if (status.Rows.Count == 0) return ValidatorOutcome.Fail("未查询到复制状态（从库未配置复制？）");
            var row = status.Rows[0];
            string? Col(params string[] names)
            {
                foreach (var name in names)
                {
                    var idx = status.Columns.FindIndex(c => string.Equals(c, name, StringComparison.OrdinalIgnoreCase));
                    if (idx >= 0) return row[idx]?.ToString();
                }
                return null;
            }
            var io = Col("Replica_IO_Running", "Slave_IO_Running");
            var sql = Col("Replica_SQL_Running", "Slave_SQL_Running");
            var lagText = Col("Seconds_Behind_Source", "Seconds_Behind_Master");
            long? lag = long.TryParse(lagText, out var l) ? l : null;
            var ioOk = !mustIo || string.Equals(io, "Yes", StringComparison.OrdinalIgnoreCase);
            var sqlOk = string.Equals(sql, "Yes", StringComparison.OrdinalIgnoreCase);
            var lagOk = lag is not null && lag <= maxLag;
            var met = ioOk && sqlOk && lagOk;
            return new ValidatorOutcome(met, $"IO={io} SQL={sql} Lag={lagText}", JsonSerializer.Serialize(new { io, sql, lagSeconds = lag }));
        }

        // PostgreSQL：检查 wal receiver、回放暂停状态与回放延迟
        // 注意：now() - pg_last_xact_replay_timestamp() 在主库空闲时也会持续增大（不是真正的延迟），
        // 因此只有收到但尚未回放的 WAL 字节数 > 0 时才用该时间差衡量延迟；已追平（diff<=0）视为延迟 0。
        var receiver = await ctx.Db.QueryReadOnlyAsync(session,
            "SELECT status, COALESCE(pg_wal_lsn_diff(pg_last_wal_receive_lsn(), pg_last_wal_replay_lsn()), -1)::bigint, COALESCE(pg_get_wal_replay_pause_state(), 'unknown') FROM pg_stat_wal_receiver",
            TimeSpan.FromSeconds(10), ct);
        if (receiver.Rows.Count == 0) return ValidatorOutcome.Fail("未查询到 wal receiver（从库未配置流复制或已脱离复制）");
        var receiverStatus = receiver.Rows[0][0]?.ToString();
        var lsnDiff = long.TryParse(receiver.Rows[0][1]?.ToString(), out var d) ? d : -1;
        var pauseState = receiver.Rows[0][2]?.ToString() ?? "unknown";
        var replayPaused = pauseState.Equals("paused", StringComparison.OrdinalIgnoreCase)
                           || pauseState.Equals("pause requested", StringComparison.OrdinalIgnoreCase);
        long replayLagSeconds;
        if (lsnDiff <= 0)
        {
            replayLagSeconds = 0;
        }
        else
        {
            var lagBytesQuery = await ctx.Db.QueryReadOnlyAsync(session,
                "SELECT COALESCE(EXTRACT(EPOCH FROM (now() - pg_last_xact_replay_timestamp()))::bigint, -1)",
                TimeSpan.FromSeconds(10), ct);
            replayLagSeconds = lagBytesQuery.Rows.FirstOrDefault()?.FirstOrDefault() is { } lagVal && long.TryParse(lagVal.ToString(), out var lv) ? lv : -1;
        }
        var running = string.Equals(receiverStatus, "streaming", StringComparison.OrdinalIgnoreCase);
        var metPg = (!mustIo || running) && !replayPaused && replayLagSeconds >= 0 && replayLagSeconds <= maxLag;
        return new ValidatorOutcome(metPg, $"receiver={receiverStatus} paused={replayPaused} pendingBytes={lsnDiff} replayLagSeconds={replayLagSeconds}",
            JsonSerializer.Serialize(new { receiverStatus, replayPaused, pendingBytes = lsnDiff, replayLagSeconds }));
    }

    // ---------- customCheck ----------

    private static async Task<ValidatorOutcome> CustomCheckAsync(JsonElement v, EvaluationContext ctx, CancellationToken ct)
    {
        var manifestAllows = ctx.Manifest.ValueKind == JsonValueKind.Object
                             && ctx.Manifest.TryGetProperty("limits", out var limits)
                             && limits.ValueKind == JsonValueKind.Object
                             && limits.TryGetProperty("allowCustomCheck", out var allow)
                             && allow.ValueKind == JsonValueKind.True;
        if (!ctx.AllowCustomCheck || !manifestAllows)
        {
            return ValidatorOutcome.Failed("customCheck 未启用（需要平台与实验包双重开启）");
        }
        var script = Str(v, "script");
        if (string.IsNullOrWhiteSpace(script)) return ValidatorOutcome.Failed("customCheck 缺少 script");
        if (script.Contains("..", StringComparison.Ordinal) || Path.IsPathRooted(script))
        {
            return ValidatorOutcome.Failed("customCheck.script 非法路径");
        }
        var role = Str(v, "role") ?? "primary";
        if (!ctx.TryGetSession(role, out var session)) return ValidatorOutcome.Failed("沙箱会话不存在");
        var full = SafeJoin(ctx.WorkspaceDir, Path.Combine(".dtp", "checks", script));
        if (full is null || !File.Exists(full))
        {
            return ValidatorOutcome.Failed("customCheck 脚本尚未随任务包解包到沙箱");
        }
        var timeout = TimeSpan.FromSeconds(Math.Clamp(Int(v, "timeoutSeconds") ?? 2, 1, 5));
        var exec = await ctx.Docker.ExecShellAsync(session.ContainerId, ["bash", ForContainer(Path.Combine(".dtp", "checks", script))], timeout, ct);
        if (v.TryGetProperty("expect", out var expectEl) && expectEl.ValueKind == JsonValueKind.Object)
        {
            return ApplyExpect(v, ctx, exec.Output.Trim(), $"exit={exec.ExitCode}");
        }
        return new ValidatorOutcome(exec.ExitCode == 0, $"exit={exec.ExitCode} output={Preview(exec.Output.Trim())}");
    }

    // ---------- helpers ----------

    private static JsonElement RenderExpect(JsonElement expect, EvaluationContext ctx)
    {
        var node = RenderNode(expect, ctx);
        return JsonSerializer.SerializeToElement(node);
    }

    private static JsonNode? RenderNode(JsonElement el, EvaluationContext ctx)
    {
        switch (el.ValueKind)
        {
            case JsonValueKind.String:
                return JsonValue.Create(PlaceholderRenderer.Render(el.GetString() ?? "", ctx.Parameters, null, ctx.Truth, allowTruth: true));
            case JsonValueKind.Object:
                var obj = new JsonObject();
                foreach (var prop in el.EnumerateObject())
                {
                    obj[prop.Name] = RenderNode(prop.Value, ctx);
                }
                return obj;
            case JsonValueKind.Array:
                var arr = new JsonArray();
                foreach (var item in el.EnumerateArray()) arr.Add(RenderNode(item, ctx));
                return arr;
            case JsonValueKind.Null:
            case JsonValueKind.Undefined:
                return null;
            default:
                return JsonNode.Parse(el.GetRawText());
        }
    }

    private static string Preview(string text) => text.Length <= 120 ? text : text[..120] + "…";

    internal static string? Str(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    internal static int? Int(JsonElement obj, string name)
    {
        if (!obj.TryGetProperty(name, out var v)) return null;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i)) return i;
        if (v.ValueKind == JsonValueKind.String && int.TryParse(v.GetString(), out var parsed)) return parsed;
        return null;
    }

    internal static long? Long(JsonElement obj, string name)
    {
        if (!obj.TryGetProperty(name, out var v)) return null;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var l)) return l;
        if (v.ValueKind == JsonValueKind.String && long.TryParse(v.GetString(), out var parsed)) return parsed;
        return null;
    }

    internal static bool? Bool(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? v.GetBoolean()
            : null;
}

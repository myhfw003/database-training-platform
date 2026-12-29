using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Dtp.Shared.Completion;
using Dtp.Worker.Executor;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Dtp.Worker.Orchestration.Evaluation;

public sealed class EvaluatorOptions
{
    public bool AllowCustomCheck { get; set; }
    /// <summary>判定总预算（06 §2.2 默认 60 秒）。</summary>
    public int TotalBudgetSeconds { get; set; } = 60;
    public int DefaultCheckpointTimeoutSeconds { get; set; } = 15;
    public int CustomCheckTimeoutSeconds { get; set; } = 2;
}

/// <summary>
/// 实时判定执行器（06 §2）：逐检查点运行校验器 → 更新 checkpoint_progress → 重算完成度 →
/// 写 evaluation_runs → 推送 CompletionUpdated；100% 时自动完成并入队 destroy。
/// 失败/超时的检查点不覆盖上一轮状态。
/// </summary>
public sealed class Evaluator(
    WorkerStore store,
    SandboxRegistry registry,
    SandboxDbClient db,
    DockerSandboxClient docker,
    InternalProgressClient progress,
    IOptions<SandboxOptions> sandboxOptions,
    IOptions<EvaluatorOptions> evaluatorOptions,
    ILogger<Evaluator> logger)
{
    private readonly SandboxOptions _sandbox = sandboxOptions.Value;
    private readonly EvaluatorOptions _options = evaluatorOptions.Value;

    public async Task EvaluateAsync(long attemptId, string trigger, CancellationToken ct)
    {
        var state = await store.GetEvaluationStateAsync(attemptId, ct);
        if (state is null)
        {
            logger.LogWarning("evaluate: attempt {AttemptId} not found", attemptId);
            return;
        }
        if (state.Status is not ("ready" or "active"))
        {
            logger.LogInformation("evaluate: attempt {AttemptId} in terminal/queued status {Status}, skipped", attemptId, state.Status);
            return;
        }

        var started = DateTimeOffset.UtcNow;
        var sw = Stopwatch.StartNew();
        using var manifestDoc = JsonDocument.Parse(state.ManifestJson);
        var manifest = manifestDoc.RootElement;
        var parameters = ParseObject(state.DerivedParamsJson);
        var truth = ParseObject(state.TruthJson);
        var hintUsed = await store.GetHintUsedIdsAsync(attemptId, ct);
        var existingRows = await store.GetCheckpointRowsAsync(attemptId, ct);

        var context = new EvaluationContext
        {
            AttemptId = attemptId,
            UserId = state.UserId,
            Manifest = manifest,
            Parameters = parameters,
            Truth = truth,
            WorkspaceDir = SandboxPaths.WorkspaceDir(_sandbox.DataDir, attemptId),
            Registry = registry,
            Db = db,
            Docker = docker,
            Store = store,
            AllowCustomCheck = _options.AllowCustomCheck,
            Logger = logger,
        };

        var declared = ReadDeclaredCheckpoints(manifest);
        var totalWeight = declared.Sum(c => c.Weight);
        var budgetDeadline = Stopwatch.StartNew();
        var partial = false;
        var errors = new List<string>();
        var writes = new List<WorkerStore.CheckpointWrite>();
        var unchanged = 0;

        foreach (var cp in declared)
        {
            ct.ThrowIfCancellationRequested();
            var remaining = _options.TotalBudgetSeconds * 1000 - budgetDeadline.ElapsedMilliseconds;
            if (remaining <= 0)
            {
                partial = true;
                errors.Add($"判定总预算 {_options.TotalBudgetSeconds} 秒耗尽，剩余检查点待下次判定");
                break;
            }

            if (cp.Validator is not { ValueKind: JsonValueKind.Object } validator)
            {
                // 没有 validator 的检查点跳过（不覆盖）
                continue;
            }

            var type = validator.TryGetProperty("type", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : "";
            var perCheckpoint = type == "customCheck"
                ? _options.CustomCheckTimeoutSeconds
                : Math.Clamp(GetInt(validator, "timeoutSeconds") ?? _options.DefaultCheckpointTimeoutSeconds, 1, 60);
            perCheckpoint = (int)Math.Min(perCheckpoint * 1000, remaining);

            var cpSw = Stopwatch.StartNew();
            using var cpCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cpCts.CancelAfter(TimeSpan.FromMilliseconds(perCheckpoint));
            ValidatorOutcome outcome;
            try
            {
                outcome = await CheckpointValidators.EvaluateAsync(validator, context, cpCts.Token);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                outcome = ValidatorOutcome.Failed($"判定超时（{perCheckpoint} ms）");
                partial = true;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                outcome = ValidatorOutcome.Failed(ex.GetBaseException().Message);
            }
            cpSw.Stop();

            var used = hintUsed.Contains(cp.Id);
            if (outcome.Met is null)
            {
                // 判定失败不覆盖上一轮状态（06 §2.2）
                errors.Add($"{cp.Id}: {outcome.Detail}");
                var prev = existingRows.GetValueOrDefault(cp.Id);
                if (prev is not null)
                {
                    writes.Add(new WorkerStore.CheckpointWrite(
                        cp.Id, cp.Seq, prev.Status, cp.Weight,
                        CompletionCalculator.Contribution(cp.Weight, totalWeight, prev.Status == "met", used, state.HintPenalty),
                        prev.Detail, prev.ActualJson, (int)cpSw.ElapsedMilliseconds, prev.Truncated, used, prev.Status));
                }
                continue;
            }

            var status = outcome.Met.Value ? "met" : "unmet";
            var contribution = CompletionCalculator.Contribution(cp.Weight, totalWeight, outcome.Met.Value, used, state.HintPenalty);
            var previous = existingRows.GetValueOrDefault(cp.Id);
            writes.Add(new WorkerStore.CheckpointWrite(
                cp.Id, cp.Seq, status, cp.Weight, contribution, Truncate(outcome.Detail, 500),
                Truncate(outcome.ActualJson, 4000), (int)cpSw.ElapsedMilliseconds, outcome.Truncated, used, previous?.Status));
            if (previous is not null && previous.Status == status) unchanged++;
        }

        if (declared.Count == 0)
        {
            errors.Add("实验包未声明检查点");
        }

        // 合并本轮结果与既有状态计算完成度（未列入 writes 的检查点沿用旧值，尚无旧值视为 unmet）
        var merged = new List<CompletionCalculator.Checkpoint>();
        foreach (var cp in declared)
        {
            var write = writes.LastOrDefault(w => w.CheckpointId == cp.Id);
            var met = write is not null ? write.Status == "met" : existingRows.GetValueOrDefault(cp.Id)?.Status == "met";
            merged.Add(new CompletionCalculator.Checkpoint((float)cp.Weight, met, hintUsed.Contains(cp.Id)));
        }
        var completion = CompletionCalculator.Compute(merged, state.HintPenalty);

        var finished = DateTimeOffset.UtcNow;
        var errorText = errors.Count == 0 ? null : Truncate(string.Join("; ", errors), 2000);
        var saved = await store.SaveEvaluationAsync(
            attemptId, trigger, started, finished, completion, partial, errorText, writes, ct);
        var seq = saved.Seq;
        var completedNow = saved.CompletedNow;

        var changed = writes
            .Where(w => w.PreviousStatus != w.Status)
            .Select(w => new InternalProgressClient.ChangedCheckpoint(w.CheckpointId, w.Status, w.HintUsed))
            .ToList();

        try
        {
            await progress.PushAsync(attemptId, completion, changed, completedNow, trigger, ct);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "progress push failed for attempt {AttemptId}", attemptId);
        }

        if (!completedNow)
        {
            try
            {
                await store.ResetDirtyAndRequeueAsync(attemptId, ct);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "dirty requeue failed for attempt {AttemptId}", attemptId);
            }
        }

        logger.LogInformation(
            "attempt {AttemptId} evaluated trigger={Trigger} seq={Seq} completion={Completion} changed={Changed} errors={Errors} durationMs={Duration} completed={Completed}",
            attemptId, trigger, seq, completion, changed.Count, errors.Count, sw.ElapsedMilliseconds, completedNow);
    }

    private sealed record DeclaredCheckpoint(string Id, string Title, decimal Weight, int Seq, JsonElement? Validator);

    private static List<DeclaredCheckpoint> ReadDeclaredCheckpoints(JsonElement manifest)
    {
        var list = new List<DeclaredCheckpoint>();
        if (manifest.ValueKind != JsonValueKind.Object
            || !manifest.TryGetProperty("checkpoints", out var cps)
            || cps.ValueKind != JsonValueKind.Array)
        {
            return list;
        }
        var seq = 0;
        foreach (var cp in cps.EnumerateArray())
        {
            if (cp.ValueKind != JsonValueKind.Object) continue;
            var id = cp.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String ? idEl.GetString() : null;
            if (string.IsNullOrWhiteSpace(id)) continue;
            seq++;
            var title = cp.TryGetProperty("title", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() ?? id : id;
            var weight = cp.TryGetProperty("weight", out var w) && w.ValueKind == JsonValueKind.Number ? w.GetDecimal() : 0m;
            JsonElement? validator = cp.TryGetProperty("validator", out var v) ? v.Clone() : null;
            list.Add(new DeclaredCheckpoint(id, title, weight, seq, validator));
        }
        return list;
    }

    private static IDictionary<string, JsonNode?> ParseObject(string json)
    {
        try
        {
            return JsonNode.Parse(string.IsNullOrWhiteSpace(json) ? "{}" : json) as JsonObject
                   ?? new JsonObject();
        }
        catch (JsonException)
        {
            return new JsonObject();
        }
    }

    private static int? GetInt(JsonElement obj, string name)
    {
        if (!obj.TryGetProperty(name, out var v)) return null;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i)) return i;
        return null;
    }

    private static string? Truncate(string? text, int max) =>
        text is null ? null : text.Length <= max ? text : text[..max];
}

/// <summary>周期判定（06 §2.1）：每 15 秒为进行中的尝试补齐 pending evaluate 作业。</summary>
public sealed class PeriodicEvaluator(WorkerStore store, ILogger<PeriodicEvaluator> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(15));
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    var inserted = await store.EnqueuePeriodicEvaluatesAsync(stoppingToken);
                    if (inserted > 0) logger.LogDebug("periodic evaluator enqueued {Count} evaluate jobs", inserted);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "periodic evaluator cycle failed");
                }
            }
        }
        catch (OperationCanceledException)
        {
            // 正常关闭
        }
    }
}

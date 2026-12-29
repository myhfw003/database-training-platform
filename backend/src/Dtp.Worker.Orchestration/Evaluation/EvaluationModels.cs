using System.Text.Json;
using System.Text.Json.Nodes;
using Dtp.Worker.Executor;
using Microsoft.Extensions.Logging;

namespace Dtp.Worker.Orchestration.Evaluation;

/// <summary>单个检查点一次判定的结果。Met=null 表示判定失败（不覆盖上一轮状态）。</summary>
public sealed record ValidatorOutcome(bool? Met, string? Detail = null, string? ActualJson = null, bool Error = false, bool Truncated = false)
{
    public static ValidatorOutcome Pass(string? detail = null, string? actualJson = null, bool truncated = false) =>
        new(true, detail, actualJson, false, truncated);

    public static ValidatorOutcome Fail(string detail, string? actualJson = null, bool truncated = false) =>
        new(false, detail, actualJson, false, truncated);

    public static ValidatorOutcome Failed(string detail) => new(null, detail, null, true);
}

public sealed record CheckpointResult(
    string CheckpointId,
    int Seq,
    string Status,
    decimal Weight,
    decimal Contribution,
    string? Detail,
    string? ActualJson,
    int DurationMs,
    bool Truncated,
    bool HintUsed);

/// <summary>Evaluator 一次执行所需的上下文（参数、真值、工作区、沙箱会话）。</summary>
public sealed class EvaluationContext
{
    public required long AttemptId { get; init; }
    public required long UserId { get; init; }
    public required JsonElement Manifest { get; init; }
    public required IDictionary<string, JsonNode?> Parameters { get; init; }
    public required IDictionary<string, JsonNode?> Truth { get; init; }
    public required string WorkspaceDir { get; init; }
    public required SandboxRegistry Registry { get; init; }
    public required SandboxDbClient Db { get; init; }
    public required DockerSandboxClient Docker { get; init; }
    public required WorkerStore Store { get; init; }
    public required bool AllowCustomCheck { get; init; }
    public required ILogger Logger { get; init; }

    public bool TryGetSession(string role, out SandboxRoleSession session) =>
        Registry.TryGetRole(AttemptId, string.IsNullOrWhiteSpace(role) ? "primary" : role, out session);
}

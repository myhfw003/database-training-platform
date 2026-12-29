using System.Text.Json;

namespace Dtp.Api.Data.Entities;

/// <summary>03 §4.2 task_versions（manifest 为反序列化后的完整 task.yaml，不含 solution）</summary>
public sealed class TaskVersion
{
    public long Id { get; set; }
    public long TaskId { get; set; }
    public TrainingTask? Task { get; set; }
    public string Version { get; set; } = "";
    public TaskState State { get; set; }
    public int SchemaVersion { get; set; } = 1;
    public string ContentHash { get; set; } = "";
    public string PackageObjectKey { get; set; } = "";
    public string? DraftObjectKey { get; set; }
    public string Title { get; set; } = "";
    public string Summary { get; set; } = "";
    public short Difficulty { get; set; }
    public int EstimatedMinutes { get; set; }
    public string DbEngine { get; set; } = "";
    public string Topology { get; set; } = "";
    public string[] Tags { get; set; } = [];
    public string[] KnowledgePoints { get; set; } = [];
    public JsonDocument Manifest { get; set; } = JsonDocument.Parse("{}");
    public int CheckpointCount { get; set; }
    public long TrialSeed { get; set; }
    public JsonDocument? TrialResult { get; set; }
    public DateTimeOffset? TrialPassedAt { get; set; }
    public long? ReviewedBy { get; set; }
    public DateTimeOffset? ReviewedAt { get; set; }
    public long? PublishedBy { get; set; }
    public DateTimeOffset? PublishedAt { get; set; }
    public DateTimeOffset? ArchivedAt { get; set; }
}

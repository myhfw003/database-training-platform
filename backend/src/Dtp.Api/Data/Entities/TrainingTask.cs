namespace Dtp.Api.Data.Entities;

/// <summary>03 §4.2 tasks（实验；slug 即 04 的 taskId）</summary>
public sealed class TrainingTask
{
    public long Id { get; set; }
    public string Slug { get; set; } = "";
    public long ScenarioId { get; set; }
    public Scenario? Scenario { get; set; }
    public long AuthorUserId { get; set; }
    public User? Author { get; set; }
    public int Seq { get; set; }
    public long? ActiveVersionId { get; set; }
    public TaskVersion? ActiveVersion { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public ICollection<TaskVersion> Versions { get; set; } = [];
}

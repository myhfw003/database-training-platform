namespace Dtp.Api.Data.Entities;

/// <summary>03 §4.2 cases（故障案例入口）</summary>
public sealed class FaultCase
{
    public long Id { get; set; }
    public string Slug { get; set; } = "";
    public string Title { get; set; } = "";
    public string Symptom { get; set; } = "";
    public string FaultId { get; set; } = "";
    public FaultCatalogEntry? Fault { get; set; }
    public long? TaskId { get; set; }
    public TrainingTask? Task { get; set; }
    public int Seq { get; set; }
    public bool Published { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

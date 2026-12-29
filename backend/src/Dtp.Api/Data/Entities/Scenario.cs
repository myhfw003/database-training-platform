namespace Dtp.Api.Data.Entities;

/// <summary>03 §4.2 scenarios（七个典型场景）</summary>
public sealed class Scenario
{
    public long Id { get; set; }
    public string Slug { get; set; } = "";
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public int Seq { get; set; }
    public string Icon { get; set; } = "";
}

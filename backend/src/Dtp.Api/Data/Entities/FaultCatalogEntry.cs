using System.Text.Json;

namespace Dtp.Api.Data.Entities;

/// <summary>03 §4.2 fault_catalog（05 的 faultType 定义）</summary>
public sealed class FaultCatalogEntry
{
    public string FaultId { get; set; } = "";
    public int CatalogVersion { get; set; }
    public string Name { get; set; } = "";
    public string Category { get; set; } = "";
    public string Executor { get; set; } = "";
    public bool RequiresFile { get; set; }
    public string[] AllowedTopologies { get; set; } = [];
    public JsonDocument ParamsSchema { get; set; } = JsonDocument.Parse("{}");
    public int DefaultTimeoutSeconds { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

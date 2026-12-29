using System.Text.Json;
using Dtp.Api.Catalog;

namespace Dtp.Tests;

public class ManifestProjectorTests
{
    private const string FullManifest = """
    {
      "schemaVersion": 1,
      "id": "backup-delete-no-where",
      "version": "1.0.0",
      "title": "误执行无 WHERE 的 DELETE 后恢复",
      "summary": "整表被 ${param:tableName} 清空，用备份恢复",
      "stages": [ { "id": "backup", "title": "备份与恢复" }, { "id": "verify", "title": "验证" } ],
      "checkpoints": [
        {
          "id": "backup-file-exists",
          "title": "备份文件已生成",
          "weight": 0.25,
          "stage": "backup",
          "hint": "在 /workspace/backup 下生成逻辑备份",
          "validator": { "type": "fileExists", "role": "primary", "glob": "backup/*.sql" },
          "timeoutSeconds": 15
        },
        {
          "id": "row-count-restored",
          "title": "订单数据已恢复",
          "weight": 0.75,
          "stage": "verify",
          "validator": {
            "type": "sqlAssert",
            "role": "primary",
            "query": "SELECT COUNT(*) FROM invoices",
            "expect": { "operator": "equals", "value": 528 }
          }
        }
      ],
      "solution": { "steps": [ { "role": "primary", "files": [ "files/solution/answer.sql" ] } ] },
      "injections": [ { "faultId": "BIZ-DELETE-NO-WHERE", "role": "primary", "file": "files/injections/wipe.sql" } ]
    }
    """;

    [Fact]
    public void Project_extracts_whitelisted_checkpoint_and_stage_fields()
    {
        using var doc = JsonDocument.Parse(FullManifest);
        var (checkpoints, stages) = ManifestProjector.Project(doc.RootElement);

        Assert.Equal(2, checkpoints.Count);
        Assert.Equal(new ManifestProjector.CheckpointView("backup-file-exists", "备份文件已生成", 0.25m, "backup", true), checkpoints[0]);
        Assert.Equal(new ManifestProjector.CheckpointView("row-count-restored", "订单数据已恢复", 0.75m, "verify", false), checkpoints[1]);
        Assert.Equal([new ManifestProjector.StageView("backup", "备份与恢复"), new ManifestProjector.StageView("verify", "验证")], stages);
    }

    [Fact]
    public void Serialized_projection_never_leaks_hint_validator_expect_solution_or_truth()
    {
        using var doc = JsonDocument.Parse(FullManifest);
        var (checkpoints, stages) = ManifestProjector.Project(doc.RootElement);
        var json = JsonSerializer.Serialize(new { checkpoints, stages });

        foreach (var forbidden in new[]
                 {
                     "validator", "expect", "solution", "injections", "faultId",
                     "fileExists", "sqlAssert", "files/solution", "528", "/workspace/backup",
                     "生成逻辑备份", "workspace/backup",
                 })
        {
            Assert.DoesNotContain(forbidden, json, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"checkpoints":[],"stages":[]}""")]
    [InlineData("""{"checkpoints":"not-an-array"}""")]
    public void Missing_or_malformed_sections_yield_empty_lists(string manifest)
    {
        using var doc = JsonDocument.Parse(manifest);
        var (checkpoints, stages) = ManifestProjector.Project(doc.RootElement);
        Assert.Empty(checkpoints);
        Assert.Empty(stages);
    }

    [Fact]
    public void Blank_hint_is_not_advertised_as_available()
    {
        using var doc = JsonDocument.Parse("""
        {"checkpoints":[{"id":"c1","title":"t","weight":1,"hint":"   "}]}
        """);
        var (checkpoints, _) = ManifestProjector.Project(doc.RootElement);
        Assert.False(Assert.Single(checkpoints).HasHint);
    }
}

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
        Assert.Equal(new ManifestProjector.CheckpointView("backup-file-exists", "备份文件已生成", 0.25m, "backup", true, null, false, true, false), checkpoints[0]);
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
    public void Project_exposes_guide_and_hint_level_availability_without_hint_text()
    {
        using var doc = JsonDocument.Parse("""
        {
          "guide": {
            "background": "订单库被误删，需要恢复。",
            "prerequisites": ["了解 mysqldump"],
            "goals": ["完成一次逻辑备份与恢复"],
            "review": { "summary": "复盘小结", "reference": "参考要点", "pitfalls": ["忘记加 WHERE"] }
          },
          "checkpoints": [{
            "id": "c1", "title": "备份文件存在", "weight": 1,
            "guide": { "goal": "生成备份文件", "how": "在 /workspace/backup 下执行 mysqldump", "points": ["使用 --single-transaction"] },
            "hints": { "direction": "方向提示文本", "method": "方法提示文本", "answer": "答案文本" }
          }]
        }
        """);
        var (checkpoints, _) = ManifestProjector.Project(doc.RootElement);
        var guide = ManifestProjector.ProjectGuide(doc.RootElement);
        var cp = Assert.Single(checkpoints);
        Assert.Equal("生成备份文件", cp.Guide?.Goal);
        Assert.Contains("mysqldump", cp.Guide?.How);
        Assert.True(cp.HasHint);
        Assert.True(cp.HasDirectionHint);
        Assert.True(cp.HasMethodHint);
        Assert.True(cp.HasAnswerHint);
        Assert.True(guide.Enabled);
        Assert.Equal(["了解 mysqldump"], guide.Prerequisites);
        Assert.Equal(["完成一次逻辑备份与恢复"], guide.Goals);

        var json = System.Text.Json.JsonSerializer.Serialize(new { checkpoints, guide });
        Assert.DoesNotContain("方向提示文本", json);
        Assert.DoesNotContain("方法提示文本", json);
        Assert.DoesNotContain("答案文本", json);
        Assert.DoesNotContain("复盘小结", json);
        Assert.DoesNotContain("参考要点", json);
    }

    [Fact]
    public void Guide_can_be_disabled_and_missing_guide_is_disabled()
    {
        using var doc = JsonDocument.Parse("""{"guide":{"enabled":false,"goals":["g"]}}""");
        Assert.False(ManifestProjector.ProjectGuide(doc.RootElement).Enabled);
        using var empty = JsonDocument.Parse("{}");
        Assert.False(ManifestProjector.ProjectGuide(empty.RootElement).Enabled);
        Assert.Empty(ManifestProjector.ProjectGuide(empty.RootElement).Goals);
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

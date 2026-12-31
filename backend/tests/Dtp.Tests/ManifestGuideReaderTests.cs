using System.Text.Json;
using Dtp.Api.Attempts;

namespace Dtp.Tests;

public class ManifestGuideReaderTests
{
    [Fact]
    public void Legacy_hint_is_read_as_method_level()
    {
        using var doc = JsonDocument.Parse("""
        {"checkpoints":[{"id":"c1","title":"t","weight":1,"hint":"旧提示"}]}
        """);
        var cp = Assert.Single(ManifestCheckpointReader.Read(doc.RootElement));
        Assert.Equal("旧提示", cp.Hint);
        Assert.Equal("旧提示", cp.EffectiveHints.ForLevel("method"));
        Assert.True(cp.EffectiveHints.HasLevel("method"));
        Assert.False(cp.EffectiveHints.HasLevel("direction"));
        Assert.False(cp.EffectiveHints.HasLevel("answer"));
    }

    [Fact]
    public void Graded_hints_and_checkpoint_guide_are_read()
    {
        using var doc = JsonDocument.Parse("""
        {"checkpoints":[{
          "id":"c1","title":"t","weight":1,
          "hint":"旧提示",
          "hints":{"direction":"方向","method":"方法","answer":"答案"},
          "guide":{"goal":"目标","how":"做法","points":["要点1"," 要点2 "]}
        }]}
        """);
        var cp = Assert.Single(ManifestCheckpointReader.Read(doc.RootElement));
        Assert.Equal("方向", cp.EffectiveHints.ForLevel("direction"));
        Assert.Equal("方法", cp.EffectiveHints.ForLevel("method"));
        Assert.Equal("答案", cp.EffectiveHints.ForLevel("answer"));
        Assert.Equal("方法", cp.Hint);
        Assert.Equal("目标", cp.Guide?.Goal);
        Assert.Equal("做法", cp.Guide?.How);
        Assert.Equal(["要点1", "要点2"], cp.Guide!.Points);
    }

    [Fact]
    public void Task_guide_and_review_are_read()
    {
        using var doc = JsonDocument.Parse("""
        {
          "guide": {
            "background": "背景说明",
            "prerequisites": ["前置1"],
            "goals": ["目标1"],
            "review": {"summary": "总结", "reference": "参考", "pitfalls": ["坑1"]}
          }
        }
        """);
        var guide = ManifestGuideReader.ReadTaskGuide(doc.RootElement);
        Assert.True(guide.Enabled);
        Assert.Equal("背景说明", guide.Background);
        Assert.Equal(["前置1"], guide.Prerequisites);
        var review = ManifestGuideReader.ReadReview(doc.RootElement);
        Assert.NotNull(review);
        Assert.Equal("总结", review!.Summary);
        Assert.Equal("参考", review.Reference);
        Assert.Equal(["坑1"], review.Pitfalls);
    }

    [Fact]
    public void Missing_hints_and_review_are_null_or_empty()
    {
        using var doc = JsonDocument.Parse("""{"checkpoints":[{"id":"c1","title":"t","weight":1}]}""");
        var cp = Assert.Single(ManifestCheckpointReader.Read(doc.RootElement));
        Assert.False(cp.EffectiveHints.HasAny);
        Assert.Null(cp.Guide);
        Assert.Null(ManifestGuideReader.ReadReview(doc.RootElement));
    }

    [Theory]
    [InlineData("direction", "direction")]
    [InlineData("METHOD", "method")]
    [InlineData("answer", "answer")]
    [InlineData("unknown", "method")]
    [InlineData(null, "method")]
    public void Hint_level_normalization(string? input, string expected)
    {
        Assert.Equal(expected, HintSet.NormalizeLevel(input));
    }
}

using System.Text.Json;
using System.Text.Json.Nodes;
using Dtp.Shared.Tasks;

namespace Dtp.Tests;

public class ParamDeriverTests
{
    [Fact]
    public void Rand_matches_independently_computed_vector()
    {
        // python: sha256(0x12345678 big-endian || b"tableName:0")[:8] big-endian
        Assert.Equal(7246951493079616565UL, ParamDeriver.Rand(0x12345678, "tableName", 0));
        Assert.Equal(16934669182121579323UL, ParamDeriver.Rand(0x12345678, "tableName", 1));
    }

    [Fact]
    public void Rand_is_deterministic_per_seed_name_counter_and_order_independent()
    {
        Assert.Equal(ParamDeriver.Rand(42, "a", 0), ParamDeriver.Rand(42, "a", 0));
        Assert.NotEqual(ParamDeriver.Rand(42, "a", 0), ParamDeriver.Rand(43, "a", 0));
        Assert.NotEqual(ParamDeriver.Rand(42, "a", 0), ParamDeriver.Rand(42, "b", 0));
        Assert.NotEqual(ParamDeriver.Rand(42, "a", 0), ParamDeriver.Rand(42, "a", 1));
    }

    [Fact]
    public void Derive_int_respects_min_max_and_step()
    {
        using var doc = JsonDocument.Parse("""
        {"params":[
          {"name":"cnt","type":"int","min":100,"max":999},
          {"name":"stepOne","type":"int","min":0,"max":100,"step":10}
        ]}
        """);
        var derived = ParamDeriver.Derive(doc.RootElement, 0x12345678);
        Assert.Equal(665, derived["cnt"]!.GetValue<long>());
        var stepValue = derived["stepOne"]!.GetValue<long>();
        Assert.InRange(stepValue, 0, 100);
        Assert.Equal(0, stepValue % 10);
    }

    [Fact]
    public void Derive_choice_string_and_datetime()
    {
        using var doc = JsonDocument.Parse("""
        {"params":[
          {"name":"env","type":"choice","options":["dev","test","prod"]},
          {"name":"token","type":"string","length":12,"charset":"hex"},
          {"name":"lowerOnly","type":"string","length":6,"charset":"lower"},
          {"name":"when","type":"datetime","min":1704067200,"max":1735689599},
          {"name":"cust","type":"name","pattern":"^cust"}
        ]}
        """);
        var derived = ParamDeriver.Derive(doc.RootElement, 7);
        Assert.Contains(derived["env"]!.GetValue<string>(), new[] { "dev", "test", "prod" });
        var token = derived["token"]!.GetValue<string>();
        Assert.Equal(12, token.Length);
        Assert.Matches("^[0-9a-f]{12}$", token);
        Assert.Matches("^[a-z]{6}$", derived["lowerOnly"]!.GetValue<string>());
        Assert.Matches(@"^2024-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}Z$", derived["when"]!.GetValue<string>());
        Assert.StartsWith("cust_", derived["cust"]!.GetValue<string>());
    }

    [Fact]
    public void Derive_is_stable_for_same_seed_and_empty_when_no_params()
    {
        using var doc = JsonDocument.Parse("""{"params":[{"name":"x","type":"int","min":1,"max":1000000}]}""");
        var a = ParamDeriver.Derive(doc.RootElement, 99).ToJsonString();
        var b = ParamDeriver.Derive(doc.RootElement, 99).ToJsonString();
        Assert.Equal(a, b);
        var c = ParamDeriver.Derive(doc.RootElement, 100).ToJsonString();
        Assert.NotEqual(a, c);
        using var empty = JsonDocument.Parse("{}");
        Assert.Empty(ParamDeriver.Derive(empty.RootElement, 1));
    }
}

public class PlaceholderRendererTests
{
    private static Dictionary<string, JsonNode?> Params() => new()
    {
        ["tableName"] = JsonValue.Create("orders"),
        ["count"] = JsonValue.Create(528),
    };

    [Fact]
    public void Renders_param_file_and_truth_when_allowed()
    {
        var files = new Dictionary<string, string> { ["init/schema.sql"] = "CREATE TABLE orders(id INT);" };
        var truth = new Dictionary<string, JsonNode?> { ["orders.rowCount"] = JsonValue.Create(528) };
        var text = "SELECT COUNT(*) FROM ${param:tableName}; -- ${param:count} ${file:init/schema.sql} ${truth:orders.rowCount}";
        var result = PlaceholderRenderer.Render(text, Params(), files, truth, allowTruth: true);
        Assert.Equal("SELECT COUNT(*) FROM orders; -- 528 CREATE TABLE orders(id INT); 528", result);
    }

    [Fact]
    public void Truth_is_forbidden_outside_expectation_context()
    {
        var truth = new Dictionary<string, JsonNode?> { ["k"] = JsonValue.Create(1) };
        var ex = Assert.Throws<FormatException>(() =>
            PlaceholderRenderer.Render("SELECT ${truth:k}", Params(), null, truth, allowTruth: false));
        Assert.Contains("truth", ex.Message);
    }

    [Fact]
    public void Unknown_param_file_or_truth_throws()
    {
        Assert.Throws<FormatException>(() => PlaceholderRenderer.Render("${param:nope}", Params()));
        Assert.Throws<FormatException>(() => PlaceholderRenderer.Render("${file:nope.sql}", Params(), new Dictionary<string, string>()));
        Assert.Throws<FormatException>(() => PlaceholderRenderer.Render("${truth:nope}", Params(), null, new Dictionary<string, JsonNode?>(), allowTruth: true));
        Assert.Throws<FormatException>(() => PlaceholderRenderer.Render("${what:x}", Params()));
        Assert.Throws<FormatException>(() => PlaceholderRenderer.Render("${param:x", Params()));
    }

    [Fact]
    public void Plain_text_is_returned_unchanged()
    {
        Assert.Equal("SELECT 1", PlaceholderRenderer.Render("SELECT 1", Params()));
        Assert.Equal("", PlaceholderRenderer.Render("", Params()));
    }
}

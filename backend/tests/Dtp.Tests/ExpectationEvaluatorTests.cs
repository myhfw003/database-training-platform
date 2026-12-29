using System.Text.Json;
using Dtp.Shared.Completion;
using Dtp.Worker.Orchestration.Evaluation;

namespace Dtp.Tests;

public class ExpectationEvaluatorTests
{
    private static ExpectationResult Eval(string expectJson, string[] columns, params object?[][] rows)
    {
        using var doc = JsonDocument.Parse(expectJson);
        return ExpectationEvaluator.Evaluate(doc.RootElement, columns, rows);
    }

    private static readonly string[] One = ["c"];
    private static readonly string[] Two = ["a", "b"];

    [Theory]
    [InlineData("""{"operator":"equals","value":528}""", 528, true)]
    [InlineData("""{"operator":"equals","value":528}""", 528.0, true)]
    [InlineData("""{"operator":"equals","value":528}""", 528.0f, true)]
    [InlineData("""{"operator":"equals","value":"528"}""", 528, true)]
    [InlineData("""{"operator":"equals","value":"abc"}""", "abc", true)]
    [InlineData("""{"operator":"equals","value":"abc"}""", "ABC", false)]
    [InlineData("""{"operator":"equals","value":1}""", null, false)]
    [InlineData("""{"operator":"equals","value":null}""", null, false)]
    [InlineData("""{"operator":"notEquals","value":"x"}""", "y", true)]
    [InlineData("""{"operator":"notEquals","value":"x"}""", "x", false)]
    [InlineData("""{"operator":"notEquals","value":1}""", null, true)]
    [InlineData("""{"operator":"gte","value":100}""", 100, true)]
    [InlineData("""{"operator":"gte","value":100}""", 99, false)]
    [InlineData("""{"operator":"lte","value":10}""", "10", true)]
    [InlineData("""{"operator":"lte","value":10}""", "abc", false)]
    [InlineData("""{"operator":"in","value":["a","b"]}""", "b", true)]
    [InlineData("""{"operator":"in","value":["a","b"]}""", "c", false)]
    [InlineData("""{"operator":"matches","value":"^inv-\\d+$"}""", "inv-42", true)]
    [InlineData("""{"operator":"matches","value":"^inv-\\d+$"}""", "inv-x", false)]
    [InlineData("""{"operator":"isNull"}""", null, true)]
    [InlineData("""{"operator":"isNull"}""", 1, false)]
    [InlineData("""{"operator":"isNotNull"}""", 1, true)]
    [InlineData("""{"operator":"isNotNull"}""", null, false)]
    [InlineData("""{"operator":"empty"}""", "", false)]
    [InlineData("""{"operator":"empty"}""", "x", false)]
    [InlineData("""{"operator":"notEmpty"}""", "x", true)]
    public void Single_value_operators(string expectJson, object? actual, bool expected)
    {
        var result = Eval(expectJson, One, [actual]);
        Assert.Equal(expected, result.Met);
    }

    [Fact]
    public void Single_value_requires_exactly_one_row_and_one_column()
    {
        Assert.False(Eval("""{"operator":"equals","value":1}""", One).Met);
        Assert.False(Eval("""{"operator":"equals","value":1}""", One, [1], [1]).Met);
        Assert.False(Eval("""{"operator":"equals","value":1}""", Two, [1, 2]).Met);
    }

    [Fact]
    public void Empty_and_notEmpty_evaluate_result_set_size()
    {
        Assert.True(Eval("""{"operator":"empty"}""", One).Met);
        Assert.False(Eval("""{"operator":"notEmpty"}""", One).Met);
        Assert.True(Eval("""{"operator":"notEmpty"}""", One, [1]).Met);
        Assert.False(Eval("""{"operator":"empty"}""", One, [1]).Met);
    }

    [Fact]
    public void Rows_allRows_requires_every_row_to_match()
    {
        const string expect = """
            {"rows":{"mode":"allRows","matches":[{"operator":"equals","value":"a"},{"operator":"equals","value":1}]}}
            """;
        Assert.True(Eval(expect, Two, ["a", 1], ["a", 1]).Met);
        Assert.False(Eval(expect, Two, ["a", 1], ["b", 1]).Met);
        Assert.False(Eval(expect, Two).Met);
    }

    [Fact]
    public void Rows_containsRow_requires_at_least_one_matching_row()
    {
        const string expect = """
            {"rows":{"mode":"containsRow","matches":[{"operator":"equals","value":"a"},{"operator":"equals","value":1}]}}
            """;
        Assert.True(Eval(expect, Two, ["x", 9], ["a", 1]).Met);
        Assert.False(Eval(expect, Two, ["x", 9], ["a", 2]).Met);
    }

    [Fact]
    public void Rows_matches_length_must_equal_columns()
    {
        const string expect = """{"rows":{"mode":"allRows","matches":[{"operator":"equals","value":"a"}]}}""";
        Assert.False(Eval(expect, Two, ["a", 1]).Met);
    }

    [Fact]
    public void NotEquals_with_null_expected_means_not_null()
    {
        Assert.True(Eval("""{"operator":"notEquals","value":null}""", One, ["x"]).Met);
        Assert.False(Eval("""{"operator":"notEquals","value":null}""", One, new object?[] { null }).Met);
    }
}

public class ValidatorHelperTests
{
    [Theory]
    [InlineData("backup/*.sql", "backup/a.sql", true)]
    [InlineData("backup/*.sql", "backup/sub/a.sql", false)]
    [InlineData("backup/**/*.sql", "backup/a.sql", true)]
    [InlineData("backup/**/*.sql", "backup/x/y/a.sql", true)]
    [InlineData("**/*.csv", "data/orders.csv", true)]
    [InlineData("*.sql", "a.sql", true)]
    [InlineData("*.sql", "dir/a.sql", false)]
    [InlineData("/workspace/backup/*.sql", "backup/a.sql", false)] // 前缀在调用前已剥离，这里验证不匹配
    [InlineData("file?.txt", "file1.txt", true)]
    [InlineData("file?.txt", "file12.txt", false)]
    public void Glob_matcher(string pattern, string path, bool expected)
    {
        Assert.Equal(expected, GlobMatcher.IsMatch(pattern, path));
    }

    [Fact]
    public void Structural_compare_exact_and_subset_objects()
    {
        using var actual = JsonDocument.Parse("""{"name":"orders","columns":["id","total"],"pk":["id"]}""");
        using var subset = JsonDocument.Parse("""{"columns":["id","total"]}""");
        using var exactMissing = JsonDocument.Parse("""{"name":"orders","columns":["id","total"]}""");
        Assert.True(CheckpointValidators.StructuralEquals(actual.RootElement, subset.RootElement, true, "$", true));
        Assert.False(CheckpointValidators.StructuralEquals(actual.RootElement, exactMissing.RootElement, false, "$", false));
        Assert.True(CheckpointValidators.StructuralEquals(actual.RootElement, exactMissing.RootElement, true, "$", true));
        using var same = JsonDocument.Parse("""{"name":"orders","columns":["id","total"],"pk":["id"]}""");
        Assert.True(CheckpointValidators.StructuralEquals(actual.RootElement, same.RootElement, false, "$", false));
    }

    [Fact]
    public void Structural_compare_arrays_subset_preserves_order()
    {
        using var actual = JsonDocument.Parse("""{"columns":["id","total","created_at"]}""");
        using var subsetOrdered = JsonDocument.Parse("""{"columns":["id","total"]}""");
        using var subsetOutOfOrder = JsonDocument.Parse("""{"columns":["total","id"]}""");
        Assert.True(CheckpointValidators.StructuralEquals(actual.RootElement, subsetOrdered.RootElement, true, "$", true));
        Assert.False(CheckpointValidators.StructuralEquals(actual.RootElement, subsetOutOfOrder.RootElement, true, "$", true));
    }

    [Fact]
    public void Structural_compare_numbers_normalized()
    {
        using var actual = JsonDocument.Parse("""{"n":10}""");
        using var expected = JsonDocument.Parse("""{"n":10.0}""");
        Assert.True(CheckpointValidators.StructuralEquals(actual.RootElement, expected.RootElement, true, "$", true));
    }

    [Fact]
    public void Json_pointer_resolution()
    {
        using var doc = JsonDocument.Parse("""{"tables":[{"name":"orders","columns":[{"name":"id"}]}]}""");
        Assert.Equal("orders", CheckpointValidators.ResolveJsonPointer(doc.RootElement, "/tables/0/name")?.ToString());
        Assert.Equal("id", CheckpointValidators.ResolveJsonPointer(doc.RootElement, "/tables/0/columns/0/name")?.ToString());
        Assert.Null(CheckpointValidators.ResolveJsonPointer(doc.RootElement, "/tables/9/name"));
        Assert.Null(CheckpointValidators.ResolveJsonPointer(doc.RootElement, "no-slash"));
    }

    [Theory]
    [InlineData("tinyint", "tinyint(1)", "boolean")]
    [InlineData("tinyint", "tinyint(4)", "tinyint")]
    [InlineData("int", "int(11)", "integer")]
    [InlineData("bigint", "bigint", "bigint")]
    [InlineData("varchar", "varchar(64)", "varchar")]
    [InlineData("double", "double", "double")]
    [InlineData("datetime", "datetime", "datetime")]
    [InlineData("timestamp", "timestamp", "timestamp")]
    [InlineData("decimal", "decimal(10,2)", "decimal")]
    [InlineData("json", "json", "json")]
    public void Mysql_data_type_normalization(string dataType, string columnType, string expected)
    {
        Assert.Equal(expected, SchemaAssertValidator.NormalizeDataType(dataType, columnType));
    }

    [Theory]
    [InlineData("integer", "int4", "integer")]
    [InlineData("bigint", "int8", "bigint")]
    [InlineData("character varying", "varchar", "varchar")]
    [InlineData("text", "text", "text")]
    [InlineData("boolean", "bool", "boolean")]
    [InlineData("timestamp with time zone", "timestamptz", "timestamptz")]
    [InlineData("numeric", "numeric", "decimal")]
    public void Pg_data_type_normalization(string infoType, string udt, string expected)
    {
        Assert.Equal(expected, SchemaAssertValidator.NormalizePgDataType(infoType, udt));
    }
}

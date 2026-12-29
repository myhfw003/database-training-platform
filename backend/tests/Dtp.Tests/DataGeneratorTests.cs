using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Dtp.Worker.Orchestration.Generation;

namespace Dtp.Tests;

public class DataGeneratorTests
{
    private const string SeedYaml = """
        dataset: orders
        rows: 10
        truncateFirst: true
        table:
          name: orders
        columns:
          - name: id
            type: sequence
          - name: order_no
            type: string
            pattern: "ORD-{n:6}-{rand:hex:4}"
          - name: amount
            type: decimal
            min: 10.00
            max: 20.00
            scale: 2
          - name: status
            type: choice
            values: [pending, paid, cancelled]
            weights: [5, 3, 2]
          - name: created_at
            type: datetime
            min: "2026-01-01T00:00:00Z"
            max: "2026-01-02T00:00:00Z"
          - name: hot
            type: bool
            truePercent: 30
          - name: note
            type: text
            maxLength: 30
          - name: maybe
            type: int
            min: 1
            max: 10
            nullablePercent: 50
        """;

    [Fact]
    public void Yaml_parses_and_generates_deterministically()
    {
        var node = DataGenerator.ParseYaml(SeedYaml);
        var a = DataGenerator.Generate(node, 42);
        var b = DataGenerator.Generate(node, 42);
        var c = DataGenerator.Generate(node, 43);
        Assert.Equal("orders", a.Dataset);
        Assert.Equal("orders", a.Table);
        Assert.Equal(10, a.Rows.Count);
        Assert.Equal(8, a.Columns.Count);
        Assert.Equal(JsonSerializer.Serialize(a.Rows), JsonSerializer.Serialize(b.Rows));
        Assert.NotEqual(JsonSerializer.Serialize(a.Rows), JsonSerializer.Serialize(c.Rows));
        Assert.Equal(a.Truth.ToJsonString(), b.Truth.ToJsonString());
    }

    [Fact]
    public void Rows_have_expected_shapes_and_values()
    {
        var data = DataGenerator.Generate(DataGenerator.ParseYaml(SeedYaml), 7);
        for (var i = 0; i < data.Rows.Count; i++)
        {
            var row = data.Rows[i];
            Assert.Equal((long)(i + 1), row[0]);
            Assert.Matches(@"^ORD-\d{6}-[0-9a-f]{4}$", (string)row[1]!);
            Assert.InRange((decimal)row[2]!, 10.00m, 20.00m);
            Assert.Contains((string)row[3]!, new[] { "pending", "paid", "cancelled" });
            Assert.Matches(@"^\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}$", (string)row[4]!);
            var created = DateTimeOffset.Parse((string)row[4]!, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
            Assert.InRange(created, DateTimeOffset.Parse("2026-01-01T00:00:00Z"), DateTimeOffset.Parse("2026-01-02T00:00:00Z"));
            Assert.IsType<bool>(row[5]);
            Assert.True(((string)row[6]!).Length <= 30);
            if (row[7] is long n) Assert.InRange(n, 1, 10);
        }
    }

    [Fact]
    public void Truth_contains_row_count_aggregates_and_distinct()
    {
        var data = DataGenerator.Generate(DataGenerator.ParseYaml(SeedYaml), 42);
        var truth = data.Truth;
        Assert.Equal(10, (int)truth["orders.rowCount"]!);
        Assert.Equal(10, (int)truth["orders.agg.id.count"]!);
        Assert.Equal(55m, (decimal)truth["orders.agg.id.sum"]!);
        Assert.Equal(1m, (decimal)truth["orders.agg.id.min"]!);
        Assert.Equal(10m, (decimal)truth["orders.agg.id.max"]!);
        var sum = (decimal)truth["orders.agg.amount.sum"]!;
        var actualSum = data.Rows.Sum(r => (decimal)r[2]!);
        Assert.Equal(actualSum, sum);
        Assert.True((int)truth["orders.distinct.status"]! <= 3);
        Assert.Equal(10, (int)truth["orders.distinct.id"]!);
    }

    [Fact]
    public void Write_statements_quote_identifiers_and_escape_strings()
    {
        var data = DataGenerator.Generate(JsonNode.Parse("""
        {"dataset":"t","rows":2,"table":{"name":"my table"},"columns":[
          {"name":"id","type":"sequence"},
          {"name":"flag","type":"choice","values":["it's", null]},
          {"name":"ok","type":"bool","truePercent":0}
        ]}
        """)!, 1);
        var mysql = DataGenerator.BuildWriteStatements(data, mysql: true).ToList();
        Assert.Equal("TRUNCATE TABLE `my table`", mysql[0]);
        Assert.StartsWith("INSERT INTO `my table` (`id`, `flag`, `ok`) VALUES ", mysql[1]);
        Assert.Contains("(1, 'it''s', FALSE)", mysql[1]);
        var pg = DataGenerator.BuildWriteStatements(data, mysql: false).ToList();
        Assert.Equal("TRUNCATE TABLE \"my table\"", pg[0]);
        Assert.StartsWith("INSERT INTO \"my table\" (\"id\", \"flag\", \"ok\") VALUES ", pg[1]);
    }

    [Fact]
    public void Batches_split_rows()
    {
        var data = DataGenerator.Generate(DataGenerator.ParseYaml(SeedYaml), 1);
        var statements = DataGenerator.BuildWriteStatements(data, true, batchSize: 4).ToList();
        Assert.Equal(1 + 3, statements.Count); // TRUNCATE + ceil(10/4)
    }
}

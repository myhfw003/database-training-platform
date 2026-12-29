using System.IO.Compression;
using System.Text;
using Dtp.Api.Attempts;
using Dtp.Api.Packages;

namespace Dtp.Tests;

public class PackageValidatorTests
{
    private const string TaskYaml = """
        schemaVersion: 1
        id: demo-orders
        version: 1.0.0
        title: 示例实验
        summary: 演示任务包
        tags: [演示]
        difficulty: 2
        estimatedMinutes: 30
        db:
          engine: mysql
          image: mysql:8.4
        topology: single
        params:
          - name: tableName
            type: choice
            options: [orders, invoices]
        init:
          - role: primary
            files: [files/init/01-schema.sql]
        seedData:
          - role: primary
            file: files/seed/orders.yaml
            timeoutSeconds: 120
        checkpoints:
          - id: has-row
            title: 表中有数据
            weight: 1
            hint: "SELECT COUNT(*) FROM ${param:tableName}"
            validator:
              type: sqlAssert
              role: primary
              query: "SELECT COUNT(*) FROM ${param:tableName}"
              expect:
                operator: gte
                value: "${truth:orders.rowCount}"
        """;

    private static byte[] BuildZip(bool withYaml = true, bool withFiles = true, string? yaml = null, string prefix = "")
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            if (withYaml)
            {
                var e = zip.CreateEntry(prefix + "task.yaml");
                using var w = new StreamWriter(e.Open(), new UTF8Encoding(false));
                w.Write(yaml ?? TaskYaml);
            }
            if (withFiles)
            {
                var init = zip.CreateEntry(prefix + "files/init/01-schema.sql");
                using (var w = new StreamWriter(init.Open(), new UTF8Encoding(false))) w.Write("CREATE TABLE orders(id INT);");
                var seed = zip.CreateEntry(prefix + "files/seed/orders.yaml");
                using (var w = new StreamWriter(seed.Open(), new UTF8Encoding(false))) w.Write("dataset: orders\nrows: 1\ntable:\n  name: orders\ncolumns:\n  - name: id\n    type: sequence\n");
                var solution = zip.CreateEntry(prefix + "files/solution/answer.sql");
                using (var w = new StreamWriter(solution.Open(), new UTF8Encoding(false))) w.Write("SELECT 1;");
            }
        }
        return ms.ToArray();
    }

    private static ImageWhitelist Whitelist() => new(["mysql:8.4"]);

    [Fact]
    public void Valid_package_passes_with_root_and_nested_layout()
    {
        var root = PackageValidator.Validate(BuildZip(), Whitelist());
        Assert.True(root.Ok, string.Join("; ", root.Errors));
        Assert.Equal("demo-orders", root.TaskSlug);
        Assert.Equal("1.0.0", root.Version);
        Assert.NotNull(root.Manifest);
        Assert.Equal("mysql", root.Manifest!["db"]!["engine"]!.ToString());

        var nested = PackageValidator.Validate(BuildZip(prefix: "demo-orders/"), Whitelist());
        Assert.True(nested.Ok, string.Join("; ", nested.Errors));
    }

    [Fact]
    public void Missing_task_yaml_fails()
    {
        var result = PackageValidator.Validate(BuildZip(withYaml: false), Whitelist());
        Assert.False(result.Ok);
        Assert.Contains(result.Errors, e => e.Contains("task.yaml"));
    }

    [Fact]
    public void Not_a_zip_fails()
    {
        var result = PackageValidator.Validate(Encoding.UTF8.GetBytes("not a zip"), Whitelist());
        Assert.False(result.Ok);
        Assert.Contains(result.Errors, e => e.Contains("zip"));
    }

    [Theory]
    [InlineData("schemaVersion: 2", "schemaVersion")]
    [InlineData("id: BadId", "id 需为")]
    [InlineData("version: 1.0", "version 需为")]
    [InlineData("difficulty: 9", "difficulty")]
    [InlineData("estimatedMinutes: 0", "estimatedMinutes")]
    [InlineData("topology: k8s", "topology")]
    public void Invalid_field_values_fail(string replacement, string expectedFragment)
    {
        var lines = TaskYaml.Split('\n').ToList();
        var key = replacement.Split(':')[0];
        var idx = lines.FindIndex(l => l.TrimStart().StartsWith(key + ":"));
        Assert.True(idx >= 0, $"test yaml missing key {key}");
        lines[idx] = replacement;
        var result = PackageValidator.Validate(BuildZip(yaml: string.Join('\n', lines)), Whitelist());
        Assert.False(result.Ok);
        Assert.Contains(result.Errors, e => e.Contains(expectedFragment));
    }

    [Fact]
    public void Image_not_in_whitelist_fails()
    {
        var yaml = TaskYaml.Replace("mysql:8.4", "mysql:latest");
        var result = PackageValidator.Validate(BuildZip(yaml: yaml), Whitelist());
        Assert.False(result.Ok);
        Assert.Contains(result.Errors, e => e.Contains("白名单"));
    }

    [Fact]
    public void Missing_referenced_file_fails()
    {
        var result = PackageValidator.Validate(BuildZip(withFiles: false), Whitelist());
        Assert.False(result.Ok);
        Assert.Contains(result.Errors, e => e.Contains("引用的文件不存在"));
    }

    [Fact]
    public void Truth_placeholder_outside_validator_fails()
    {
        var yaml = TaskYaml.Replace("summary: 演示任务包", "summary: 共 ${truth:orders.rowCount} 行");
        var result = PackageValidator.Validate(BuildZip(yaml: yaml), Whitelist());
        Assert.False(result.Ok);
        Assert.Contains(result.Errors, e => e.Contains("truth"));
    }

    [Fact]
    public void Unknown_param_reference_fails()
    {
        var yaml = TaskYaml.Replace("${param:tableName}", "${param:missing}");
        var result = PackageValidator.Validate(BuildZip(yaml: yaml), Whitelist());
        Assert.False(result.Ok);
        Assert.Contains(result.Errors, e => e.Contains("未声明的参数"));
    }

    [Fact]
    public void Unknown_validator_type_and_zero_weight_fail()
    {
        var yaml = TaskYaml.Replace("type: sqlAssert", "type: magicCheck").Replace("weight: 1", "weight: 0");
        var result = PackageValidator.Validate(BuildZip(yaml: yaml), Whitelist());
        Assert.False(result.Ok);
        Assert.Contains(result.Errors, e => e.Contains("validator.type"));
        Assert.Contains(result.Errors, e => e.Contains("weight"));
    }

    [Fact]
    public void Empty_checkpoints_and_too_many_fail()
    {
        var yaml = TaskYaml[..TaskYaml.IndexOf("checkpoints:", StringComparison.Ordinal)] + "checkpoints: []\n";
        var result = PackageValidator.Validate(BuildZip(yaml: yaml), Whitelist());
        Assert.False(result.Ok);
        Assert.Contains(result.Errors, e => e.Contains("checkpoints"));
    }

    [Fact]
    public void Migration_topology_requires_roles_and_builtin_scripts_are_checked()
    {
        var missingRoles = TaskYaml
            .Replace("engine: mysql\n  image: mysql:8.4\n  topology: single", "engine: both\n  topology: migration")
            .Replace("topology: single", "topology: migration");
        var r1 = PackageValidator.Validate(BuildZip(yaml: missingRoles), Whitelist());
        Assert.False(r1.Ok);
        Assert.Contains(r1.Errors, e => e.Contains("migration 拓扑需要在 roles"));

        var withRoles = missingRoles.Replace("topology: migration",
            "topology: migration\nroles:\n  source:\n    engine: mysql\n    image: mysql:8.4\n  target:\n    engine: postgresql\n    image: postgres:18");
        var r2 = PackageValidator.Validate(BuildZip(yaml: withRoles), new ImageWhitelist(["mysql:8.4", "postgres:18"]));
        Assert.True(r2.Ok, string.Join("; ", r2.Errors));

        var badBuiltin = TaskYaml.Replace("checkpoints:",
            "topologySetup:\n  - role: primary\n    script: builtin:does-not-exist\ncheckpoints:");
        var r3 = PackageValidator.Validate(BuildZip(yaml: badBuiltin), Whitelist());
        Assert.False(r3.Ok);
        Assert.Contains(r3.Errors, e => e.Contains("未知内置拓扑脚本"));
    }

    [Fact]
    public void Injection_at_must_be_prep()
    {
        var block = "injections:\n  - faultId: BIZ-DELETE-NO-WHERE\n    at: post\n    role: primary\n";
        var yaml = TaskYaml.Replace("checkpoints:", block + "checkpoints:");
        var result = PackageValidator.Validate(BuildZip(yaml: yaml), Whitelist());
        Assert.False(result.Ok);
        Assert.Contains(result.Errors, e => e.Contains("at 只支持 prep"));

        var okYaml = TaskYaml.Replace("checkpoints:", block.Replace("at: post", "at: prep") + "checkpoints:");
        var ok = PackageValidator.Validate(BuildZip(yaml: okYaml), Whitelist());
        Assert.True(ok.Ok);
    }

    [Fact]
    public void Yaml_numbers_booleans_and_lists_convert()
    {
        var node = PackageValidator.YamlToJson("a: 1\nb: true\nc: [x, y]\nd: 1.5\n")!;
        Assert.Equal("1", node["a"]!.ToJsonString());
        Assert.Equal("true", node["b"]!.ToJsonString());
        Assert.Equal(2, node["c"]!.AsArray().Count);
        Assert.Equal("1.5", node["d"]!.ToJsonString());
    }
}

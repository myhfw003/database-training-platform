namespace Dtp.Api.Data;

/// <summary>元数据库的 schema 版本信息（03 §1 约定：迁移即真相）。</summary>
public sealed class SchemaMeta
{
    public string Key { get; set; } = "";
    public string Value { get; set; } = "";
    public DateTimeOffset UpdatedAt { get; set; }
}

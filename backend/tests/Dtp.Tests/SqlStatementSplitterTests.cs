using Dtp.Worker.Sql;

namespace Dtp.Tests;

public class SqlStatementSplitterTests
{
    [Fact]
    public void SplitsSimpleStatements()
    {
        var parts = SqlGateway.SplitSqlStatements("SELECT 1; SELECT 2;");
        Assert.Equal(["SELECT 1", "SELECT 2"], parts);
    }

    [Fact]
    public void IgnoresSemicolonInSingleQuotedString()
    {
        var parts = SqlGateway.SplitSqlStatements("SELECT 'a;b' AS x; SELECT 2");
        Assert.Equal(2, parts.Count);
        Assert.Equal("SELECT 'a;b' AS x", parts[0]);
    }

    [Fact]
    public void HandlesDoubledQuoteInString()
    {
        var parts = SqlGateway.SplitSqlStatements("SELECT 'it''s; ok'; SELECT 2");
        Assert.Equal(2, parts.Count);
    }

    [Fact]
    public void HandlesEscapeString()
    {
        var parts = SqlGateway.SplitSqlStatements(@"SELECT E'it\'s; ok'; SELECT 2");
        Assert.Equal(2, parts.Count);
    }

    [Fact]
    public void StripsLineCommentsAndDropsCommentOnlyTail()
    {
        var parts = SqlGateway.SplitSqlStatements("-- 注释; 里也有分号\nSELECT 1; -- 尾部注释");
        Assert.Single(parts);
        Assert.Equal("SELECT 1", parts[0]);
    }

    [Fact]
    public void HandlesNestedBlockComments()
    {
        var parts = SqlGateway.SplitSqlStatements("/* outer /* inner; */ still */ SELECT 1; SELECT 2");
        Assert.Equal(2, parts.Count);
    }

    [Fact]
    public void KeepsDollarQuotedBodyIntact()
    {
        var parts = SqlGateway.SplitSqlStatements("DO $body$ BEGIN PERFORM 1; END $body$; SELECT 2");
        Assert.Equal(2, parts.Count);
        Assert.Contains("PERFORM 1;", parts[0]);
    }

    [Fact]
    public void KeepsDoubleQuotedIdentifierWithSemicolon()
    {
        var parts = SqlGateway.SplitSqlStatements("SELECT 1 AS \"a;b\"; SELECT 2");
        Assert.Equal(2, parts.Count);
    }

    [Fact]
    public void SplitsAlterSystemFromFollowingSelect()
    {
        var sql = "-- 从库\nALTER SYSTEM RESET recovery_min_apply_delay;\nSELECT pg_reload_conf();\nSELECT COUNT(*) FROM orders;";
        var parts = SqlGateway.SplitSqlStatements(sql);
        Assert.Equal(3, parts.Count);
        Assert.StartsWith("ALTER SYSTEM RESET recovery_min_apply_delay", parts[0]);
        Assert.Equal("SELECT pg_reload_conf()", parts[1]);
    }

    [Fact]
    public void EmptyOrCommentOnlyReturnsNoStatements()
    {
        Assert.Empty(SqlGateway.SplitSqlStatements("   ; -- only comment\n;"));
    }
}

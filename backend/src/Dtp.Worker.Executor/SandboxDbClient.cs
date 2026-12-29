using System.Data.Common;
using MySqlConnector;
using Npgsql;

namespace Dtp.Worker.Executor;

public sealed record SandboxQueryResult(List<string> Columns, List<object?[]> Rows, int? RowsAffected);

public sealed class SandboxDbException(string message, string? nativeCode = null, bool isTimeout = false) : Exception(message)
{
    public string? NativeCode { get; } = nativeCode;
    public bool IsTimeout { get; } = isTimeout;
}

/// <summary>
/// 沙箱数据库直连（判定期只读事务，06 §2.2/§5）：每次判定使用短连接（Pooling=false），超时即取消。
/// </summary>
public sealed class SandboxDbClient
{
    public async Task<SandboxQueryResult> QueryReadOnlyAsync(
        SandboxRoleSession session, string sql, TimeSpan timeout, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        try
        {
            return session.Engine == "mysql"
                ? await MySqlQueryAsync(session, sql, readOnly: true, cts.Token)
                : await PostgresQueryAsync(session, sql, readOnly: true, cts.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new SandboxDbException("查询执行超时", "timeout", isTimeout: true);
        }
        catch (Exception ex) when (ex is MySqlException or NpgsqlException or InvalidOperationException or TimeoutException)
        {
            var code = ex switch
            {
                MySqlException m => m.Number.ToString(),
                NpgsqlException n => n.ErrorCode.ToString(),
                _ => null,
            };
            throw new SandboxDbException(ex.GetBaseException().Message, code);
        }
    }

    /// <summary>执行写操作（init SQL 等平台脚本），非只读、非查询。</summary>
    public async Task ExecuteAsync(SandboxRoleSession session, string sql, TimeSpan timeout, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        try
        {
            if (session.Engine == "mysql")
            {
                await using var conn = new MySqlConnection(MySqlBuilder(session).ConnectionString);
                await conn.OpenAsync(cts.Token);
                await using var cmd = new MySqlCommand(sql, conn) { CommandTimeout = Math.Max(1, (int)timeout.TotalSeconds) };
                await cmd.ExecuteNonQueryAsync(cts.Token);
            }
            else
            {
                await using var conn = new NpgsqlConnection(PgBuilder(session).ConnectionString);
                await conn.OpenAsync(cts.Token);
                await using var cmd = new NpgsqlCommand(sql, conn) { CommandTimeout = Math.Max(1, (int)timeout.TotalSeconds) };
                await cmd.ExecuteNonQueryAsync(cts.Token);
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new SandboxDbException("执行超时", "timeout", isTimeout: true);
        }
        catch (Exception ex) when (ex is MySqlException or NpgsqlException or InvalidOperationException or TimeoutException)
        {
            var code = ex switch
            {
                MySqlException m => m.Number.ToString(),
                NpgsqlException n => n.ErrorCode.ToString(),
                _ => null,
            };
            throw new SandboxDbException(ex.GetBaseException().Message, code);
        }
    }

    private static MySqlConnectionStringBuilder MySqlBuilder(SandboxRoleSession s) => new()
    {
        Server = s.IpAddress,
        Port = (uint)s.Port,
        UserID = s.RootUser,
        Password = s.RootPassword,
        Database = s.Database,
        ConnectionTimeout = 5,
        Pooling = false,
        AllowUserVariables = true,
    };

    private static NpgsqlConnectionStringBuilder PgBuilder(SandboxRoleSession s) => new()
    {
        Host = s.IpAddress,
        Port = s.Port,
        Username = s.RootUser,
        Password = s.RootPassword,
        Database = s.Database,
        Timeout = 5,
        Pooling = false,
    };

    private static async Task<SandboxQueryResult> MySqlQueryAsync(SandboxRoleSession session, string sql, bool readOnly, CancellationToken ct)
    {
        await using var conn = new MySqlConnection(MySqlBuilder(session).ConnectionString);
        await conn.OpenAsync(ct);
        if (readOnly) await ExecAsync(conn, "START TRANSACTION READ ONLY", ct);
        try
        {
            await using var cmd = new MySqlCommand(sql, conn) { CommandTimeout = 30 };
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            return await ReadAsync(reader, ct);
        }
        finally
        {
            if (readOnly)
            {
                try { await ExecAsync(conn, "ROLLBACK", CancellationToken.None); } catch { /* 连接释放 */ }
            }
        }
    }

    private static async Task<SandboxQueryResult> PostgresQueryAsync(SandboxRoleSession session, string sql, bool readOnly, CancellationToken ct)
    {
        await using var conn = new NpgsqlConnection(PgBuilder(session).ConnectionString);
        await conn.OpenAsync(ct);
        if (readOnly)
        {
            await ExecAsync(conn, "BEGIN", ct);
            await ExecAsync(conn, "SET TRANSACTION READ ONLY", ct);
        }
        try
        {
            await using var cmd = new NpgsqlCommand(sql, conn) { CommandTimeout = 30 };
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            return await ReadAsync(reader, ct);
        }
        finally
        {
            if (readOnly)
            {
                try { await ExecAsync(conn, "ROLLBACK", CancellationToken.None); } catch { /* 连接释放 */ }
            }
        }
    }

    private static async Task ExecAsync(DbConnection conn, string sql, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static async Task<SandboxQueryResult> ReadAsync(DbDataReader reader, CancellationToken ct)
    {
        var columns = new List<string>();
        for (var i = 0; i < reader.FieldCount; i++) columns.Add(reader.GetName(i));
        var rows = new List<object?[]>();
        while (await reader.ReadAsync(ct))
        {
            var values = new object?[reader.FieldCount];
            for (var i = 0; i < reader.FieldCount; i++)
            {
                values[i] = reader.IsDBNull(i) ? null : Normalize(reader.GetValue(i));
            }
            rows.Add(values);
        }
        int? affected = reader.RecordsAffected >= 0 ? reader.RecordsAffected : null;
        return new SandboxQueryResult(columns, rows, affected);
    }

    public static object? Normalize(object? value) => value switch
    {
        null => null,
        DBNull => null,
        DateTime dt => dt.ToString("yyyy-MM-ddTHH:mm:ss.fffffff"),
        DateTimeOffset dto => dto.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffffffZ"),
        DateOnly d => d.ToString("yyyy-MM-dd"),
        TimeOnly t => t.ToString("HH:mm:ss.fffffff"),
        TimeSpan ts => ts.ToString(),
        byte[] bytes => Convert.ToHexString(bytes).ToLowerInvariant(),
        Guid g => g.ToString(),
        char c => c.ToString(),
        Decimal d => d,
        _ => value,
    };
}

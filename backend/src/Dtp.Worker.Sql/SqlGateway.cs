using System.Diagnostics;
using System.Text.Json;
using Dtp.Shared.Internal;
using Dtp.Worker.Executor;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using MySqlConnector;
using Npgsql;

namespace Dtp.Worker.Sql;

/// <summary>
/// SQL 网关（02 §5.2、§11.3）：POST /sql/exec，HMAC 校验（只接受 API 调用）。
/// 直连沙箱数据库（凭据仅存在 Worker 内存会话），默认超时 30 秒、结果前 500 行、写审计。
/// 不引用编排命名空间（02 §3.3）。
/// </summary>
public static class SqlGateway
{
    private const int MaxRows = 500;
    private const int QueryTimeoutSeconds = 30;

    public static IApplicationBuilder UseSqlGateway(this IApplicationBuilder app) =>
        app.Use(async (ctx, next) =>
        {
            if (ctx.Request.Path.Equals("/sql/introspect", StringComparison.OrdinalIgnoreCase))
            {
                if (!HttpMethods.IsPost(ctx.Request.Method))
                {
                    await WriteErrorAsync(ctx, StatusCodes.Status405MethodNotAllowed, "method_not_allowed", "仅支持 POST");
                    return;
                }
                await HandleIntrospectAsync(ctx);
                return;
            }
            if (!ctx.Request.Path.Equals("/sql/exec", StringComparison.OrdinalIgnoreCase))
            {
                await next();
                return;
            }
            if (!HttpMethods.IsPost(ctx.Request.Method))
            {
                await WriteErrorAsync(ctx, StatusCodes.Status405MethodNotAllowed, "method_not_allowed", "仅支持 POST");
                return;
            }
            await HandleExecAsync(ctx);
        });

    private sealed record SqlExecRequest(long AttemptId, string? Role, string? Sql, long? UserId);

    private sealed record IntrospectRequest(long AttemptId, string? Role);

    private static async Task HandleIntrospectAsync(HttpContext ctx)
    {
        var logger = ctx.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("SqlGateway");
        var keys = ctx.RequestServices.GetRequiredService<InternalKeys>();
        var registry = ctx.RequestServices.GetRequiredService<SandboxRegistry>();
        var introspector = ctx.RequestServices.GetRequiredService<ErIntrospector>();

        byte[] body;
        using (var ms = new MemoryStream())
        {
            await ctx.Request.Body.CopyToAsync(ms, ctx.RequestAborted);
            body = ms.ToArray();
        }
        var timestamp = ctx.Request.Headers[InternalHmac.TimestampHeader].ToString();
        var signature = ctx.Request.Headers[InternalHmac.SignatureHeader].ToString();
        if (!InternalHmac.VerifySignature(keys.HmacKey, "POST", ctx.Request.Path, timestamp, DateTimeOffset.UtcNow.ToUnixTimeSeconds(), body, signature))
        {
            await WriteErrorAsync(ctx, StatusCodes.Status401Unauthorized, "invalid_signature", "内部请求签名无效");
            return;
        }
        IntrospectRequest? req;
        try
        {
            req = JsonSerializer.Deserialize<IntrospectRequest>(body, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        }
        catch (JsonException)
        {
            await WriteErrorAsync(ctx, StatusCodes.Status400BadRequest, "invalid_request", "请求体无法解析");
            return;
        }
        if (req is null || req.AttemptId <= 0)
        {
            await WriteErrorAsync(ctx, StatusCodes.Status400BadRequest, "invalid_request", "缺少 attemptId");
            return;
        }
        var role = string.IsNullOrWhiteSpace(req.Role) ? "primary" : req.Role.Trim();
        if (!registry.TryGetRole(req.AttemptId, role, out var session))
        {
            await WriteErrorAsync(ctx, StatusCodes.Status409Conflict, "sandbox_unavailable", "沙箱会话不存在（服务重启或环境已销毁），请重新开始实验");
            return;
        }
        try
        {
            var model = await introspector.IntrospectAsync(session, ctx.RequestAborted);
            ctx.Response.ContentType = "application/json; charset=utf-8";
            await ctx.Response.WriteAsJsonAsync(new { ok = true, model });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "introspect failed for attempt {AttemptId}", req.AttemptId);
            ctx.Response.ContentType = "application/json; charset=utf-8";
            await ctx.Response.WriteAsJsonAsync(new { ok = false, error = new { code = "introspect_failed", message = ex.GetBaseException().Message } });
        }
    }

    private static async Task HandleExecAsync(HttpContext ctx)
    {
        var logger = ctx.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("SqlGateway");
        var keys = ctx.RequestServices.GetRequiredService<InternalKeys>();
        var registry = ctx.RequestServices.GetRequiredService<SandboxRegistry>();
        var store = ctx.RequestServices.GetRequiredService<WorkerStore>();

        byte[] body;
        using (var ms = new MemoryStream())
        {
            await ctx.Request.Body.CopyToAsync(ms, ctx.RequestAborted);
            body = ms.ToArray();
        }
        var timestamp = ctx.Request.Headers[InternalHmac.TimestampHeader].ToString();
        var signature = ctx.Request.Headers[InternalHmac.SignatureHeader].ToString();
        if (!InternalHmac.VerifySignature(keys.HmacKey, "POST", ctx.Request.Path, timestamp, DateTimeOffset.UtcNow.ToUnixTimeSeconds(), body, signature))
        {
            await WriteErrorAsync(ctx, StatusCodes.Status401Unauthorized, "invalid_signature", "内部请求签名无效");
            return;
        }

        SqlExecRequest? req;
        try
        {
            req = JsonSerializer.Deserialize<SqlExecRequest>(body, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        }
        catch (JsonException)
        {
            await WriteErrorAsync(ctx, StatusCodes.Status400BadRequest, "invalid_request", "请求体无法解析");
            return;
        }
        if (req is null || req.AttemptId <= 0 || string.IsNullOrWhiteSpace(req.Sql))
        {
            await WriteErrorAsync(ctx, StatusCodes.Status400BadRequest, "invalid_request", "缺少 attemptId 或 SQL");
            return;
        }
        var role = string.IsNullOrWhiteSpace(req.Role) ? "primary" : req.Role.Trim();
        if (!registry.TryGetRole(req.AttemptId, role, out var session))
        {
            await WriteErrorAsync(ctx, StatusCodes.Status409Conflict, "sandbox_unavailable", "沙箱会话不存在（服务重启或环境已销毁），请重新开始实验");
            return;
        }

        var idleTimeout = await store.GetIdleTimeoutSecondsAsync(req.AttemptId, ctx.RequestAborted);
        await store.ActivateIfReadyAsync(req.AttemptId, req.UserId, "sql_execute", idleTimeout, ctx.RequestAborted);

        var sw = Stopwatch.StartNew();
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(QueryTimeoutSeconds));

        SqlExecutionResult result;
        try
        {
            result = session.Engine == "mysql"
                ? await ExecuteMySqlAsync(session, req.Sql, timeoutCts.Token)
                : await ExecutePostgresAsync(session, req.Sql, timeoutCts.Token);
        }
        catch (OperationCanceledException) when (!ctx.RequestAborted.IsCancellationRequested)
        {
            result = SqlExecutionResult.Fail("timeout", $"执行超时（{QueryTimeoutSeconds} 秒），已取消", null);
        }
        catch (Exception ex) when (ex is MySqlException or NpgsqlException or InvalidOperationException)
        {
            string? native = ex is MySqlException my ? my.Number.ToString() : ex is NpgsqlException npg ? npg.ErrorCode.ToString() : null;
            result = SqlExecutionResult.Fail("sql_error", ex.Message, native);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "unexpected sql error for attempt {AttemptId}", req.AttemptId);
            result = SqlExecutionResult.Fail("sql_error", ex.GetBaseException().Message, null);
        }
        sw.Stop();

        await store.TouchActivityAsync(req.AttemptId, CancellationToken.None);
        if (result.Ok)
        {
            await store.InsertAuditAsync(req.AttemptId, "sql_workbench", role, req.Sql, 0, (int)sw.ElapsedMilliseconds,
                result.RowsAffected, result.Truncated, null, CancellationToken.None);
        }
        else
        {
            await store.InsertAuditAsync(req.AttemptId, "sql_workbench", role, req.Sql, 1, (int)sw.ElapsedMilliseconds,
                null, false, $"{result.ErrorCode}: {result.ErrorMessage}", CancellationToken.None);
        }

        ctx.Response.ContentType = "application/json; charset=utf-8";
        await ctx.Response.WriteAsJsonAsync(new
        {
            ok = result.Ok,
            columns = result.Columns,
            rows = result.Rows,
            rowCount = result.Rows.Count,
            truncated = result.Truncated,
            rowsAffected = result.RowsAffected,
            durationMs = sw.ElapsedMilliseconds,
            error = result.Ok ? null : new { code = result.ErrorCode, message = result.ErrorMessage, nativeCode = result.NativeCode },
        });
    }

    private sealed record ColumnInfo(string Name, string Type);

    private sealed class SqlExecutionResult
    {
        public bool Ok { get; init; }
        public List<ColumnInfo> Columns { get; init; } = [];
        public List<object?[]> Rows { get; init; } = [];
        public bool Truncated { get; init; }
        public int? RowsAffected { get; init; }
        public string? ErrorCode { get; init; }
        public string? ErrorMessage { get; init; }
        public string? NativeCode { get; init; }

        public static SqlExecutionResult Fail(string code, string message, string? native) =>
            new() { Ok = false, ErrorCode = code, ErrorMessage = message, NativeCode = native };
    }

    private static async Task<SqlExecutionResult> ExecuteMySqlAsync(SandboxRoleSession session, string sql, CancellationToken ct)
    {
        var csb = new MySqlConnectionStringBuilder
        {
            Server = session.IpAddress,
            Port = (uint)session.Port,
            UserID = session.RootUser,
            Password = session.RootPassword,
            Database = session.Database,
            ConnectionTimeout = 5,
            Pooling = false,
            AllowUserVariables = true,
        };
        await using var conn = new MySqlConnection(csb.ConnectionString);
        await conn.OpenAsync(ct);
        await using var cmd = new MySqlCommand(sql, conn) { CommandTimeout = QueryTimeoutSeconds };
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        return await ReadReaderAsync(reader, ct);
    }

    private static async Task<SqlExecutionResult> ExecutePostgresAsync(SandboxRoleSession session, string sql, CancellationToken ct)
    {
        var csb = new NpgsqlConnectionStringBuilder
        {
            Host = session.IpAddress,
            Port = session.Port,
            Username = session.RootUser,
            Password = session.RootPassword,
            Database = session.Database,
            Timeout = 5,
            CommandTimeout = QueryTimeoutSeconds,
            Pooling = false,
        };
        await using var conn = new NpgsqlConnection(csb.ConnectionString);
        await conn.OpenAsync(ct);
        // PostgreSQL 多语句批次会隐式包在一个事务块里，导致 ALTER SYSTEM 等语句报 “cannot run inside a transaction block”；
        // 按顶层分号拆成独立语句逐条执行（与 psql 一致，每条自动提交），返回最后一个带结果列的语句结果。
        var statements = SplitSqlStatements(sql);
        if (statements.Count == 0)
        {
            return new SqlExecutionResult { Ok = true };
        }
        SqlExecutionResult? lastWithColumns = null;
        SqlExecutionResult? last = null;
        var totalAffected = 0;
        var anyAffected = false;
        foreach (var stmt in statements)
        {
            await using var cmd = new NpgsqlCommand(stmt, conn) { CommandTimeout = QueryTimeoutSeconds };
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            var r = await ReadReaderAsync(reader, ct);
            last = r;
            if (r.Columns.Count > 0) lastWithColumns = r;
            if (r.RowsAffected is { } affected)
            {
                totalAffected += affected;
                anyAffected = true;
            }
        }
        var chosen = last ?? new SqlExecutionResult { Ok = true };
        var shown = chosen.Columns.Count > 0 ? chosen : (lastWithColumns ?? chosen);
        return new SqlExecutionResult
        {
            Ok = true,
            Columns = shown.Columns,
            Rows = shown.Rows,
            Truncated = shown.Truncated,
            RowsAffected = shown.Columns.Count > 0 ? shown.RowsAffected : (anyAffected ? totalAffected : null),
        };
    }

    /// <summary>
    /// 按顶层分号切分 PostgreSQL SQL 脚本：忽略单引号字符串（含 E'' 转义）、双引号标识符、行注释、块注释（支持嵌套）与美元引号块。
    /// </summary>
    public static List<string> SplitSqlStatements(string sql)
    {
        var result = new List<string>();
        var sb = new System.Text.StringBuilder();
        var i = 0;
        var n = sql.Length;
        while (i < n)
        {
            var c = sql[i];
            if (c == '-' && i + 1 < n && sql[i + 1] == '-')
            {
                while (i < n && sql[i] != '\n') i++;
                sb.Append('\n');
                continue;
            }
            if (c == '/' && i + 1 < n && sql[i + 1] == '*')
            {
                var depth = 1;
                i += 2;
                while (i < n && depth > 0)
                {
                    if (sql[i] == '/' && i + 1 < n && sql[i + 1] == '*') { depth++; i += 2; }
                    else if (sql[i] == '*' && i + 1 < n && sql[i + 1] == '/') { depth--; i += 2; }
                    else i++;
                }
                sb.Append(' ');
                continue;
            }
            if (c == '\'')
            {
                var escape = sb.Length > 0 && (sb[^1] == 'E' || sb[^1] == 'e')
                             && (sb.Length == 1 || !(char.IsLetterOrDigit(sb[^2]) || sb[^2] == '_'));
                sb.Append(c);
                i++;
                while (i < n)
                {
                    if (escape && sql[i] == '\\' && i + 1 < n)
                    {
                        sb.Append(sql[i]).Append(sql[i + 1]);
                        i += 2;
                        continue;
                    }
                    sb.Append(sql[i]);
                    if (sql[i] == '\'')
                    {
                        if (i + 1 < n && sql[i + 1] == '\'') { sb.Append(sql[i + 1]); i += 2; continue; }
                        i++;
                        break;
                    }
                    i++;
                }
                continue;
            }
            if (c == '"')
            {
                sb.Append(c);
                i++;
                while (i < n)
                {
                    sb.Append(sql[i]);
                    if (sql[i] == '"')
                    {
                        if (i + 1 < n && sql[i + 1] == '"') { sb.Append(sql[i + 1]); i += 2; continue; }
                        i++;
                        break;
                    }
                    i++;
                }
                continue;
            }
            if (c == '$')
            {
                var j = i + 1;
                while (j < n && (char.IsLetterOrDigit(sql[j]) || sql[j] == '_')) j++;
                if (j < n && sql[j] == '$')
                {
                    var tag = sql.Substring(i, j - i + 1);
                    var close = sql.IndexOf(tag, j + 1, StringComparison.Ordinal);
                    if (close >= 0)
                    {
                        sb.Append(sql, i, close + tag.Length - i);
                        i = close + tag.Length;
                        continue;
                    }
                }
                sb.Append(c);
                i++;
                continue;
            }
            if (c == ';')
            {
                var stmt = sb.ToString().Trim();
                if (stmt.Length > 0) result.Add(stmt);
                sb.Clear();
                i++;
                continue;
            }
            sb.Append(c);
            i++;
        }
        var tail = sb.ToString().Trim();
        if (tail.Length > 0) result.Add(tail);
        return result;
    }

    private static async Task<SqlExecutionResult> ReadReaderAsync(System.Data.Common.DbDataReader reader, CancellationToken ct)
    {
        var columns = new List<ColumnInfo>();
        for (var i = 0; i < reader.FieldCount; i++)
        {
            columns.Add(new ColumnInfo(reader.GetName(i), reader.GetDataTypeName(i)));
        }

        var rows = new List<object?[]>();
        var truncated = false;
        while (await reader.ReadAsync(ct))
        {
            if (rows.Count >= MaxRows)
            {
                truncated = true;
                break;
            }
            var values = new object?[reader.FieldCount];
            for (var i = 0; i < reader.FieldCount; i++)
            {
                values[i] = reader.IsDBNull(i) ? null : Normalize(reader.GetValue(i));
            }
            rows.Add(values);
        }

        int? affected = reader.RecordsAffected >= 0 ? reader.RecordsAffected : null;
        return new SqlExecutionResult
        {
            Ok = true,
            Columns = columns,
            Rows = rows,
            Truncated = truncated,
            RowsAffected = affected,
        };
    }

    private static object? Normalize(object value) => value switch
    {
        DBNull => null,
        DateTime dt => dt.ToString("O"),
        DateTimeOffset dto => dto.ToString("O"),
        DateOnly d => d.ToString("yyyy-MM-dd"),
        TimeOnly t => t.ToString("HH:mm:ss.fffffff"),
        TimeSpan ts => ts.ToString(),
        byte[] bytes => Convert.ToBase64String(bytes),
        Guid g => g.ToString(),
        char c => c.ToString(),
        _ => value,
    };

    private static async Task WriteErrorAsync(HttpContext ctx, int status, string errorCode, string message)
    {
        ctx.Response.StatusCode = status;
        ctx.Response.ContentType = "application/json; charset=utf-8";
        await ctx.Response.WriteAsJsonAsync(new { errorCode, message });
    }
}

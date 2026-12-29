using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using Dtp.Shared.Internal;
using Dtp.Worker.Executor;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Dtp.Worker.Terminal;

/// <summary>
/// 终端网关（02 §5.1、§11.2）：/terminal/ws?ticket=...&amp;role=...
/// 一次性 ticket 校验（30 秒）→ 内存会话查容器 → docker exec PTY 双向转发；输入按行写审计。
/// 不引用编排命名空间（02 §3.3）。
/// </summary>
public static class TerminalGateway
{
    private static readonly ConcurrentDictionary<string, DateTimeOffset> UsedJtis = new();

    public static IApplicationBuilder UseTerminalGateway(this IApplicationBuilder app) =>
        app.Use(async (ctx, next) =>
        {
            if (!ctx.Request.Path.Equals("/terminal/ws", StringComparison.OrdinalIgnoreCase))
            {
                await next();
                return;
            }
            await HandleAsync(ctx);
        });

    private static async Task HandleAsync(HttpContext ctx)
    {
        var logger = ctx.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("TerminalGateway");
        var tickets = ctx.RequestServices.GetRequiredService<TerminalTicketService>();
        var registry = ctx.RequestServices.GetRequiredService<SandboxRegistry>();
        var store = ctx.RequestServices.GetRequiredService<WorkerStore>();
        var docker = ctx.RequestServices.GetRequiredService<DockerSandboxClient>();

        if (!ctx.WebSockets.IsWebSocketRequest)
        {
            await WriteErrorAsync(ctx, StatusCodes.Status400BadRequest, "websocket_required", "需要 WebSocket 连接");
            return;
        }

        var ticket = ctx.Request.Query["ticket"].ToString();
        var role = ctx.Request.Query["role"].ToString();
        var now = DateTimeOffset.UtcNow;
        if (!tickets.TryValidate(ticket, now, out var claims))
        {
            await WriteErrorAsync(ctx, StatusCodes.Status401Unauthorized, "invalid_ticket", "终端票据无效或已过期");
            return;
        }
        if (!string.Equals(claims.Role, role, StringComparison.Ordinal))
        {
            await WriteErrorAsync(ctx, StatusCodes.Status403Forbidden, "ticket_role_mismatch", "票据与角色不匹配");
            return;
        }
        if (!TryConsumeJti(claims.Jti, now))
        {
            await WriteErrorAsync(ctx, StatusCodes.Status401Unauthorized, "ticket_used", "终端票据已被使用，请重新申请");
            return;
        }
        if (!await store.IsOperationalAsync(claims.AttemptId, ctx.RequestAborted))
        {
            await WriteErrorAsync(ctx, StatusCodes.Status409Conflict, "attempt_not_ready", "实验尚未就绪或已经结束");
            return;
        }
        if (!registry.TryGetRole(claims.AttemptId, claims.Role, out var session))
        {
            await WriteErrorAsync(ctx, StatusCodes.Status409Conflict, "sandbox_unavailable", "沙箱会话不存在（服务重启或环境已销毁），请重新开始实验");
            return;
        }

        using var ws = await ctx.WebSockets.AcceptWebSocketAsync();
        var ct = ctx.RequestAborted;
        string execId;
        Docker.DotNet.MultiplexedStream stream;
        try
        {
            (execId, stream) = await docker.StartShellExecAsync(session.ContainerId, ct);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "failed to start shell exec for attempt {AttemptId}", claims.AttemptId);
            await CloseQuietlyAsync(ws, "1011 沙箱终端启动失败");
            return;
        }

        using (stream)
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var inputBuffer = new StringBuilder();
            var toWs = PumpToWebSocketAsync(stream, ws, cts.Token);
            var fromWs = PumpFromWebSocketAsync(ws, stream, docker, execId, claims, inputBuffer, store, logger, cts.Token);
            await Task.WhenAny(toWs, fromWs);
            cts.Cancel();
            try
            {
                await Task.WhenAll(toWs, fromWs);
            }
            catch (Exception ex) when (ex is OperationCanceledException or System.Net.WebSockets.WebSocketException or ObjectDisposedException)
            {
                // 连接关闭
            }
            catch (Exception ex)
            {
                logger.LogDebug(ex, "terminal session for attempt {AttemptId} ended with error", claims.AttemptId);
            }
            await FlushAuditBufferAsync(store, claims, inputBuffer, logger);
            await CloseQuietlyAsync(ws, "1000 终端会话结束");
        }
    }

    private static async Task PumpToWebSocketAsync(
        Docker.DotNet.MultiplexedStream stream,
        System.Net.WebSockets.WebSocket ws,
        CancellationToken ct)
    {
        var buffer = new byte[8192];
        while (!ct.IsCancellationRequested)
        {
            var result = await stream.ReadOutputAsync(buffer, 0, buffer.Length, ct);
            if (result.EOF || result.Count == 0) break;
            var text = Encoding.UTF8.GetString(buffer, 0, result.Count);
            await ws.SendAsync(Encoding.UTF8.GetBytes(text), System.Net.WebSockets.WebSocketMessageType.Text, true, ct);
        }
    }

    private static async Task PumpFromWebSocketAsync(
        System.Net.WebSockets.WebSocket ws,
        Docker.DotNet.MultiplexedStream stream,
        DockerSandboxClient docker,
        string execId,
        TerminalTicketClaims claims,
        StringBuilder inputBuffer,
        WorkerStore store,
        ILogger logger,
        CancellationToken ct)
    {
        var buffer = new byte[8192];
        while (!ct.IsCancellationRequested && ws.State == System.Net.WebSockets.WebSocketState.Open)
        {
            var result = await ws.ReceiveAsync(buffer, ct);
            if (result.MessageType == System.Net.WebSockets.WebSocketMessageType.Close) break;
            if (result.Count == 0) continue;

            if (result.MessageType == System.Net.WebSockets.WebSocketMessageType.Text)
            {
                var text = Encoding.UTF8.GetString(buffer, 0, result.Count);
                if (TryParseResize(text, out var cols, out var rows))
                {
                    try
                    {
                        await docker.ResizeExecAsync(execId, cols, rows, ct);
                    }
                    catch (Exception ex)
                    {
                        logger.LogDebug(ex, "resize exec failed");
                    }
                    continue;
                }
                await stream.WriteAsync(buffer, 0, result.Count, ct);
                await AppendInputAsync(store, claims, inputBuffer, text, logger);
            }
            else
            {
                await stream.WriteAsync(buffer, 0, result.Count, ct);
            }
        }
        stream.CloseWrite();
    }

    private static bool TryParseResize(string text, out uint cols, out uint rows)
    {
        cols = 0;
        rows = 0;
        var trimmed = text.Trim();
        if (!trimmed.StartsWith('{')) return false;
        try
        {
            using var doc = JsonDocument.Parse(trimmed);
            if (doc.RootElement.TryGetProperty("type", out var type) && type.GetString() == "resize"
                && doc.RootElement.TryGetProperty("cols", out var c) && c.TryGetUInt32(out var col)
                && doc.RootElement.TryGetProperty("rows", out var r) && r.TryGetUInt32(out var row))
            {
                cols = col;
                rows = row;
                return true;
            }
        }
        catch (JsonException)
        {
            // 不是控制消息，按普通输入处理
        }
        return false;
    }

    private static async Task AppendInputAsync(
        WorkerStore store, TerminalTicketClaims claims, StringBuilder buffer, string text, ILogger logger)
    {
        buffer.Append(text);
        while (true)
        {
            var newline = IndexOfNewline(buffer);
            if (newline < 0) return;
            var line = buffer.ToString(0, newline).TrimEnd('\r');
            buffer.Remove(0, newline + 1);
            if (string.IsNullOrWhiteSpace(line)) continue;
            await WriteAuditAsync(store, claims, line, logger);
        }
    }

    private static async Task FlushAuditBufferAsync(
        WorkerStore store, TerminalTicketClaims claims, StringBuilder buffer, ILogger logger)
    {
        if (buffer.Length == 0) return;
        var line = buffer.ToString().TrimEnd('\r', '\n');
        buffer.Clear();
        if (!string.IsNullOrWhiteSpace(line))
        {
            await WriteAuditAsync(store, claims, line, logger);
        }
    }

    private static async Task WriteAuditAsync(WorkerStore store, TerminalTicketClaims claims, string line, ILogger logger)
    {
        try
        {
            await store.InsertAuditAsync(claims.AttemptId, "terminal", claims.Role, line, null, 0, null, false, null, CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "failed to write terminal audit for attempt {AttemptId}", claims.AttemptId);
        }
    }

    private static int IndexOfNewline(StringBuilder sb)
    {
        for (var i = 0; i < sb.Length; i++)
        {
            if (sb[i] == '\n') return i;
        }
        return -1;
    }

    private static bool TryConsumeJti(string jti, DateTimeOffset now)
    {
        if (string.IsNullOrEmpty(jti)) return false;
        foreach (var kv in UsedJtis)
        {
            if (kv.Value < now) UsedJtis.TryRemove(kv.Key, out _);
        }
        return UsedJtis.TryAdd(jti, now.AddMinutes(5));
    }

    private static async Task WriteErrorAsync(HttpContext ctx, int status, string errorCode, string message)
    {
        ctx.Response.StatusCode = status;
        ctx.Response.ContentType = "application/json; charset=utf-8";
        await ctx.Response.WriteAsync(JsonSerializer.Serialize(new { errorCode, message }));
    }

    private static async Task CloseQuietlyAsync(System.Net.WebSockets.WebSocket ws, string description)
    {
        try
        {
            if (ws.State is System.Net.WebSockets.WebSocketState.Open or System.Net.WebSockets.WebSocketState.CloseReceived)
            {
                await ws.CloseAsync(System.Net.WebSockets.WebSocketCloseStatus.NormalClosure, description, CancellationToken.None);
            }
        }
        catch
        {
            // 忽略
        }
    }
}

using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Dtp.Shared.Internal;

namespace Dtp.Api.Attempts;

/// <summary>API → Worker 的内部 HTTP 调用（HMAC 签名，02 §1.3）。</summary>
public sealed class WorkerSqlClient(HttpClient http, InternalKeys keys)
{
    private const string SqlExecPath = "/sql/exec";
    private const string IntrospectPath = "/sql/introspect";

    public async Task<(int StatusCode, string Body)> PostSqlExecAsync(
        long attemptId, string role, string sql, long userId, CancellationToken ct)
    {
        var json = JsonSerializer.Serialize(new { attemptId, role, sql, userId });
        var body = Encoding.UTF8.GetBytes(json);
        var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();
        using var request = new HttpRequestMessage(HttpMethod.Post, SqlExecPath)
        {
            Content = new ByteArrayContent(body),
        };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        request.Headers.Add(InternalHmac.TimestampHeader, timestamp);
        request.Headers.Add(InternalHmac.SignatureHeader, InternalHmac.Sign(keys.HmacKey, "POST", SqlExecPath, timestamp, body));

        using var resp = await http.SendAsync(request, ct);
        var text = await resp.Content.ReadAsStringAsync(ct);
        return ((int)resp.StatusCode, text);
    }

    public async Task<(int StatusCode, string Body)> PostContainerControlAsync(
        long attemptId, string role, string action, CancellationToken ct)
    {
        var path = $"/internal/attempts/{attemptId}/containers/{role}/{action}";
        var body = Encoding.UTF8.GetBytes("{}");
        var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();
        using var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = new ByteArrayContent(body),
        };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        request.Headers.Add(InternalHmac.TimestampHeader, timestamp);
        request.Headers.Add(InternalHmac.SignatureHeader, InternalHmac.Sign(keys.HmacKey, "POST", path, timestamp, body));

        using var resp = await http.SendAsync(request, ct);
        var text = await resp.Content.ReadAsStringAsync(ct);
        return ((int)resp.StatusCode, text);
    }

    public async Task<(int StatusCode, string Body)> PostIntrospectAsync(long attemptId, string role, CancellationToken ct)
    {
        var json = JsonSerializer.Serialize(new { attemptId, role });
        var body = Encoding.UTF8.GetBytes(json);
        var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();
        using var request = new HttpRequestMessage(HttpMethod.Post, IntrospectPath)
        {
            Content = new ByteArrayContent(body),
        };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        request.Headers.Add(InternalHmac.TimestampHeader, timestamp);
        request.Headers.Add(InternalHmac.SignatureHeader, InternalHmac.Sign(keys.HmacKey, "POST", IntrospectPath, timestamp, body));

        using var resp = await http.SendAsync(request, ct);
        var text = await resp.Content.ReadAsStringAsync(ct);
        return ((int)resp.StatusCode, text);
    }
}

using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Dtp.Shared.Internal;

namespace Dtp.Worker.Orchestration;

/// <summary>Worker → API 内部事件上报（`POST /internal/attempts/{id}/events`，HMAC 签名）。</summary>
public sealed class InternalEventClient(HttpClient http, InternalKeys keys)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<bool> SendAsync(long attemptId, AttemptEventRequest evt, CancellationToken ct)
    {
        var path = $"/internal/attempts/{attemptId}/events";
        var body = JsonSerializer.SerializeToUtf8Bytes(evt, JsonOptions);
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
        if (!resp.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"API internal event failed: HTTP {(int)resp.StatusCode} {text}");
        }
        using var doc = JsonDocument.Parse(text);
        return doc.RootElement.TryGetProperty("applied", out var applied) && applied.ValueKind == JsonValueKind.True;
    }
}

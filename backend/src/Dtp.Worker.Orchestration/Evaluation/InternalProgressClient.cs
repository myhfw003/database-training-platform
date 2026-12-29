using System.Net.Http.Headers;
using System.Text.Json;
using Dtp.Shared.Internal;

namespace Dtp.Worker.Orchestration.Evaluation;

/// <summary>Worker Evaluator → API 进度推送（HMAC，POST /internal/attempts/{id}/progress）。</summary>
public sealed class InternalProgressClient(HttpClient http, InternalKeys keys)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public sealed record ChangedCheckpoint(string CheckpointId, string Status, bool HintUsed);

    public async Task PushAsync(
        long attemptId, decimal completion, IReadOnlyList<ChangedCheckpoint> changed, bool completed, string trigger, CancellationToken ct)
    {
        var path = $"/internal/attempts/{attemptId}/progress";
        var body = JsonSerializer.SerializeToUtf8Bytes(new
        {
            completion,
            changedCheckpoints = changed,
            completed,
            trigger,
        }, JsonOptions);
        var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();
        using var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = new ByteArrayContent(body),
        };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        request.Headers.Add(InternalHmac.TimestampHeader, timestamp);
        request.Headers.Add(InternalHmac.SignatureHeader, InternalHmac.Sign(keys.HmacKey, "POST", path, timestamp, body));
        using var resp = await http.SendAsync(request, ct);
        if (!resp.IsSuccessStatusCode)
        {
            var text = await resp.Content.ReadAsStringAsync(ct);
            throw new HttpRequestException($"progress push failed: HTTP {(int)resp.StatusCode} {text}");
        }
    }
}

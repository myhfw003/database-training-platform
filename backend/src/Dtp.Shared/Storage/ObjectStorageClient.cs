using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace Dtp.Shared.Storage;

/// <summary>
/// S3 兼容对象存储客户端（公测 P0）：AWS SigV4 + path-style 寻址，用于任务包 zip 等对象。
/// FileStore:UseS3=false（默认）时禁用，调用方回退到本地目录（开发/离线单机）。
/// </summary>
public sealed record ObjectStorageSettings(
    string Endpoint,
    bool UseS3,
    string Bucket,
    string AccessKey,
    string SecretKey,
    string Region);

public sealed class ObjectStorageClient : IDisposable
{
    private readonly HttpClient _http;
    private readonly string _accessKey;
    private readonly string _secretKey;
    private readonly string _region;
    private readonly TimeProvider _timeProvider;

    public bool Enabled { get; }
    public string Endpoint { get; }
    public string Bucket { get; }

    public ObjectStorageClient(ObjectStorageSettings settings, TimeProvider? timeProvider = null, HttpMessageHandler? handler = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
        Endpoint = (string.IsNullOrWhiteSpace(settings.Endpoint) ? "http://localhost:9000" : settings.Endpoint).TrimEnd('/');
        Enabled = settings.UseS3;
        Bucket = string.IsNullOrWhiteSpace(settings.Bucket) ? "dtp" : settings.Bucket;
        _accessKey = settings.AccessKey ?? "";
        _secretKey = settings.SecretKey ?? "";
        _region = string.IsNullOrWhiteSpace(settings.Region) ? "us-east-1" : settings.Region;
        _http = new HttpClient(handler ?? new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) })
        {
            Timeout = TimeSpan.FromSeconds(60),
        };
    }

    public void Dispose() => _http.Dispose();

    public async Task PutAsync(string key, byte[] data, string contentType, CancellationToken ct)
    {
        using var req = BuildRequest(HttpMethod.Put, key, data, contentType);
        using var resp = await _http.SendAsync(req, ct);
        if (!resp.IsSuccessStatusCode)
        {
            var body = await resp.Content.ReadAsStringAsync(ct);
            throw new InvalidOperationException($"对象存储写入失败 HTTP {(int)resp.StatusCode}：{Truncate(body)}");
        }
    }

    public async Task<byte[]?> GetAsync(string key, CancellationToken ct)
    {
        using var req = BuildRequest(HttpMethod.Get, key, null, null);
        using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        if (resp.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
        if (!resp.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"对象存储读取失败 HTTP {(int)resp.StatusCode}");
        }
        return await resp.Content.ReadAsByteArrayAsync(ct);
    }

    public async Task<bool> ExistsAsync(string key, CancellationToken ct)
    {
        using var req = BuildRequest(HttpMethod.Head, key, null, null);
        using var resp = await _http.SendAsync(req, ct);
        if (resp.StatusCode == HttpStatusCode.NotFound) return false;
        if (!resp.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"对象存储探测失败 HTTP {(int)resp.StatusCode}");
        }
        return true;
    }

    /// <summary>确保存储桶存在（PUT /{bucket}；已存在视为成功）。MinIO 不会自动建桶，API 启动时调用。</summary>
    public async Task EnsureBucketAsync(CancellationToken ct)
    {
        using var req = BuildBucketRequest(HttpMethod.Put, null);
        using var resp = await _http.SendAsync(req, ct);
        if (resp.StatusCode == HttpStatusCode.Conflict)
        {
            return;
        }
        if (resp.IsSuccessStatusCode)
        {
            return;
        }
        var body = await resp.Content.ReadAsStringAsync(ct);
        if (body.Contains("BucketAlreadyOwnedByYou", StringComparison.OrdinalIgnoreCase)
            || body.Contains("BucketAlreadyExists", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }
        throw new InvalidOperationException($"对象存储建桶失败 HTTP {(int)resp.StatusCode}：{Truncate(body)}");
    }

    /// <summary>探测存储桶是否可用（HEAD /{bucket}）。</summary>
    public async Task<bool> HeadBucketAsync(CancellationToken ct)
    {
        using var req = BuildBucketRequest(HttpMethod.Head, null);
        using var resp = await _http.SendAsync(req, ct);
        if (resp.IsSuccessStatusCode) return true;
        if (resp.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Forbidden) return false;
        throw new InvalidOperationException($"对象存储探测失败 HTTP {(int)resp.StatusCode}");
    }

    private HttpRequestMessage BuildBucketRequest(HttpMethod method, byte[]? body)
    {
        var uri = new Uri($"{Endpoint}/{Uri.EscapeDataString(Bucket)}");
        var req = new HttpRequestMessage(method, uri);
        if (body is not null)
        {
            req.Content = new ByteArrayContent(body);
        }
        return Authorize(req, body);
    }

    private HttpRequestMessage BuildRequest(HttpMethod method, string key, byte[]? body, string? contentType)
    {
        var escapedKey = string.Join('/', key.Split('/').Select(Uri.EscapeDataString));
        var uri = new Uri($"{Endpoint}/{Uri.EscapeDataString(Bucket)}/{escapedKey}");
        var req = new HttpRequestMessage(method, uri);
        if (body is not null)
        {
            req.Content = new ByteArrayContent(body);
            if (!string.IsNullOrEmpty(contentType))
            {
                req.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(contentType);
            }
        }
        return Authorize(req, body);
    }

    private HttpRequestMessage Authorize(HttpRequestMessage req, byte[]? body)
    {
        if (string.IsNullOrEmpty(_accessKey))
        {
            return req;
        }
        var uri = req.RequestUri!;

        var payloadHash = Hex(SHA256.HashData(body ?? []));
        var now = _timeProvider.GetUtcNow();
        var amzDate = now.ToString("yyyyMMdd'T'HHmmss'Z'");
        var dateStamp = now.ToString("yyyyMMdd");
        req.Headers.Host = uri.Authority;
        req.Headers.TryAddWithoutValidation("x-amz-date", amzDate);
        req.Headers.TryAddWithoutValidation("x-amz-content-sha256", payloadHash);

        const string signedHeaders = "host;x-amz-content-sha256;x-amz-date";
        var canonicalHeaders =
            $"host:{uri.Authority}\n" +
            $"x-amz-content-sha256:{payloadHash}\n" +
            $"x-amz-date:{amzDate}\n";
        var canonicalRequest =
            $"{req.Method.Method}\n{uri.AbsolutePath}\n\n{canonicalHeaders}\n{signedHeaders}\n{payloadHash}";
        var scope = $"{dateStamp}/{_region}/s3/aws4_request";
        var stringToSign =
            $"AWS4-HMAC-SHA256\n{amzDate}\n{scope}\n{Hex(SHA256.HashData(Encoding.UTF8.GetBytes(canonicalRequest)))}";
        var signingKey = Hmac(Hmac(Hmac(Hmac(Encoding.UTF8.GetBytes("AWS4" + _secretKey), dateStamp), _region), "s3"), "aws4_request");
        var signature = Hex(Hmac(signingKey, stringToSign));
        req.Headers.TryAddWithoutValidation("Authorization",
            $"AWS4-HMAC-SHA256 Credential={_accessKey}/{scope}, SignedHeaders={signedHeaders}, Signature={signature}");
        return req;
    }

    private static byte[] Hmac(byte[] key, string data) => HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(data));
    private static string Hex(byte[] bytes) => Convert.ToHexString(bytes).ToLowerInvariant();
    private static string Truncate(string s) => s.Length <= 200 ? s : s[..200];
}

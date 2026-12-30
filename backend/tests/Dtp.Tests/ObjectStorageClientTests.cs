using System.Net;
using System.Text;
using Dtp.Shared.Storage;

namespace Dtp.Tests;

public class ObjectStorageClientTests
{
    private sealed class FixedTime : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    }

    private sealed class CaptureHandler : HttpMessageHandler
    {
        public HttpRequestMessage? Request { get; private set; }
        public byte[]? Body { get; private set; }
        public HttpStatusCode ResponseCode { get; set; } = HttpStatusCode.OK;
        public byte[] ResponseBody { get; set; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Request = request;
            Body = request.Content is null ? null : await request.Content.ReadAsByteArrayAsync(ct);
            return new HttpResponseMessage(ResponseCode) { Content = new ByteArrayContent(ResponseBody) };
        }
    }

    private static ObjectStorageSettings Settings(bool s3 = true) => new(
        Endpoint: "http://s3.local:8333",
        UseS3: s3,
        Bucket: "dtp",
        AccessKey: "AKIAIOSFODNN7EXAMPLE",
        SecretKey: "wJalrXUtnFEMI/K7MDENG/bPxRfiCYEXAMPLEKEY",
        Region: "us-east-1");

    [Fact]
    public async Task PutAsync_SignsWithSigV4_MatchingBotocoreVector()
    {
        // 期望值由 botocore 1.45.9 SigV4Auth 对同一请求（PUT http://s3.local:8333/dtp/pkg/v1/package.zip，body="hello"，时钟固定 2026-01-01T00:00:00Z）独立计算
        const string expected =
            "AWS4-HMAC-SHA256 Credential=AKIAIOSFODNN7EXAMPLE/20260101/us-east-1/s3/aws4_request, " +
            "SignedHeaders=host;x-amz-content-sha256;x-amz-date, " +
            "Signature=c5bd0d8e2d9fc7df23d2bff2723c0d15ed0fe060380de2eea409dbb06733745f";

        var handler = new CaptureHandler();
        using var client = new ObjectStorageClient(Settings(), new FixedTime(), handler);
        await client.PutAsync("pkg/v1/package.zip", Encoding.UTF8.GetBytes("hello"), "application/zip", CancellationToken.None);

        Assert.Equal(HttpMethod.Put, handler.Request!.Method);
        Assert.Equal("http://s3.local:8333/dtp/pkg/v1/package.zip", handler.Request.RequestUri!.ToString());
        Assert.Equal("application/zip", handler.Request.Content!.Headers.ContentType!.MediaType);
        Assert.Equal("hello", Encoding.UTF8.GetString(handler.Body!));
        Assert.Equal("20260101T000000Z", handler.Request.Headers.GetValues("x-amz-date").Single());
        Assert.Equal(expected, handler.Request.Headers.GetValues("Authorization").Single());
    }

    [Fact]
    public async Task PutAsync_WithoutAccessKey_SendsUnsignedRequest()
    {
        var handler = new CaptureHandler();
        var unsigned = Settings() with { AccessKey = "", SecretKey = "" };
        using var client = new ObjectStorageClient(unsigned, new FixedTime(), handler);
        await client.PutAsync("a/b.zip", [1, 2, 3], "application/zip", CancellationToken.None);
        Assert.False(handler.Request!.Headers.Contains("Authorization"));
        Assert.Null(handler.Request.Content!.Headers.ContentType!.CharSet);
    }

    [Fact]
    public async Task GetAsync_ReturnsNullOn404_AndBytesOnSuccess()
    {
        var handler = new CaptureHandler { ResponseCode = HttpStatusCode.NotFound };
        using var client = new ObjectStorageClient(Settings(), new FixedTime(), handler);
        Assert.Null(await client.GetAsync("missing.zip", CancellationToken.None));

        handler.ResponseCode = HttpStatusCode.OK;
        handler.ResponseBody = [9, 8, 7];
        Assert.Equal(new byte[] { 9, 8, 7 }, await client.GetAsync("present.zip", CancellationToken.None));
        Assert.Equal(HttpMethod.Get, handler.Request!.Method);
    }

    [Fact]
    public async Task EnsureBucketAsync_CreatesBucket_AndTreatsConflictAsSuccess()
    {
        var handler = new CaptureHandler();
        using var client = new ObjectStorageClient(Settings(), new FixedTime(), handler);
        await client.EnsureBucketAsync(CancellationToken.None);
        Assert.Equal(HttpMethod.Put, handler.Request!.Method);
        Assert.Equal("http://s3.local:8333/dtp", handler.Request.RequestUri!.ToString());
        Assert.True(handler.Request.Headers.Contains("Authorization"));

        handler.ResponseCode = HttpStatusCode.Conflict;
        handler.ResponseBody = Encoding.UTF8.GetBytes("<?xml version=\"1.0\"?><Error><Code>BucketAlreadyOwnedByYou</Code></Error>");
        await client.EnsureBucketAsync(CancellationToken.None);

        handler.ResponseCode = HttpStatusCode.Forbidden;
        handler.ResponseBody = Encoding.UTF8.GetBytes("<Error><Code>AccessDenied</Code></Error>");
        await Assert.ThrowsAsync<InvalidOperationException>(() => client.EnsureBucketAsync(CancellationToken.None));
    }

    [Fact]
    public async Task HeadBucketAsync_ReturnsTrueWhen200_FalseWhen404Or403()
    {
        var handler = new CaptureHandler { ResponseCode = HttpStatusCode.OK };
        using var client = new ObjectStorageClient(Settings(), new FixedTime(), handler);
        Assert.True(await client.HeadBucketAsync(CancellationToken.None));
        Assert.Equal(HttpMethod.Head, handler.Request!.Method);

        handler.ResponseCode = HttpStatusCode.NotFound;
        Assert.False(await client.HeadBucketAsync(CancellationToken.None));
        handler.ResponseCode = HttpStatusCode.Forbidden;
        Assert.False(await client.HeadBucketAsync(CancellationToken.None));
    }

    [Fact]
    public async Task PutAsync_ThrowsOnServerError()
    {
        var handler = new CaptureHandler { ResponseCode = HttpStatusCode.Forbidden, ResponseBody = Encoding.UTF8.GetBytes("<Error>AccessDenied</Error>") };
        using var client = new ObjectStorageClient(Settings(), new FixedTime(), handler);
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            client.PutAsync("k", [1], "application/zip", CancellationToken.None));
        Assert.Contains("403", ex.Message);
    }
}

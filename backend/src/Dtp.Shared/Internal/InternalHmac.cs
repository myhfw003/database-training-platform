using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Dtp.Shared.Internal;

/// <summary>API ↔ Worker 内部 HTTP 的 HMAC 签名（02 §10、§11）。时间戳 5 分钟内有效。</summary>
public static class InternalHmac
{
    public const string TimestampHeader = "X-Dtp-Timestamp";
    public const string SignatureHeader = "X-Dtp-Signature";
    public static readonly TimeSpan MaxSkew = TimeSpan.FromMinutes(5);

    public static string Sign(string secret, string method, string path, string timestamp, ReadOnlySpan<byte> body)
    {
        var prefix = Encoding.UTF8.GetBytes($"{method.ToUpperInvariant()}\n{path}\n{timestamp}\n");
        var buffer = new byte[prefix.Length + body.Length];
        prefix.CopyTo(buffer, 0);
        body.CopyTo(buffer.AsSpan(prefix.Length));
        return Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), buffer));
    }

    public static bool VerifySignature(string secret, string method, string path, string timestamp, long nowUnixSeconds, ReadOnlySpan<byte> body, string? signature)
    {
        if (string.IsNullOrEmpty(signature)) return false;
        if (!long.TryParse(timestamp, NumberStyles.Integer, CultureInfo.InvariantCulture, out var ts)) return false;
        if (Math.Abs(nowUnixSeconds - ts) > (long)MaxSkew.TotalSeconds) return false;
        var expected = Sign(secret, method, path, timestamp, body);
        return CryptographicOperations.FixedTimeEquals(
            Encoding.ASCII.GetBytes(expected),
            Encoding.ASCII.GetBytes(signature.Trim().ToLowerInvariant()));
    }
}

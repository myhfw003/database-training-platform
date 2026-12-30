using System.Security.Cryptography;
using System.Text;

namespace Dtp.Shared.Internal;

/// <summary>
/// 沙箱数据库凭据加密（公测 P1：Worker 重启恢复会话）。
/// 仅用于持久化每个 attempt 随机生成的沙箱超级用户口令，使 Worker 重启后能重新连接仍在运行的沙箱；
/// 密钥由 Internal:HmacKey 派生（AES-256-GCM，随机 96 位 nonce），元数据库里只有密文。
/// 格式：Base64(nonce[12] || tag[16] || ciphertext)。
/// </summary>
public static class SandboxCredentialCipher
{
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private const string KeyContext = "dtp-sandbox-credential:";

    private static byte[] DeriveKey(string secret) =>
        SHA256.HashData(Encoding.UTF8.GetBytes(KeyContext + secret));

    public static string Encrypt(string plaintext, string secret)
    {
        if (string.IsNullOrEmpty(secret)) throw new ArgumentException("密钥不能为空", nameof(secret));
        var key = DeriveKey(secret);
        var plain = Encoding.UTF8.GetBytes(plaintext);
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var cipher = new byte[plain.Length];
        var tag = new byte[TagSize];
        using var aes = new AesGcm(key, TagSize);
        aes.Encrypt(nonce, plain, cipher, tag);
        var output = new byte[NonceSize + TagSize + cipher.Length];
        Buffer.BlockCopy(nonce, 0, output, 0, NonceSize);
        Buffer.BlockCopy(tag, 0, output, NonceSize, TagSize);
        Buffer.BlockCopy(cipher, 0, output, NonceSize + TagSize, cipher.Length);
        return Convert.ToBase64String(output);
    }

    public static string? Decrypt(string? encoded, string secret)
    {
        if (string.IsNullOrWhiteSpace(encoded) || string.IsNullOrEmpty(secret)) return null;
        try
        {
            var data = Convert.FromBase64String(encoded);
            if (data.Length < NonceSize + TagSize) return null;
            var key = DeriveKey(secret);
            var nonce = data.AsSpan(0, NonceSize);
            var tag = data.AsSpan(NonceSize, TagSize);
            var cipher = data.AsSpan(NonceSize + TagSize);
            var plain = new byte[cipher.Length];
            using var aes = new AesGcm(key, TagSize);
            aes.Decrypt(nonce, cipher, tag, plain);
            return Encoding.UTF8.GetString(plain);
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException)
        {
            return null;
        }
    }
}

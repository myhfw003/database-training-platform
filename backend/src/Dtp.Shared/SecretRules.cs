using System.Text;

namespace Dtp.Shared;

/// <summary>
/// 生产密钥强校验（公测 P0）：拒绝缺失、过短（&lt; 32 字节）或示例/开发占位值。
/// </summary>
public static class SecretRules
{
    public const int MinBytes = 32;

    private static readonly string[] PlaceholderMarkers =
    [
        "change-me", "changeme", "development-only", "replace-me", "example", "your-secret", "xxx",
    ];

    public static void EnsureStrong(string name, string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new InvalidOperationException($"缺少 {name} 配置：生产环境必须提供至少 {MinBytes} 字节的随机密钥（如 openssl rand -hex 32）");
        }
        if (Encoding.UTF8.GetByteCount(value) < MinBytes)
        {
            throw new InvalidOperationException($"{name} 长度不足：至少需要 {MinBytes} 字节随机密钥");
        }
        foreach (var marker in PlaceholderMarkers)
        {
            if (value.Contains(marker, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException($"{name} 使用了示例/占位值，生产环境必须替换为随机密钥（如 openssl rand -hex 32）");
            }
        }
    }
}

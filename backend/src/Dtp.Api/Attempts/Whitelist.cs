namespace Dtp.Api.Attempts;

/// <summary>镜像白名单（07 §2.2、04 §6.1）：deploy/whitelist.txt，每行一个镜像引用，# 开头为注释。</summary>
public sealed class ImageWhitelist
{
    private readonly HashSet<string> _images;

    public ImageWhitelist(IEnumerable<string> images)
    {
        _images = images.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim()).ToHashSet(StringComparer.Ordinal);
    }

    public bool IsAllowed(string? image) => image is not null && _images.Contains(image);

    public IReadOnlyList<string> Images => _images.OrderBy(x => x, StringComparer.Ordinal).ToList();

    public static ImageWhitelist Load(string? path, ILogger logger)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            logger.LogWarning("未找到镜像白名单文件 {Path}，本次白名单为空（仅开发环境可接受）", path);
            return new ImageWhitelist([]);
        }
        var images = File.ReadLines(path)
            .Select(l => l.Trim())
            .Where(l => l.Length > 0 && !l.StartsWith('#'))
            .ToList();
        logger.LogInformation("已加载镜像白名单 {Path}：{Count} 项", path, images.Count);
        return new ImageWhitelist(images);
    }
}

using System.IO.Compression;
using Dtp.Api.Attempts;
using Dtp.Api.Packages;

namespace Dtp.Tests;

/// <summary>M8：仓库 tasks/ 下全部内置任务包必须通过静态检查（与上传校验同一实现）。</summary>
public class BuiltinPackagesTests
{
    public static IEnumerable<object[]> Packages()
    {
        var root = FindTasksRoot();
        foreach (var taskDir in Directory.GetDirectories(root).OrderBy(x => x, StringComparer.Ordinal))
        {
            foreach (var verDir in Directory.GetDirectories(taskDir).OrderBy(x => x, StringComparer.Ordinal))
            {
                yield return [Path.GetFileName(taskDir), Path.GetFileName(verDir), verDir];
            }
        }
    }

    [Fact]
    public void There_are_22_builtin_packages()
    {
        Assert.Equal(22, Packages().Count());
    }

    [Theory]
    [MemberData(nameof(Packages))]
    public void Builtin_package_passes_static_validation(string slug, string version, string dir)
    {
        var zip = ZipDirectory(dir, slug);
        var whitelist = new ImageWhitelist(["mysql:8.4", "postgres:18", "dtp/toolbox:1.0.0"]);
        var result = PackageValidator.Validate(zip, whitelist);
        Assert.True(result.Ok, $"{slug}@{version}: {string.Join("; ", result.Errors)}");
        Assert.Equal(slug, result.TaskSlug);
        Assert.Equal(version, result.Version);
    }

    private static string FindTasksRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "tasks");
            if (Directory.Exists(candidate) && Directory.Exists(Path.Combine(candidate, "er-order-design"))) return candidate;
            dir = dir.Parent;
        }
        throw new InvalidOperationException("未找到仓库 tasks/ 目录");
    }

    private static byte[] ZipDirectory(string dir, string prefix)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var file in Directory.GetFiles(dir, "*", SearchOption.AllDirectories).OrderBy(x => x, StringComparer.Ordinal))
            {
                var rel = Path.GetRelativePath(dir, file).Replace('\\', '/');
                var entry = zip.CreateEntry($"{prefix}/{rel}");
                using var w = new StreamWriter(entry.Open(), new System.Text.UTF8Encoding(false));
                w.Write(File.ReadAllText(file));
            }
        }
        return ms.ToArray();
    }
}

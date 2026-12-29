using System.Text;
using System.Text.RegularExpressions;

namespace Dtp.Worker.Orchestration.Evaluation;

/// <summary>工作区相对路径 glob：支持 *（不跨目录）、**（跨目录）、? 与字符类。</summary>
public static partial class GlobMatcher
{
    public static bool IsMatch(string pattern, string relativePath)
    {
        var normalizedPattern = pattern.Replace('\\', '/').TrimStart('/');
        var normalizedPath = relativePath.Replace('\\', '/').TrimStart('/');
        return ToRegex(normalizedPattern).IsMatch(normalizedPath);
    }

    private static Regex ToRegex(string glob)
    {
        var sb = new StringBuilder("^");
        for (var i = 0; i < glob.Length; i++)
        {
            var c = glob[i];
            switch (c)
            {
                case '*':
                    if (i + 1 < glob.Length && glob[i + 1] == '*')
                    {
                        i++;
                        if (i + 1 < glob.Length && glob[i + 1] == '/')
                        {
                            i++;
                            sb.Append("(?:.*/)?");
                        }
                        else
                        {
                            sb.Append(".*");
                        }
                    }
                    else
                    {
                        sb.Append("[^/]*");
                    }
                    break;
                case '?':
                    sb.Append("[^/]");
                    break;
                case '[':
                    var end = glob.IndexOf(']', i + 1);
                    if (end > i)
                    {
                        sb.Append(glob, i, end - i + 1);
                        i = end;
                    }
                    else sb.Append("\\[");
                    break;
                default:
                    sb.Append(Regex.Escape(c.ToString()));
                    break;
            }
        }
        sb.Append('$');
        return new Regex(sb.ToString(), RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    }
}

using System.Text.RegularExpressions;

namespace Dtp.Api.Auth;

/// <summary>注册/改密的输入约束（01 F-01-01）。</summary>
public static partial class AuthRules
{
    public const int UsernameMinLength = 3;
    public const int UsernameMaxLength = 32;
    public const int PasswordMinLength = 8;
    public const int PasswordMaxLength = 128;
    public const int DisplayNameMaxLength = 32;

    /// <summary>七个典型场景 slug（03 §4.2），用于校验 interests。</summary>
    public static readonly string[] KnownScenarioSlugs =
        ["design", "seed", "backup", "migrate", "perf", "security", "replication"];

    [GeneratedRegex("^[A-Za-z0-9_]{3,32}$")]
    private static partial Regex UsernameRegex();

    public static bool IsValidUsername(string? username) =>
        username is not null && UsernameRegex().IsMatch(username);

    public static bool IsValidPassword(string? password) =>
        password is not null && password.Length >= PasswordMinLength && password.Length <= PasswordMaxLength;

    public static bool IsValidDisplayName(string? displayName) =>
        displayName is null || (displayName.Trim().Length is >= 1 and <= DisplayNameMaxLength);

    /// <summary>开发/测试阶段快捷登录的默认测试账号（不含管理员账号）。</summary>
    public const string DefaultQuickLoginTestUsernames = "demo,teacher,student1,student2";

    /// <summary>
    /// 解析快捷登录的测试账号列表：配置优先（逗号分隔），留空用默认值；
    /// 兼容旧的 QuickLogin:DemoUsername 配置放在最前，非法用户名忽略并去重。
    /// </summary>
    public static string[] ParseQuickLoginTestUsernames(string? configured, string? legacyDemoUsername = null)
    {
        var raw = string.IsNullOrWhiteSpace(configured) ? DefaultQuickLoginTestUsernames : configured;
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void AddIfValid(string? name)
        {
            var trimmed = name?.Trim();
            if (!string.IsNullOrWhiteSpace(trimmed) && IsValidUsername(trimmed) && seen.Add(trimmed))
            {
                result.Add(trimmed);
            }
        }
        AddIfValid(legacyDemoUsername);
        foreach (var part in raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            AddIfValid(part);
        }
        return result.ToArray();
    }

    public static string QuickLoginDisplayName(string username) => username.ToLowerInvariant() switch
    {
        "demo" => "演示用户",
        "teacher" => "教师测试",
        "student1" => "学生测试 A",
        "student2" => "学生测试 B",
        _ => username,
    };

    public static string QuickLoginDescription(string username) => username.ToLowerInvariant() switch
    {
        "demo" => "演示用户（体验用户视角）",
        "teacher" => "教师（普通权限，可发布实验包）",
        "student1" => "学生测试账号 A（多用户隔离测试）",
        "student2" => "学生测试账号 B（多用户隔离测试）",
        _ => "测试用户（普通权限）",
    };
}

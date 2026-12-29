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
}

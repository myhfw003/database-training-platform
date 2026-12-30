namespace Dtp.Shared;

public static class AppInfo
{
    public const string ProductName = "DatabaseTrainingPlatform";
    // 由部署时注入 DTP_VERSION（docker-compose 取 DTP_TAG），避免版本号与实际镜像 tag 不一致
    public static readonly string Version =
        Environment.GetEnvironmentVariable("DTP_VERSION") is { Length: > 0 } v ? v : "0.1.0";
}

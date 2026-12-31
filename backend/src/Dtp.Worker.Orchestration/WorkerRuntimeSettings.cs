using System.Text.Json;
using Microsoft.Extensions.Configuration;

namespace Dtp.Worker.Orchestration;

/// <summary>
/// Worker 侧读取管理端平台配置（与 API 共用 /data/dtp/admin/settings.json）：全局活跃沙箱上限与 Worker 并发上限。
/// 文件不存在/损坏时回退默认值（Worker 并发回退到 Worker:Concurrency 配置）；每 2 秒最多重读一次。
/// </summary>
public sealed class WorkerRuntimeSettings
{
    public const int DefaultMaxActiveAttempts = 60;
    private readonly string _path;
    private readonly object _gate = new();
    private readonly int _fallbackProvisionConcurrency;
    private DateTimeOffset _loadedAt = DateTimeOffset.MinValue;
    private int _maxActiveAttempts = DefaultMaxActiveAttempts;
    private int _provisionConcurrency;

    public WorkerRuntimeSettings(IConfiguration config)
    {
        var dataDir = config["Storage:DataDir"] ?? "/data/dtp";
        _path = Path.Combine(dataDir, "admin", "settings.json");
        _fallbackProvisionConcurrency = int.TryParse(config["Worker:Concurrency"], out var c) && c is >= 1 and <= 20 ? c : 5;
        _provisionConcurrency = _fallbackProvisionConcurrency;
    }

    /// <summary>0 表示不限制；负值按默认值处理。</summary>
    public int MaxActiveAttempts
    {
        get
        {
            RefreshIfDue();
            lock (_gate) return _maxActiveAttempts;
        }
    }

    /// <summary>每 Worker 同时 Provisioning 的上限（管理端设置，缺失时回退 Worker:Concurrency）。</summary>
    public int ProvisionConcurrency
    {
        get
        {
            RefreshIfDue();
            lock (_gate) return _provisionConcurrency;
        }
    }

    private void RefreshIfDue()
    {
        lock (_gate)
        {
            if (DateTimeOffset.UtcNow - _loadedAt < TimeSpan.FromSeconds(2)) return;
            _loadedAt = DateTimeOffset.UtcNow;
            try
            {
                if (!File.Exists(_path)) return;
                var json = File.ReadAllText(_path);
                _maxActiveAttempts = ParseMaxActiveAttempts(json, _maxActiveAttempts);
                _provisionConcurrency = ParseWorkerConcurrency(json, _provisionConcurrency);
            }
            catch (IOException)
            {
                // 保留上次生效值
            }
            catch (JsonException)
            {
                // 保留上次生效值
            }
        }
    }

    /// <summary>解析 settings.json 中的 WorkerConcurrency（1–20 才接受，缺失/非法回退 fallback）。</summary>
    public static int ParseWorkerConcurrency(string json, int fallback)
    {
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Object) return fallback;
        foreach (var prop in doc.RootElement.EnumerateObject())
        {
            if (!prop.Name.Equals("WorkerConcurrency", StringComparison.OrdinalIgnoreCase)) continue;
            if (prop.Value.ValueKind == JsonValueKind.Number && prop.Value.TryGetInt32(out var v) && v is >= 1 and <= 20)
            {
                return v;
            }
            return fallback;
        }
        return fallback;
    }

    /// <summary>解析 settings.json 中的 MaxActiveAttempts（属性名大小写不敏感）；缺失或非法回退 fallback。</summary>
    public static int ParseMaxActiveAttempts(string json, int fallback = DefaultMaxActiveAttempts)
    {
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Object) return fallback;
        foreach (var prop in doc.RootElement.EnumerateObject())
        {
            if (!prop.Name.Equals("MaxActiveAttempts", StringComparison.OrdinalIgnoreCase)) continue;
            if (prop.Value.ValueKind == JsonValueKind.Number && prop.Value.TryGetInt32(out var v) && v >= 0 && v <= 500)
            {
                return v;
            }
            return fallback;
        }
        return fallback;
    }
}

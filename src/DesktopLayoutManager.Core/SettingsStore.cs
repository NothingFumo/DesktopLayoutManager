using System.Text.Json;

namespace DesktopLayoutManager.Core;

/// <summary>应用设置（持久化到 %LOCALAPPDATA%\DesktopLayoutManager\settings.json）。</summary>
public sealed class SettingsStore
{
    public int StabilitySamples { get; set; } = 6;
    public int StabilityTimeoutSeconds { get; set; } = 30;
    public double MinMatchRatio { get; set; } = 0.8;
    public double MaxCountDeviation { get; set; } = 0.2;
    public bool GuardEnabled { get; set; } = true;
    public bool FirstRunDone { get; set; }

    /// <summary>守护轮询间隔（秒），默认 5；每次轮询会跨进程读一遍桌面图标。</summary>
    public int GuardPollSeconds { get; set; } = 5;

    /// <summary>拓扑未变时也检测布局漂移（Explorer 重启导致的重排），默认开启。</summary>
    public bool GuardDriftCheck { get; set; } = true;

    /// <summary>漂移检测间隔（秒）。</summary>
    public int GuardDriftSeconds { get; set; } = 30;

    /// <summary>触发漂移恢复的最小偏离占比（0-1）。</summary>
    public double GuardDriftRatio { get; set; } = 0.8;

    /// <summary>触发漂移恢复的最小偏离图标数。</summary>
    public int GuardDriftMinIcons { get; set; } = 5;

    /// <summary>最近一次由本应用发起的显示模式切换（internal/clone/extend/external），供守护优先匹配模式覆盖快照。</summary>
    public string? LastDisplayMode { get; set; }
    public string Theme { get; set; } = "Default"; // Default | Light | Dark

    private static string ResolvePath(string? directory)
    {
        return Path.Combine(directory ?? AppServices.AppData, "settings.json");
    }

    /// <param name="directory">设置目录；测试可指向临时目录，默认应用数据目录。</param>
    public static SettingsStore Load(string? directory = null)
    {
        try
        {
            var path = ResolvePath(directory);
            if (File.Exists(path))
                return JsonSerializer.Deserialize<SettingsStore>(File.ReadAllText(path)) ?? new SettingsStore();
        }
        catch
        {
            // 损坏设置回退默认
        }

        return new SettingsStore();
    }

    public void Save(string? directory = null)
    {
        var path = ResolvePath(directory);
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllText(path, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
    }
}
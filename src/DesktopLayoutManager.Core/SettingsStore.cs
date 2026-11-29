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
    public string Theme { get; set; } = "Default"; // Default | Light | Dark

    private static string FilePath => Path.Combine(AppServices.AppData, "settings.json");

    public static SettingsStore Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<SettingsStore>(File.ReadAllText(FilePath)) ?? new SettingsStore();
        }
        catch
        {
            // 损坏设置回退默认
        }

        return new SettingsStore();
    }

    public void Save()
    {
        Directory.CreateDirectory(AppServices.AppData);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
    }
}
using System.Text.Json;

namespace DesktopLayoutManager.App;

/// <summary>应用设置（持久化到 %LOCALAPPDATA%\DesktopLayoutManager\settings.json）。</summary>
public sealed class SettingsStore
{
    public int StabilitySamples { get; set; } = 6;
    public int StabilityTimeoutSeconds { get; set; } = 30;
    public double MinMatchRatio { get; set; } = 0.8;
    public double MaxCountDeviation { get; set; } = 0.2;
    public bool GuardEnabled { get; set; } = true;
    public bool FirstRunDone { get; set; }
    public string Theme { get; set; } = "Default"; // Default | Light | Dark

    private static string FilePath => Path.Combine(AppServices.AppData, "settings.json");

    public static SettingsStore Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                return JsonSerializer.Deserialize<SettingsStore>(File.ReadAllText(FilePath)) ?? new SettingsStore();
            }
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

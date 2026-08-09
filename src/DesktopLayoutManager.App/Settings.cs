using System.IO;
using System.Text.Json;

namespace DesktopLayoutManager.App;

/// <summary>守护与行为设置（持久化到 %LOCALAPPDATA%）。</summary>
public sealed class Settings
{
    public int StabilitySamples { get; set; } = 6;

    public int StabilityTimeoutSeconds { get; set; } = 30;

    public double MinMatchRatio { get; set; } = 0.8;

    public double MaxCountDeviation { get; set; } = 0.2;

    private static string FilePath => Path.Combine(App.DataDirectory, "settings.json");

    public static Settings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new Settings();
            }
        }
        catch
        {
            // 损坏设置回退默认
        }

        return new Settings();
    }

    public void Save()
    {
        Directory.CreateDirectory(App.DataDirectory);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
    }
}

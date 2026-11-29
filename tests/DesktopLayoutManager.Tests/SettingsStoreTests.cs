using DesktopLayoutManager.Core;

namespace DesktopLayoutManager.Tests;

/// <summary>设置持久化：可指向任意目录（不再绑死 %LOCALAPPDATA%）。</summary>
public class SettingsStoreTests
{
    [Fact]
    public void 保存后加载_字段往返()
    {
        var dir = NewDir();
        try
        {
            var settings = new SettingsStore
            {
                GuardPollSeconds = 12,
                GuardDriftRatio = 0.65,
                LastDisplayMode = "Extend",
                Theme = "Dark"
            };
            settings.Save(dir);

            var loaded = SettingsStore.Load(dir);
            Assert.Equal(12, loaded.GuardPollSeconds);
            Assert.Equal(0.65, loaded.GuardDriftRatio);
            Assert.Equal("Extend", loaded.LastDisplayMode);
            Assert.Equal("Dark", loaded.Theme);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void 目录不存在或文件损坏_回退默认值()
    {
        var dir = NewDir();
        try
        {
            Assert.Equal(5, SettingsStore.Load(dir).GuardPollSeconds); // 文件不存在

            File.WriteAllText(Path.Combine(dir, "settings.json"), "{ not json");
            var fallback = SettingsStore.Load(dir);
            Assert.Equal(5, fallback.GuardPollSeconds);
            Assert.True(fallback.GuardEnabled);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    private static string NewDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "dlm-settings-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }
}

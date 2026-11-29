using DesktopLayoutManager.Core.Interop;
using DesktopLayoutManager.Core.Model;
using DesktopLayoutManager.Core.Services;

namespace DesktopLayoutManager.Tests;

/// <summary>桌面图标 seam：内存 adapter + 恢复路径的行为。</summary>
public class DesktopIconsSeamTests
{
    [Fact]
    public void Restore_方式名称匹配_按句柄批量写入()
    {
        var desktop = new InMemoryDesktopIcons();
        desktop.Icons.Add(new DesktopIconHandle("pidl-a", "QQ.lnk", 10, 20));
        desktop.Icons.Add(new DesktopIconHandle("pidl-b", "CS2.url", 30, 40));

        var layout = new Layout
        {
            Grid = new Grid(3, 1),
            Icons =
            [
                new IconEntry("QQ.lnk", 100, 200, 0, 0, IconKind.Item),
                new IconEntry("CS2.url", 110, 210, 1, 0, IconKind.Item),
                new IconEntry("Gone.lnk", 0, 0, 2, 0, IconKind.Item)
            ]
        };

        var result = new LayoutRestoreService(desktop).Restore(layout);

        Assert.Equal(2, result.CurrentIconCount);
        Assert.Equal(2, result.RestoredCount);
        Assert.Empty(result.Missing);
        Assert.Equal(["Gone.lnk"], result.UnmatchedTargets);

        // 句柄被原样透传（adapter 之外无人解析 Token），坐标来自快照
        Assert.Equal(("pidl-a", 100, 200), desktop.Writes[0]);
        Assert.Equal(("pidl-b", 110, 210), desktop.Writes[1]);
        Assert.Equal(1, desktop.WriteCalls); // 一次批量写入
    }

    [Fact]
    public void Restore_桌面多出的图标_计入Missing()
    {
        var desktop = new InMemoryDesktopIcons();
        desktop.Icons.Add(new DesktopIconHandle("t1", "A.lnk", 0, 0));
        desktop.Icons.Add(new DesktopIconHandle("t2", "Extra.lnk", 0, 0));

        var layout = new Layout
        {
            Grid = new Grid(1, 1),
            Icons = [new IconEntry("A.lnk", 5, 5, 0, 0, IconKind.Item)]
        };

        var result = new LayoutRestoreService(desktop).Restore(layout);

        Assert.Equal(1, result.RestoredCount);
        Assert.Equal(["Extra.lnk"], result.Missing);
    }

    [Fact]
    public void Fallback_主适配器失败时落到回退()
    {
        var secondary = new InMemoryDesktopIcons();
        secondary.Icons.Add(new DesktopIconHandle("lv:0", "A.lnk", 1, 2));

        var fallback = new FallbackDesktopIcons(new ThrowingDesktopIcons(), secondary);

        var icons = fallback.ReadIcons();
        Assert.Single(icons);
        Assert.Equal("lv:0", icons[0].Token);

        var applied = fallback.SetPositions([("lv:0", 7, 8)]);
        Assert.Equal(1, applied);
        Assert.Equal(("lv:0", 7, 8), secondary.Writes[0]);
    }

    [Fact]
    public void InferGrid_按唯一坐标计数()
    {
        var icons = new List<DesktopIconHandle>
        {
            new("t", "A", 0, 0),
            new("t", "B", 100, 0),
            new("t", "C", 0, 100)
        };

        Assert.Equal(new Grid(2, 2), LayoutCaptureService.InferGrid(icons));
    }

    private sealed class InMemoryDesktopIcons : IDesktopIcons
    {
        public List<(string Token, int X, int Y)> Writes { get; } = [];
        public int WriteCalls { get; private set; }
        public List<DesktopIconHandle> Icons { get; } = [];

        public IReadOnlyList<DesktopIconHandle> ReadIcons()
        {
            return Icons.ToList();
        }

        public int SetPositions(IReadOnlyList<(string Token, int X, int Y)> targets)
        {
            WriteCalls++;
            Writes.AddRange(targets);

            // 模拟真实适配器：写入后位置生效（回读校验依赖这一点）
            foreach (var (token, x, y) in targets)
            {
                var index = Icons.FindIndex(h => h.Token == token);
                if (index >= 0) Icons[index] = Icons[index] with { X = x, Y = y };
            }

            return targets.Count;
        }
    }

    private sealed class ThrowingDesktopIcons : IDesktopIcons
    {
        public IReadOnlyList<DesktopIconHandle> ReadIcons()
        {
            throw new InvalidOperationException("PIDL 链不可用");
        }

        public int SetPositions(IReadOnlyList<(string Token, int X, int Y)> targets)
        {
            throw new InvalidOperationException("PIDL 链不可用");
        }
    }
}

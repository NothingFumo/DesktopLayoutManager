using DesktopLayoutManager.Core.Model;
using DesktopLayoutManager.Core.Services;

namespace DesktopLayoutManager.Tests;

public class MatchingTests
{
    private static TopologySignature Sig(int variant)
    {
        return new TopologySignature
        {
            ScreenCount = 2,
            PrimaryScreenIndex = 0,
            Dpi = 120,
            Screens = variant == 0
                ? [new ScreenBounds("D1", 0, 0, 1536, 864), new ScreenBounds("D2", 1920, -120, 1920, 1200)]
                : [new ScreenBounds("D1", 0, 0, 1920, 1080), new ScreenBounds("D2", 2560, -150, 2560, 1500)]
        };
    }

    private static Snapshot MakeSnapshot(string name, Grid grid, int sigVariant, DisplayMode? modeOverride = null)
    {
        return new Snapshot
        {
            Name = name,
            Layout = new Layout { Grid = grid, Icons = [] },
            Topology = Sig(sigVariant),
            DisplayModeOverride = modeOverride
        };
    }

    [Fact]
    public void 匹配质量_计算与阈值()
    {
        var snap = new[] { "A", "B", "C", "D" };
        var cur = new[] { "A", "B", "C", "E", "F" };

        var q = MatchQualityCalculator.Calculate(snap, cur);
        Assert.Equal(3, q.Matched);
        Assert.Equal(3.0 / 5.0, q.Ratio, 3);
        Assert.Equal(1.0 / 4.0, q.CountDeviation, 3);
        Assert.True(q.IsAcceptable(0.5, 0.5));
        Assert.False(q.IsAcceptable());
    }

    [Fact]
    public void 匹配质量_空集不崩溃()
    {
        var q = MatchQualityCalculator.Calculate([], []);
        Assert.Equal(0, q.Ratio);
        // 空对空：无可恢复内容，不应视为达标（守护会跳过）
        Assert.False(q.IsAcceptable());
    }

    [Fact]
    public void 最优匹配_模式覆盖优先于网格()
    {
        var dir = CreateTempStore();
        var store = new SnapshotStore(dir);
        store.Save(MakeSnapshot("按模式", new Grid(20, 9), 0, DisplayMode.Clone));
        store.Save(MakeSnapshot("按网格", new Grid(20, 9), 1));

        var best = SnapshotMatcher.Select(store.List(), new Grid(20, 9), Sig(1), DisplayMode.Clone);
        Assert.NotNull(best);
        Assert.Equal("按模式", best!.Name);
    }

    [Fact]
    public void 最优匹配_网格优先于拓扑签名()
    {
        var dir = CreateTempStore();
        var store = new SnapshotStore(dir);
        store.Save(MakeSnapshot("网格快照", new Grid(20, 9), 0));
        store.Save(MakeSnapshot("签名快照", new Grid(12, 9), 1));

        // 当前网格 20x9、签名 sigB：网格匹配应胜出
        var best = SnapshotMatcher.Select(store.List(), new Grid(20, 9), Sig(1), null);
        Assert.NotNull(best);
        Assert.Equal("网格快照", best!.Name);
    }

    [Fact]
    public void 最优匹配_无匹配返回null()
    {
        var dir = CreateTempStore();
        var store = new SnapshotStore(dir);
        store.Save(MakeSnapshot("A", new Grid(20, 9), 0));

        Assert.Null(SnapshotMatcher.Select(store.List(), new Grid(1, 1), Sig(9), null));
    }

    private static string CreateTempStore()
    {
        var dir = Path.Combine(Path.GetTempPath(), "dlm-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }
}
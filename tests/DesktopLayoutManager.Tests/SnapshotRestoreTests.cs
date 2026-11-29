using DesktopLayoutManager.Core.Interop;
using DesktopLayoutManager.Core.Model;
using DesktopLayoutManager.Core.Services;

namespace DesktopLayoutManager.Tests;

/// <summary>快照选择规则与恢复质量门：5 个调用方共享同一决策。</summary>
public class SnapshotRestoreTests
{
    private static Snapshot Snap(string name, DisplayMode? mode, Grid grid, params string[] iconNames)
    {
        return new Snapshot
        {
            Name = name,
            DisplayModeOverride = mode,
            Layout = new Layout
            {
                Grid = grid,
                Icons = iconNames
                    .Select((n, i) => new IconEntry(n, i * 100, 0, i, 0, IconKind.Item))
                    .ToList()
            }
        };
    }

    [Fact]
    public void 模式覆盖优先于网格与拓扑()
    {
        var byMode = Snap("mode", DisplayMode.Extend, new Grid(2, 2), "A.lnk");
        var byGrid = Snap("grid", null, new Grid(2, 2), "A.lnk");
        var byTopology = Snap("topo", null, new Grid(1, 1), "A.lnk");

        var selected = SnapshotMatcher.Select([byTopology, byGrid, byMode],
            new Grid(2, 2), new TopologySignature(), DisplayMode.Extend);

        Assert.Same(byMode, selected);
    }

    [Fact]
    public void 无模式时按网格匹配()
    {
        var byGrid = Snap("grid", null, new Grid(19, 9), "A.lnk");
        var byTopology = Snap("topo", null, new Grid(1, 1), "A.lnk");

        Assert.Same(byGrid, SnapshotMatcher.Select([byTopology, byGrid], new Grid(19, 9), new TopologySignature(), null));
    }

    [Fact]
    public void 网格不同时按拓扑签名匹配()
    {
        var topology = new TopologySignature();
        var byTopology = Snap("topo", null, new Grid(1, 1), "A.lnk");

        Assert.Same(byTopology, SnapshotMatcher.Select([byTopology], new Grid(19, 9), topology, null));
    }

    [Fact]
    public void 无候选返回空()
    {
        Assert.Null(SnapshotMatcher.Select([], new Grid(2, 2), new TopologySignature(), DisplayMode.Clone));
    }

    [Fact]
    public void 质量不足_拒绝恢复且不写桌面()
    {
        using var fixture = new Fixture();
        fixture.Store.Save(Snap("不相关", null, new Grid(2, 1), "X.lnk", "Y.lnk"));
        fixture.Desktop.Items.Add(new DesktopIconHandle("a", "A.lnk", 0, 0));
        fixture.Desktop.Items.Add(new DesktopIconHandle("b", "B.lnk", 200, 0)); // 2 列 → 网格 (2,1)

        var attempt = fixture.Service.RestoreBest(null);

        Assert.True(attempt.Matched);
        Assert.False(attempt.Accepted);
        Assert.Contains("质量不足", attempt.Message);
        Assert.Equal(0, fixture.Desktop.SetCalls); // 没有写桌面
    }

    [Fact]
    public void 质量达标_执行恢复()
    {
        using var fixture = new Fixture();
        fixture.Store.Save(Snap("相关", null, new Grid(2, 1), "A.lnk", "B.lnk"));
        fixture.Desktop.Items.Add(new DesktopIconHandle("a", "A.lnk", 0, 0));
        fixture.Desktop.Items.Add(new DesktopIconHandle("b", "B.lnk", 200, 0)); // 2 列 → 网格 (2,1)

        var attempt = fixture.Service.RestoreBest(null);

        Assert.True(attempt.Accepted);
        Assert.NotNull(attempt.Result);
        Assert.Equal(1, fixture.Desktop.SetCalls);
        Assert.Contains("已恢复", attempt.Message);
    }

    [Fact]
    public void 无快照_未匹配()
    {
        using var fixture = new Fixture();
        fixture.Desktop.Items.Add(new DesktopIconHandle("a", "A.lnk", 0, 0));

        var attempt = fixture.Service.RestoreBest(null);

        Assert.False(attempt.Matched);
        Assert.Contains("无匹配快照", attempt.Message);
        Assert.Equal(0, fixture.Desktop.SetCalls);
    }

    private sealed class Fixture : IDisposable
    {
        private readonly string _dir;

        public Fixture()
        {
            _dir = Path.Combine(Path.GetTempPath(), "dlm-restore-" + Guid.NewGuid().ToString("N"));
            Store = new SnapshotStore(_dir);
            Desktop = new FakeDesktop();
            var restore = new LayoutRestoreService(Desktop, TimeSpan.Zero);
            Service = new SnapshotRestoreService(Desktop, Store, restore, 0.8, 0.2, () => []);
        }

        public SnapshotStore Store { get; }
        public FakeDesktop Desktop { get; }
        public SnapshotRestoreService Service { get; }

        public void Dispose()
        {
            if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
        }
    }

    private sealed class FakeDesktop : IDesktopIcons
    {
        public List<DesktopIconHandle> Items { get; } = [];
        public int SetCalls { get; private set; }

        public IReadOnlyList<DesktopIconHandle> ReadIcons()
        {
            return Items.ToList();
        }

        public int SetPositions(IReadOnlyList<(string Token, int X, int Y)> targets)
        {
            SetCalls++;
            return targets.Count;
        }
    }
}

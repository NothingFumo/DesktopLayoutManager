using DesktopLayoutManager.Core.Presentation;

namespace DesktopLayoutManager.Tests;

/// <summary>presentation module：过滤、计数、选择驱动状态、状态文案。</summary>
public class PresentationTests
{
    private sealed record Row(string Name, bool IsHidden) : IIconListRow;

    private static IconListState<Row> State(params Row[] rows)
    {
        var state = new IconListState<Row>();
        state.Reset(rows);
        return state;
    }

    [Fact]
    public void 过滤_不区分大小写_空查询还原()
    {
        var state = State(new Row("Clash for Windows.lnk", false), new Row("Steam.lnk", false));

        state.Filter("clash");
        Assert.Single(state.Visible);
        Assert.Equal("Clash for Windows.lnk", state.Visible[0].Name);

        state.Filter("  ");
        Assert.Equal(2, state.VisibleCount);
    }

    [Fact]
    public void 计数_总数可见隐藏()
    {
        var state = State(new Row("A", false), new Row("B", true), new Row("C", false));

        Assert.Equal(3, state.TotalCount);
        Assert.Equal(1, state.HiddenCount);
        Assert.Equal(3, state.VisibleCount);

        state.Filter("A");
        Assert.Equal(1, state.VisibleCount);
        Assert.Equal(3, state.TotalCount);
        Assert.Contains("共 3 个图标 · 显示 1 个 · 隐藏 1 个 · 选中 2 个", state.StatusText(2));
    }

    [Fact]
    public void 快照操作状态_选择驱动()
    {
        var none = SnapshotActionState.From(false);
        Assert.False(none.CanRestore);
        Assert.False(none.CanExport);
        Assert.False(none.CanDelete);
        Assert.False(none.CanRevertDrag);
        Assert.True(none.ShowPreviewEmpty);

        var selected = SnapshotActionState.From(true);
        Assert.True(selected.CanRestore);
        Assert.True(selected.CanDelete);
        Assert.False(selected.ShowPreviewEmpty);

        // 有拖拽记录时，即使取消选中也允许撤销
        Assert.True(SnapshotActionState.From(false, hasPendingDrag: true).CanRevertDrag);
    }

    [Fact]
    public void 守护状态文案()
    {
        Assert.Equal("守护状态：运行中", GuardStatusPresenter.StatusText(true));
        Assert.Equal("启动守护", GuardStatusPresenter.ToggleButtonText(false));
        Assert.Equal("停止守护", GuardStatusPresenter.ToggleButtonText(true));
    }
}

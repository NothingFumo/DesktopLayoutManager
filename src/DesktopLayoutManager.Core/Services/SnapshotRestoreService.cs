using DesktopLayoutManager.Core.Interop;
using DesktopLayoutManager.Core.Model;

namespace DesktopLayoutManager.Core.Services;

/// <summary>恢复尝试的统一结果：UI、托盘、守护共用同一文案，不再各写一套。</summary>
public sealed record RestoreAttempt(
    bool Matched,
    bool Accepted,
    string Message,
    Snapshot? Snapshot,
    MatchQuality? Quality,
    RestoreResult? Result);

/// <summary>已完成的恢复准备：选中的快照 + 当前网格/拓扑/实况 + 质量判定。</summary>
public sealed record RestorePreparation(
    Snapshot Snapshot,
    Grid Grid,
    TopologySignature Topology,
    IReadOnlyList<DesktopIconHandle> LiveIcons,
    MatchQuality Quality,
    bool Accepted);

/// <summary>
///     恢复入口：读实况 → 选快照（<see cref="SnapshotMatcher" />）→ 质量门 → 执行。
///     手动切换模式、托盘恢复、守护自动恢复都走这里，保证同一输入得到同一快照与同一质量判据。
/// </summary>
public sealed class SnapshotRestoreService
{
    private readonly IDesktopIcons _desktop;
    private readonly SnapshotStore _store;
    private readonly LayoutRestoreService _restore;
    private readonly Func<IReadOnlyList<ScreenState>> _screens;
    private readonly double _maxCountDeviation;
    private readonly double _minMatchRatio;

    public SnapshotRestoreService(
        IDesktopIcons desktop,
        SnapshotStore store,
        LayoutRestoreService restore,
        double minMatchRatio = 0.8,
        double maxCountDeviation = 0.2,
        Func<IReadOnlyList<ScreenState>>? screens = null)
    {
        _desktop = desktop;
        _store = store;
        _restore = restore;
        _minMatchRatio = minMatchRatio;
        _maxCountDeviation = maxCountDeviation;
        _screens = screens ?? ScreenProbe.ReadScreens;
    }

    /// <summary>选择并判定，不执行；守护在稳定窗口结束后调用它。</summary>
    public RestorePreparation? Prepare(DisplayMode? currentMode)
    {
        IReadOnlyList<DesktopIconHandle> live;
        TopologySignature topology;
        try
        {
            live = _desktop.ReadIcons();
            topology = LayoutCaptureService.BuildTopology(_screens());
        }
        catch
        {
            return null; // 桌面或屏幕枚举失败：不恢复
        }

        var grid = LayoutCaptureService.InferGrid(live);
        var snapshot = SnapshotMatcher.Select(_store.List(), grid, topology, currentMode);
        if (snapshot == null) return null;

        var quality = MatchQualityCalculator.Calculate(
            snapshot.Layout.Icons.Select(i => i.Name).ToList(),
            live.Select(i => i.Name).ToList());

        return new RestorePreparation(snapshot, grid, topology, live, quality,
            quality.IsAcceptable(_minMatchRatio, _maxCountDeviation));
    }

    /// <summary>执行已准备好的恢复（写入 + 回读校验 + 重试）。</summary>
    public RestoreResult Execute(RestorePreparation preparation)
    {
        return _restore.Restore(preparation.Snapshot.Layout);
    }

    /// <summary>按当前拓扑自动选择并恢复；无匹配或质量不足时只返回说明。</summary>
    public RestoreAttempt RestoreBest(DisplayMode? currentMode)
    {
        RestorePreparation? preparation;
        try
        {
            preparation = Prepare(currentMode);
        }
        catch (Exception ex)
        {
            return new RestoreAttempt(false, false, $"恢复准备失败：{ex.Message}", null, null, null);
        }

        if (preparation == null)
            return new RestoreAttempt(false, false, "当前拓扑/网格无匹配快照，未恢复。", null, null, null);

        return Run(preparation);
    }

    /// <summary>恢复指定快照（用户手动选择）：同样经过质量门，避免把不相关快照写上去。</summary>
    public RestoreAttempt RestoreSnapshot(Snapshot snapshot)
    {
        try
        {
            var live = _desktop.ReadIcons();
            var quality = MatchQualityCalculator.Calculate(
                snapshot.Layout.Icons.Select(i => i.Name).ToList(),
                live.Select(i => i.Name).ToList());

            var preparation = new RestorePreparation(
                snapshot,
                LayoutCaptureService.InferGrid(live),
                LayoutCaptureService.BuildTopology(_screens()),
                live,
                quality,
                quality.IsAcceptable(_minMatchRatio, _maxCountDeviation));

            return Run(preparation);
        }
        catch (Exception ex)
        {
            return new RestoreAttempt(false, false, $"恢复失败：{ex.Message}", snapshot, null, null);
        }
    }

    private RestoreAttempt Run(RestorePreparation preparation)
    {
        if (!preparation.Accepted)
            return new RestoreAttempt(true, false,
                $"匹配「{preparation.Snapshot.Name}」质量不足（{preparation.Quality}），已跳过恢复。",
                preparation.Snapshot, preparation.Quality, null);

        var result = Execute(preparation);
        return new RestoreAttempt(true, true,
            $"已恢复「{preparation.Snapshot.Name}」：{result.RestoredCount}/{result.CurrentIconCount} 个图标",
            preparation.Snapshot, preparation.Quality, result);
    }
}

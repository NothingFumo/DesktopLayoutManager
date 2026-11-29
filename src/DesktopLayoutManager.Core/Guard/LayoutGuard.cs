using DesktopLayoutManager.Core.Interop;
using DesktopLayoutManager.Core.Model;
using DesktopLayoutManager.Core.Services;

namespace DesktopLayoutManager.Core.Guard;

/// <summary>守护事件回调（供 UI/托盘消费）。</summary>
public sealed record GuardNotification(
    string Message,
    bool IsError = false);

/// <summary>守护行为配置。</summary>
public sealed record GuardOptions
{
    /// <summary>稳定窗口：拓扑变化后图标数需连续稳定 N 次采样（每次 500ms）。</summary>
    public int StabilitySamples { get; init; } = 6;

    /// <summary>稳定等待总超时（秒），超时放弃自动恢复。</summary>
    public int StabilityTimeoutSeconds { get; init; } = 30;

    /// <summary>自动恢复匹配质量下限（0-1）。</summary>
    public double MinMatchRatio { get; init; } = 0.8;

    /// <summary>自动恢复图标数偏差上限（0-1）。</summary>
    public double MaxCountDeviation { get; init; } = 0.2;

    /// <summary>拓扑未变时是否检测布局漂移（Explorer 重启导致的重排）。</summary>
    public bool DriftCheckEnabled { get; init; } = true;

    /// <summary>漂移检测间隔（秒）。</summary>
    public int DriftCheckSeconds { get; init; } = 30;

    /// <summary>触发漂移恢复的最小偏离占比（0-1）；默认 0.8，避免少量手动调整被回滚。</summary>
    public double DriftThresholdRatio { get; init; } = 0.8;

    /// <summary>触发漂移恢复的最小偏离图标数。</summary>
    public int DriftMinimumIcons { get; init; } = 5;
}

/// <summary>
///     拓扑守护：监听拓扑变化（WM_DISPLAYCHANGE / 轮询），
///     等待稳定窗口后按网格优先匹配快照并自动恢复。
///     匹配质量不达标时不执行恢复，仅通知。
/// </summary>
public sealed class LayoutGuard : IDisposable
{
    private readonly IDesktopIcons _desktop;
    private readonly object _lock = new();
    private readonly GuardOptions _options;
    private readonly Timer _pollTimer;
    private readonly LayoutRestoreService _restore;
    private readonly SnapshotStore _store;
    private bool _disposed;
    private string? _lastGridLabel;

    private TopologySignature? _lastSignature;
    private bool _running;

    // 漂移检测：基线 = 最近一次启动/成功恢复后的实际位置
    private readonly object _baselineLock = new();
    private Dictionary<string, (int X, int Y)> _baseline = new(StringComparer.OrdinalIgnoreCase);
    private DateTime _lastDriftCheck = DateTime.MinValue;
    private int _restoring;

    public LayoutGuard(IDesktopIcons desktop, SnapshotStore store, LayoutRestoreService restore,
        GuardOptions? options = null)
    {
        _desktop = desktop;
        _store = store;
        _restore = restore;
        _options = options ?? new GuardOptions();
        _pollTimer = new Timer(_ => Poll(), null, Timeout.Infinite, Timeout.Infinite);
    }

    /// <summary>拓扑变化检测间隔。</summary>
    public TimeSpan PollInterval { get; init; } = TimeSpan.FromSeconds(2);

    public bool IsRunning
    {
        get
        {
            lock (_lock)
            {
                return _running;
            }
        }
    }

    public void Dispose()
    {
        if (_disposed) return;

        _disposed = true;
        _pollTimer.Dispose();
    }

    /// <summary>守护产生的事件（拓扑变化、恢复成功/跳过）。</summary>
    public event Action<GuardNotification>? Notified;

    public void Start()
    {
        lock (_lock)
        {
            if (_running) return;

            try
            {
                _lastSignature = LayoutCaptureService.BuildTopology(ScreenProbe.ReadScreens());
                _lastGridLabel = CurrentGridLabel();
                Rebaseline();
                _lastDriftCheck = DateTime.UtcNow;
            }
            catch
            {
                _lastSignature = null;
                _lastGridLabel = null;
            }

            _running = true;
        }

        _pollTimer.Change(PollInterval, PollInterval);
        Notify(new GuardNotification($"守护已启动，当前签名 {_lastSignature?.Key ?? "未知"}"));
    }

    public void Stop()
    {
        lock (_lock)
        {
            _running = false;
        }

        _pollTimer.Change(Timeout.Infinite, Timeout.Infinite);
        Notify(new GuardNotification("守护已停止"));
    }

    /// <summary>外部信号（如 WM_DISPLAYCHANGE）指示拓扑可能变化。</summary>
    public void SignalTopologyChanged()
    {
        if (!IsRunning) return;

        Poll(true);
    }

    private void Poll(bool force = false)
    {
        if (!IsRunning) return;

        TopologySignature current;
        try
        {
            current = LayoutCaptureService.BuildTopology(ScreenProbe.ReadScreens());
        }
        catch
        {
            return; // 枚举失败（如拓扑切换瞬间），等待下一轮
        }

        bool changed;
        lock (_lock)
        {
            if (!_running) return;

            changed = _lastSignature == null || _lastSignature.Key != current.Key;
            if (changed || force) _lastSignature = current;
        }

        if (!changed && !force)
        {
            MaybeCheckDrift(current);
            return;
        }

        Notify(new GuardNotification($"检测到拓扑变化：{current.Key}"));
        _ = Task.Run(() => RestoreIfStableAsync(current));
    }

    /// <summary>等待稳定窗口后执行带保护的自动恢复。</summary>
    private async Task RestoreIfStableAsync(TopologySignature topology)
    {
        if (Interlocked.Exchange(ref _restoring, 1) != 0) return;

        try
        {
            var stableCount = 0;
            int? lastCount = null;
            var deadline = DateTime.UtcNow.AddSeconds(_options.StabilityTimeoutSeconds);
            while (DateTime.UtcNow < deadline)
            {
                int count;
                try
                {
                    count = _desktop.ReadIcons().Count;
                }
                catch
                {
                    count = -1; // ListView 不可用（Explorer 重启中）
                }

                if (count == lastCount && count > 0)
                {
                    stableCount++;
                    if (stableCount >= _options.StabilitySamples) break;
                }
                else
                {
                    stableCount = 0;
                    lastCount = count;
                }

                await Task.Delay(500);
            }

            if (stableCount < _options.StabilitySamples)
            {
                Notify(new GuardNotification("拓扑变化后图标数未稳定，已放弃自动恢复", true));
                return;
            }

            await RestoreWithProtectionAsync(topology);
        }
        catch (Exception ex)
        {
            Notify(new GuardNotification($"自动恢复异常：{ex.Message}", true));
        }
        finally
        {
            Interlocked.Exchange(ref _restoring, 0);
        }
    }

    /// <summary>网格/签名匹配 + 匹配质量保护的自动恢复。</summary>
    private async Task RestoreWithProtectionAsync(TopologySignature topology)
    {
        var currentIcons = _desktop.ReadIcons();
        var grid = LayoutCaptureService.InferGrid(currentIcons);
        var snapshot = _store.FindBestMatch(grid, topology);

        if (snapshot == null)
        {
            Notify(new GuardNotification("拓扑已变化，但当前拓扑/网格无可用快照，未恢复"));
            return;
        }

        var quality = MatchQualityCalculator.Calculate(
            snapshot.Layout.Icons.Select(i => i.Name).ToList(),
            currentIcons.Select(i => i.Name).ToList());

        if (!quality.IsAcceptable(_options.MinMatchRatio, _options.MaxCountDeviation))
        {
            Notify(new GuardNotification(
                $"匹配「{snapshot.Name}」质量不足（{quality}），已跳过自动恢复", true));
            return;
        }

        // 网格未变时（文档实测同网格 0 变化）仍需恢复：位置可能已被 Explorer 重排
        var result = await Task.Run(() => _restore.Restore(snapshot.Layout));
        _lastGridLabel = grid.Label;
        Rebaseline(); // 恢复后的实际位置成为新基线，避免同一漂移被反复触发
        var extra = result.RetriedCount > 0 ? $"，回读重试 {result.RetriedCount} 个" : "";
        if (result.ClampedCount > 0) extra += $"，坐标钳制 {result.ClampedCount} 个（超出当前屏幕）";
        if (result.Unsettled is { Count: > 0 } unsettled)
            extra += $"，其中 {unsettled.Count} 个未落位（Explorer 未接受）";

        Notify(new GuardNotification(
            $"已自动恢复「{snapshot.Name}」：{result.RestoredCount}/{result.CurrentIconCount} 个图标{extra}"));
    }

    /// <summary>拓扑未变时的布局漂移检测（低频）；达到阈值才走带保护的恢复流程。</summary>
    private void MaybeCheckDrift(TopologySignature topology)
    {
        if (!_options.DriftCheckEnabled) return;
        if (DateTime.UtcNow - _lastDriftCheck < TimeSpan.FromSeconds(_options.DriftCheckSeconds)) return;
        _lastDriftCheck = DateTime.UtcNow;
        if (Interlocked.CompareExchange(ref _restoring, 0, 0) != 0) return;

        IReadOnlyList<DesktopIconHandle> live;
        try
        {
            live = _desktop.ReadIcons();
        }
        catch
        {
            return; // Explorer 重启中：下一轮再测
        }

        Dictionary<string, (int X, int Y)> baseline;
        lock (_baselineLock) baseline = new Dictionary<string, (int X, int Y)>(_baseline, StringComparer.OrdinalIgnoreCase);
        if (baseline.Count == 0)
        {
            Rebaseline(live);
            return;
        }

        var drifted = LayoutDrift.CountDrifted(live, baseline, out var compared);
        if (!LayoutDrift.ShouldRestore(drifted, compared, _options.DriftThresholdRatio, _options.DriftMinimumIcons))
            return;

        Notify(new GuardNotification($"检测到布局漂移：{drifted}/{compared} 个图标偏离，正在自动恢复"));
        _ = Task.Run(() => RestoreIfStableAsync(topology));
    }

    private void Rebaseline()
    {
        try
        {
            Rebaseline(_desktop.ReadIcons());
        }
        catch
        {
            // 桌面不可读：保持旧基线
        }
    }

    private void Rebaseline(IReadOnlyList<DesktopIconHandle> live)
    {
        var baseline = new Dictionary<string, (int X, int Y)>(StringComparer.OrdinalIgnoreCase);
        foreach (var icon in live) baseline[icon.Name] = (icon.X, icon.Y);
        lock (_baselineLock) _baseline = baseline;
    }

    private string? CurrentGridLabel()
    {
        try
        {
            return LayoutCaptureService.InferGrid(_desktop.ReadIcons()).Label;
        }
        catch
        {
            return null;
        }
    }

    private void Notify(GuardNotification notification)
    {
        Notified?.Invoke(notification);
    }
}
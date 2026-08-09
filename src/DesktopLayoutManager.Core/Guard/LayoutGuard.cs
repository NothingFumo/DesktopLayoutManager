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
}

/// <summary>
/// 拓扑守护：监听拓扑变化（WM_DISPLAYCHANGE / 轮询），
/// 等待稳定窗口后按网格优先匹配快照并自动恢复。
/// 匹配质量不达标时不执行恢复，仅通知。
/// </summary>
public sealed class LayoutGuard : IDisposable
{
    private readonly DesktopListView _listView;
    private readonly SnapshotStore _store;
    private readonly LayoutRestoreService _restore;
    private readonly GuardOptions _options;
    private readonly Timer _pollTimer;
    private readonly object _lock = new();

    private TopologySignature? _lastSignature;
    private string? _lastGridLabel;
    private bool _running;
    private bool _disposed;

    /// <summary>拓扑变化检测间隔。</summary>
    public TimeSpan PollInterval { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>守护产生的事件（拓扑变化、恢复成功/跳过）。</summary>
    public event Action<GuardNotification>? Notified;

    public LayoutGuard(DesktopListView listView, SnapshotStore store, LayoutRestoreService restore, GuardOptions? options = null)
    {
        _listView = listView;
        _store = store;
        _restore = restore;
        _options = options ?? new GuardOptions();
        _pollTimer = new Timer(_ => Poll(), null, Timeout.Infinite, Timeout.Infinite);
    }

    public bool IsRunning
    {
        get { lock (_lock) { return _running; } }
    }

    public void Start()
    {
        lock (_lock)
        {
            if (_running)
            {
                return;
            }

            try
            {
                _lastSignature = LayoutCaptureService.BuildTopology(ScreenProbe.ReadScreens());
                _lastGridLabel = CurrentGridLabel();
            }
            catch
            {
                _lastSignature = null;
                _lastGridLabel = null;
            }

            _running = true;
        }

        _pollTimer.Change(TimeSpan.FromSeconds(2), PollInterval);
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
        if (!IsRunning)
        {
            return;
        }

        Poll(force: true);
    }

    private void Poll(bool force = false)
    {
        if (!IsRunning)
        {
            return;
        }

        TopologySignature current;
        try
        {
            current = LayoutCaptureService.BuildTopology(ScreenProbe.ReadScreens());
        }
        catch
        {
            return; // 枚举失败（如拓扑切换瞬间），等待下一轮
        }

        lock (_lock)
        {
            if (!_running)
            {
                return;
            }

            bool changed = _lastSignature == null || _lastSignature.Key != current.Key;
            if (!changed && !force)
            {
                return;
            }

            _lastSignature = current;
        }

        Notify(new GuardNotification($"检测到拓扑变化：{current.Key}"));
        _ = Task.Run(() => RestoreIfStableAsync(current));
    }

    /// <summary>等待稳定窗口后执行带保护的自动恢复。</summary>
    private async Task RestoreIfStableAsync(TopologySignature topology)
    {
        try
        {
            int stableCount = 0;
            int? lastCount = null;
            var deadline = DateTime.UtcNow.AddSeconds(_options.StabilityTimeoutSeconds);
            while (DateTime.UtcNow < deadline)
            {
                int count;
                try
                {
                    count = _listView.ReadIcons().Count;
                }
                catch
                {
                    count = -1; // ListView 不可用（Explorer 重启中）
                }

                if (count == lastCount && count > 0)
                {
                    stableCount++;
                    if (stableCount >= _options.StabilitySamples)
                    {
                        break;
                    }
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
                Notify(new GuardNotification("拓扑变化后图标数未稳定，已放弃自动恢复", IsError: true));
                return;
            }

            await RestoreWithProtectionAsync(topology);
        }
        catch (Exception ex)
        {
            Notify(new GuardNotification($"自动恢复异常：{ex.Message}", IsError: true));
        }
    }

    /// <summary>网格/签名匹配 + 匹配质量保护的自动恢复。</summary>
    private async Task RestoreWithProtectionAsync(TopologySignature topology)
    {
        var currentIcons = _listView.ReadIcons();
        var grid = LayoutCaptureService.InferGrid(currentIcons);
        var snapshot = _store.FindBestMatch(grid, topology, currentMode: null);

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
                $"匹配「{snapshot.Name}」质量不足（{quality}），已跳过自动恢复", IsError: true));
            return;
        }

        // 网格未变时（文档实测同网格 0 变化）仍需恢复：位置可能已被 Explorer 重排
        var result = await Task.Run(() => _restore.Restore(snapshot.Layout));
        _lastGridLabel = grid.Label;
        Notify(new GuardNotification(
            $"已自动恢复「{snapshot.Name}」：{result.RestoredCount}/{result.CurrentIconCount} 个图标"));
    }

    private string? CurrentGridLabel()
    {
        try
        {
            return LayoutCaptureService.InferGrid(_listView.ReadIcons()).Label;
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

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _pollTimer.Dispose();
    }
}

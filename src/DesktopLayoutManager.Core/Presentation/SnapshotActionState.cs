namespace DesktopLayoutManager.Core.Presentation;

/// <summary>
///     快照页的选择驱动状态：哪些按钮可用、是否显示预览空态。
///     两个壳共用，避免"选中才启用"的规则各写一份。
/// </summary>
public readonly record struct SnapshotActionState(bool HasSelection, bool HasPendingDrag)
{
    public bool CanRestore => HasSelection;

    public bool CanExport => HasSelection;

    public bool CanToggleScreenshot => HasSelection;

    public bool CanRevertDrag => HasSelection || HasPendingDrag;

    public bool CanDelete => HasSelection;

    public bool ShowPreviewEmpty => !HasSelection;

    public static SnapshotActionState From(bool hasSelection, bool hasPendingDrag = false)
    {
        return new SnapshotActionState(hasSelection, hasPendingDrag);
    }
}

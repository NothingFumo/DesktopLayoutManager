using System.Text;
using DesktopLayoutManager.Core.Model;
using Microsoft.Win32;

namespace DesktopLayoutManager.Core.Registry;

/// <summary>
/// 桌面 Shell Bag 注册表读写（HKCU\Software\Microsoft\Windows\Shell\Bags\1\Desktop）。
/// 视图状态值：FFlags、IconSize、Sort、LogicalViewMode、Mode、GroupView。
/// </summary>
public sealed class ShellBagStore
{
    public const string DesktopBagKey = @"Software\Microsoft\Windows\Shell\Bags\1\Desktop";

    /// <summary>读取当前 <c>IconLayouts</c> 原始字节；不存在时返回 null。</summary>
    public byte[]? ReadIconLayouts()
    {
        using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(DesktopBagKey);
        return key?.GetValue("IconLayouts") as byte[];
    }

    /// <summary>读取视图状态。</summary>
    public ViewState ReadViewState()
    {
        using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(DesktopBagKey);
        if (key == null)
        {
            return new ViewState();
        }

        return new ViewState
        {
            FFlags = GetUInt(key, "FFlags"),
            IconSize = GetInt(key, "IconSize"),
            Sort = key.GetValue("Sort") as byte[],
            LogicalViewMode = GetInt(key, "LogicalViewMode"),
            Mode = GetInt(key, "Mode"),
            GroupView = GetInt(key, "GroupView")
        };
    }

    /// <summary>写入 <c>IconLayouts</c>（实验性；写入前应备份原值）。</summary>
    public void WriteIconLayouts(byte[] data)
    {
        using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(DesktopBagKey, true);
        key.SetValue("IconLayouts", data, RegistryValueKind.Binary);
    }

    /// <summary>读取全部 <c>ItemPos_*</c>（图标名 → 位置字节）。用于隐藏前快照。</summary>
    public Dictionary<string, byte[]> ReadItemPositions()
    {
        var result = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(DesktopBagKey);
        if (key == null)
        {
            return result;
        }

        const string prefix = "ItemPos_";
        foreach (var name in key.GetValueNames())
        {
            if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                && key.GetValue(name) is byte[] bytes)
            {
                result[name[prefix.Length..]] = bytes;
            }
        }

        return result;
    }

    /// <summary>写回 <c>ItemPos_*</c>（图标名 → 位置字节）。用于显示后恢复原位置。</summary>
    public void WriteItemPositions(IReadOnlyDictionary<string, byte[]> positions)
    {
        if (positions.Count == 0)
        {
            return;
        }

        using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(DesktopBagKey, true);
        foreach (var kv in positions)
        {
            key.SetValue("ItemPos_" + kv.Key, kv.Value, RegistryValueKind.Binary);
        }
    }

    /// <summary>删除整个桌面 Bag 键（需先停止 Explorer；删除前先备份/保留视图值）。</summary>
    public void DeleteDesktopBag()
    {
        using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\Shell\Bags", true);
        key?.DeleteSubKeyTree("1", throwOnMissingSubKey: false);
    }

    /// <summary>重建桌面 Bag 键并写回视图状态（缓存重置流程的第 5 步）。</summary>
    public void RestoreViewState(ViewState state)
    {
        using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(DesktopBagKey, true);
        key.SetValue("FFlags", unchecked((int)state.FFlags), Microsoft.Win32.RegistryValueKind.DWord);
        key.SetValue("IconSize", state.IconSize, Microsoft.Win32.RegistryValueKind.DWord);
        if (state.Sort != null)
        {
            key.SetValue("Sort", state.Sort, Microsoft.Win32.RegistryValueKind.Binary);
        }

        key.SetValue("LogicalViewMode", state.LogicalViewMode, Microsoft.Win32.RegistryValueKind.DWord);
        key.SetValue("Mode", state.Mode, Microsoft.Win32.RegistryValueKind.DWord);
        key.SetValue("GroupView", state.GroupView, Microsoft.Win32.RegistryValueKind.DWord);
    }

    private static uint GetUInt(RegistryKey key, string name) =>
        key.GetValue(name) is int i ? unchecked((uint)i) : 0u;

    private static int GetInt(RegistryKey key, string name) =>
        key.GetValue(name) is int v ? v : 0;

    /// <summary>把视图状态写成与文档一致的格式化文本（诊断用）。</summary>
    public static string FormatViewState(ViewState v)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"FFlags          0x{v.FFlags:X8}");
        sb.AppendLine($"IconSize        {v.IconSize}");
        sb.AppendLine($"LogicalViewMode {v.LogicalViewMode}");
        sb.AppendLine($"Mode            {v.Mode}");
        sb.AppendLine($"GroupView       {v.GroupView}");
        sb.AppendLine($"Sort            {(v.Sort == null ? "<none>" : BitConverter.ToString(v.Sort))}");
        return sb.ToString();
    }
}

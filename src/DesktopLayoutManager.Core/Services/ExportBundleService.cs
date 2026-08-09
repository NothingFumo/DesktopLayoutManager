using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using DesktopLayoutManager.Core.Model;
using DesktopLayoutManager.Core.Registry;

namespace DesktopLayoutManager.Core.Services;

/// <summary>
/// 文档兼容导出包（对齐《桌面布局全过程与脚本》adasda文 目录结构）：
/// desktop-icon-layout.json/.txt、screens.json/.txt、IconLayouts.bin、
/// HKCU-Shell-Bags-1-Desktop.reg、summary.json/.txt、SHA256SUMS.csv。
/// 产物可与文档脚本互操作、可脱离应用手动恢复。
/// </summary>
public sealed class ExportBundleService
{
    private readonly ShellBagStore _shellBag;
    private readonly BackupService _backup;

    public ExportBundleService(ShellBagStore shellBag, BackupService backup)
    {
        _shellBag = shellBag;
        _backup = backup;
    }

    /// <summary>导出快照为文档兼容目录，返回目录路径。</summary>
    public string Export(Snapshot snapshot)
    {
        var dir = Path.Combine(_backup.BackupRoot, $"desktop-layout-export-{snapshot.CreatedAt:yyyyMMdd-HHmmss}");
        Directory.CreateDirectory(dir);

        // desktop-icon-layout.json：文档格式（Name/Index/X/Y）
        var icons = snapshot.Layout.Icons.Select((icon, i) => new
        {
            Name = icon.Name,
            Index = i,
            X = icon.PositionX,
            Y = icon.PositionY
        }).ToList();
        File.WriteAllText(Path.Combine(dir, "desktop-icon-layout.json"),
            JsonSerializer.Serialize(icons, new JsonSerializerOptions { WriteIndented = true }));

        var txt = string.Join(Environment.NewLine,
            icons.OrderBy(i => i.Y).ThenBy(i => i.X).Select(i => $"{i.Index,4}  {i.X,5}  {i.Y,5}  {i.Name}"));
        File.WriteAllText(Path.Combine(dir, "desktop-icon-layout.txt"), txt);

        // screens.json / screens.txt
        var screens = snapshot.Screens.Select(s => new
        {
            s.DeviceName,
            s.IsPrimary,
            Bounds = $"{s.Bounds.X},{s.Bounds.Y},{s.Bounds.Width},{s.Bounds.Height}",
            WorkingArea = $"{s.WorkingArea.X},{s.WorkingArea.Y},{s.WorkingArea.Width},{s.WorkingArea.Height}",
            s.BitsPerPixel
        }).ToList();
        File.WriteAllText(Path.Combine(dir, "screens.json"),
            JsonSerializer.Serialize(screens, new JsonSerializerOptions { WriteIndented = true }));
        File.WriteAllText(Path.Combine(dir, "screens.txt"),
            string.Join(Environment.NewLine, screens.Select(s => $"{s.DeviceName} primary={s.IsPrimary} {s.Bounds}")));

        // IconLayouts.bin：快照字节优先，缺省取当前注册表
        var layoutBytes = snapshot.IconLayoutsBytes ?? _shellBag.ReadIconLayouts();
        if (layoutBytes != null)
        {
            File.WriteAllBytes(Path.Combine(dir, "IconLayouts.bin"), layoutBytes);
        }

        // HKCU-Shell-Bags-1-Desktop.reg
        var regFile = Path.Combine(dir, "HKCU-Shell-Bags-1-Desktop.reg");
        using (var p = Process.Start(new ProcessStartInfo(
                   "reg.exe",
                   $"export \"{ShellBagStore.DesktopBagKey}\" \"{regFile}\" /y")
               {
                   UseShellExecute = false,
                   CreateNoWindow = true
               }))
        {
            p?.WaitForExit(10_000);
        }

        // summary.json / summary.txt
        var summary = new
        {
            SavedAt = snapshot.CreatedAt.ToString("o"),
            Folder = dir,
            ModeAssumption = snapshot.Screens.Count == 1 ? "single-screen / PC screen only" : "multiple screens detected",
            ScreenCount = snapshot.Screens.Count,
            IconCount = snapshot.Layout.Icons.Count,
            Columns = snapshot.Layout.Grid.Columns,
            Rows = snapshot.Layout.Grid.Rows,
            IconLayoutsBytes = layoutBytes?.Length ?? 0
        };
        File.WriteAllText(Path.Combine(dir, "summary.json"),
            JsonSerializer.Serialize(summary, new JsonSerializerOptions { WriteIndented = true }));
        File.WriteAllText(Path.Combine(dir, "summary.txt"),
            string.Join(Environment.NewLine, summary.GetType().GetProperties()
                .Select(p => $"{p.Name}: {p.GetValue(summary)}")));

        BackupService.WriteChecksums(dir);
        return dir;
    }
}

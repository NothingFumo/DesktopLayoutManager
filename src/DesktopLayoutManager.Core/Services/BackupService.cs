using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;

namespace DesktopLayoutManager.Core.Services;

/// <summary>
///     备份服务：任何写操作前调用，生成带时间戳的备份目录（复用文档脚本三结构 + SHA256 校验和）。
/// </summary>
public sealed class BackupService
{
    public const string ShellBagsDesktopKey = @"HKCU\Software\Microsoft\Windows\Shell\Bags\1\Desktop";
    public const string ShellBagsKey = @"HKCU\Software\Microsoft\Windows\Shell\Bags\1";
    public const string ExplorerStreamsKey = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Streams\Desktop";

    public BackupService(string backupRoot)
    {
        BackupRoot = backupRoot;
    }

    public string BackupRoot { get; }

    /// <summary>创建一次完整备份（Shell Bag 导出 + 原始 IconLayouts + 屏幕状态），返回目录路径。</summary>
    public string CreateBackup()
    {
        var dir = Path.Combine(BackupRoot, $"desktop-layout-backup-{DateTime.Now:yyyyMMdd-HHmmss}");
        Directory.CreateDirectory(dir);

        var exports = new[]
        {
            (Key: ShellBagsDesktopKey, File: "01-HKCU-Shell-Bags-1-Desktop.reg"),
            (Key: ShellBagsKey, File: "02-HKCU-Shell-Bags-1.reg"),
            (Key: ExplorerStreamsKey, File: "03-HKCU-Explorer-Streams-Desktop.reg")
        };

        var status = new List<object>();
        foreach (var (key, file) in exports)
        {
            var target = Path.Combine(dir, file);
            using var p = Process.Start(new ProcessStartInfo("reg.exe", $"export \"{key}\" \"{target}\" /y")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            });
            p!.WaitForExit(10_000);
            status.Add(new
            {
                RegistryKey = key,
                File = file,
                p.ExitCode,
                Exists = File.Exists(target),
                Bytes = File.Exists(target) ? new FileInfo(target).Length : 0
            });
        }

        // 原始 IconLayouts
        using (var reg = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                   @"Software\Microsoft\Windows\Shell\Bags\1\Desktop"))
        {
            if (reg?.GetValue("IconLayouts") is byte[] layout)
                File.WriteAllBytes(Path.Combine(dir, "IconLayouts.bin"), layout);
        }

        // 屏幕状态
        var screens = ScreenProbe.ReadScreens().Select(s => new
        {
            s.DeviceName,
            s.IsPrimary,
            Bounds = s.Bounds.ToString(),
            WorkingArea = s.WorkingArea.ToString(),
            s.BitsPerPixel
        }).ToList();
        File.WriteAllText(Path.Combine(dir, "screens.json"),
            JsonSerializer.Serialize(screens, new JsonSerializerOptions { WriteIndented = true }));

        File.WriteAllText(Path.Combine(dir, "export-status.json"),
            JsonSerializer.Serialize(status, new JsonSerializerOptions { WriteIndented = true }));

        WriteChecksums(dir);
        return dir;
    }

    /// <summary>为目录内所有文件生成 SHA256SUMS.csv。</summary>
    public static void WriteChecksums(string dir)
    {
        var sumsFile = Path.Combine(dir, "SHA256SUMS.csv");
        if (File.Exists(sumsFile)) File.Delete(sumsFile);

        var lines = new List<string> { "File,Algorithm,Hash" };
        foreach (var file in Directory.EnumerateFiles(dir).Where(f => Path.GetFileName(f) != "SHA256SUMS.csv")
                     .OrderBy(Path.GetFileName))
        {
            var hash = Compat.ConvertPolyfill.ToHexString(new Func<byte[], byte[]>(b => { using var sha = System.Security.Cryptography.SHA256.Create(); return sha.ComputeHash(b); })(File.ReadAllBytes(file))).ToLowerInvariant();
            lines.Add($"{Path.GetFileName(file)},SHA256,{hash}");
        }

        File.WriteAllLines(sumsFile, lines);
    }
}
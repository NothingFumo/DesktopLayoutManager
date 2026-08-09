namespace DesktopLayoutManager.Core.Services;

/// <summary>
/// 名称归一化：二进制记录名带扩展名（Microsoft Edge.lnk），桌面 ListView 显示名不带
/// （Microsoft Edge），配对时忽略扩展名后缀。CLSID 特殊项（::{...}）映射为本地化显示名
/// （此电脑/回收站/控制面板），与桌面显示一致。
/// </summary>
public static class NameNormalizer
{
    private const int MaxExtensionLength = 6;

    /// <summary>CLSID 路径 → 桌面显示名（系统图标本地化名称）。</summary>
    private static readonly Dictionary<string, string> ClsidDisplayNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["::{20D04FE0-3AEA-1069-A2D8-08002B30309D}"] = "此电脑",
        ["::{645FF040-5081-101B-9F08-00AA002F954E}"] = "回收站",
        ["::{5399E694-6CE5-4D6C-8FCE-1D8870FDCBA0}"] = "控制面板"
    };

    /// <summary>归一化：CLSID 特殊项映射显示名；其余去扩展名后缀。</summary>
    public static string Normalize(string name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return name;
        }

        // CLSID 特殊项 → 显示名
        if (ClsidDisplayNames.TryGetValue(name.Trim(), out var displayName))
        {
            return displayName;
        }

        int dot = name.LastIndexOf('.');
        if (dot <= 0 || dot >= name.Length - 1)
        {
            return name;
        }

        var ext = name[(dot + 1)..];
        if (ext.Length <= MaxExtensionLength && ext.All(char.IsLetterOrDigit))
        {
            return name[..dot];
        }

        return name;
    }

    /// <summary>归一化相等比较（忽略扩展名、忽略大小写）。</summary>
    public static bool Matches(string a, string b) =>
        string.Equals(Normalize(a), Normalize(b), StringComparison.OrdinalIgnoreCase);
}

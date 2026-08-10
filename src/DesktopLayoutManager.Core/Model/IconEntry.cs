namespace DesktopLayoutManager.Core.Model;

/// <summary>图标名称的规范化形式（去除 .lnk/.url 等显示后缀）。</summary>
public enum IconKind
{
    /// <summary>普通快捷方式/文件（.lnk、.url、.exe、文档等）。</summary>
    Item,

    /// <summary>目录（桌面上的文件夹）。</summary>
    Folder,

    /// <summary>系统特殊项（如 "::{CLSID}" 形式的此电脑、回收站）。</summary>
    Special
}

/// <summary>
///     桌面上的一个图标条目。名称是恢复时的匹配键（按名称恢复比按索引稳定）。
/// </summary>
public sealed record IconEntry(
    string Name,
    int PositionX,
    int PositionY,
    int Column,
    int Row,
    IconKind Kind);
namespace DesktopLayoutManager.Core.Model;

/// <summary>
///     当前工作区下图标可占的列×行，是 <c>IconLayouts</c> 的分节键（如 020x009）。
/// </summary>
public sealed record Grid(int Columns, int Rows)
{
    public string Label => $"{Columns:D3}x{Rows:D3}";

    public override string ToString()
    {
        return Label;
    }
}
using DesktopLayoutManager.Core.Model;

namespace DesktopLayoutManager.Core.Services;

/// <summary>
///     守护历史的一行（展示用）：连续重复的同类事件折叠成一行并带次数，
///     级别映射到框架无关的 ARGB，两个壳各自转成自己的 Color。
/// </summary>
public sealed record GuardHistoryRow(
    DateTimeOffset Time,
    GuardEventLevel Level,
    string Message,
    int RepeatCount)
{
    public string TimeText => Time.ToString("MM-dd HH:mm:ss");

    public string LevelText => Level switch
    {
        GuardEventLevel.Success => "成功",
        GuardEventLevel.Warning => "警告",
        GuardEventLevel.Error => "错误",
        _ => "信息"
    };

    /// <summary>重复次数标识（仅 &gt;1 显示）。</summary>
    public string RepeatText => RepeatCount > 1 ? $"×{RepeatCount}" : "";

    public Argb Color => Level switch
    {
        GuardEventLevel.Success => new Argb(255, 16, 124, 16),
        GuardEventLevel.Warning => new Argb(255, 190, 120, 0),
        GuardEventLevel.Error => new Argb(255, 200, 60, 60),
        _ => new Argb(255, 110, 110, 110)
    };
}

/// <summary>
///     守护历史的展示构建：按时间倒序、可按级别过滤、连续重复（级别+消息相同）折叠。
///     存储层保留原始记录，折叠只发生在展示层。
/// </summary>
public static class GuardHistoryView
{
    public static IReadOnlyList<GuardHistoryRow> Build(
        IReadOnlyList<GuardEvent> events, GuardEventLevel? level = null, int max = 100)
    {
        var rows = new List<GuardHistoryRow>();
        for (var i = events.Count - 1; i >= 0 && rows.Count < max; i--)
        {
            var e = events[i];
            if (level != null && e.Level != level) continue;

            var last = rows.Count > 0 ? rows[rows.Count - 1] : null;
            if (last != null && last.Level == e.Level && last.Message == e.Message)
            {
                rows[rows.Count - 1] = last with { RepeatCount = last.RepeatCount + 1 }; // 保留最新一次的时间
                continue;
            }

            rows.Add(new GuardHistoryRow(e.Time, e.Level, e.Message, 1));
        }

        return rows;
    }
}

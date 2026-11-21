using DesktopLayoutManager.Core.Services;

namespace DesktopLayoutManager.Tests;

/// <summary>守护历史展示：倒序、级别过滤、连续重复折叠、上限。</summary>
public class GuardHistoryViewTests
{
    private static readonly DateTimeOffset Base = new(2026, 11, 21, 10, 0, 0, TimeSpan.FromHours(8));

    private static GuardEvent Ev(int minutes, GuardEventLevel level, string message)
    {
        return new GuardEvent(Base.AddMinutes(minutes), level, message);
    }

    [Fact]
    public void 连续重复_折叠为一行并保留最新时间()
    {
        var events = new List<GuardEvent>
        {
            Ev(0, GuardEventLevel.Info, "守护已启动"),
            Ev(1, GuardEventLevel.Info, "守护已启动"),
            Ev(2, GuardEventLevel.Info, "守护已启动"),
            Ev(3, GuardEventLevel.Success, "已恢复")
        };

        var rows = GuardHistoryView.Build(events);

        Assert.Equal(2, rows.Count);
        Assert.Equal("已恢复", rows[0].Message);
        Assert.Equal("守护已启动", rows[1].Message);
        Assert.Equal(3, rows[1].RepeatCount);
        Assert.Equal("×3", rows[1].RepeatText);
        Assert.Equal(Base.AddMinutes(2).ToString("MM-dd HH:mm:ss"), rows[1].TimeText); // 最新一次（Ev2）
    }

    [Fact]
    public void 被其它事件隔开的相同消息_不折叠()
    {
        var events = new List<GuardEvent>
        {
            Ev(0, GuardEventLevel.Info, "A"),
            Ev(1, GuardEventLevel.Info, "B"),
            Ev(2, GuardEventLevel.Info, "A")
        };

        var rows = GuardHistoryView.Build(events);

        Assert.Equal(3, rows.Count);
        Assert.Equal(["A", "B", "A"], rows.Select(r => r.Message).ToArray());
        Assert.All(rows, r => Assert.Equal(1, r.RepeatCount));
    }

    [Fact]
    public void 级别不同_同名消息不折叠()
    {
        var events = new List<GuardEvent>
        {
            Ev(0, GuardEventLevel.Info, "同步"),
            Ev(1, GuardEventLevel.Error, "同步")
        };

        var rows = GuardHistoryView.Build(events);

        Assert.Equal(2, rows.Count);
    }

    [Fact]
    public void 级别过滤_只保留该级别()
    {
        var events = new List<GuardEvent>
        {
            Ev(0, GuardEventLevel.Info, "信息"),
            Ev(1, GuardEventLevel.Error, "错误一"),
            Ev(2, GuardEventLevel.Error, "错误一"),
            Ev(3, GuardEventLevel.Error, "错误二")
        };

        var rows = GuardHistoryView.Build(events, GuardEventLevel.Error);

        Assert.Equal(2, rows.Count);
        Assert.Equal("错误二", rows[0].Message); // Ev3 最新
        Assert.Equal("错误一", rows[1].Message);
        Assert.Equal(2, rows[1].RepeatCount);
        Assert.All(rows, r => Assert.Equal(GuardEventLevel.Error, r.Level));
    }

    [Fact]
    public void 上限_按最新优先截断()
    {
        var events = Enumerable.Range(0, 10)
            .Select(i => Ev(i, GuardEventLevel.Info, $"事件{i}"))
            .ToList();

        var rows = GuardHistoryView.Build(events, max: 3);

        Assert.Equal(3, rows.Count);
        Assert.Equal(["事件9", "事件8", "事件7"], rows.Select(r => r.Message).ToArray());
    }

    [Fact]
    public void 空历史_返回空()
    {
        Assert.Empty(GuardHistoryView.Build([]));
    }
}

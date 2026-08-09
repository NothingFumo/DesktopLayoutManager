using System.Text.Json;

namespace DesktopLayoutManager.Core.Services;

/// <summary>守护事件级别。</summary>
public enum GuardEventLevel
{
    Info,
    Success,
    Warning,
    Error
}

/// <summary>守护历史条目。</summary>
public sealed record GuardEvent(DateTimeOffset Time, GuardEventLevel Level, string Message);

/// <summary>
/// 守护历史存储：追加/读取/清空，持久化最近 100 条（JSON Lines）。
/// 供概览页与守护页回溯"守护刚才做了什么"。
/// </summary>
public sealed class GuardHistoryStore
{
    private readonly string _filePath;
    private readonly int _maxEntries;

    public GuardHistoryStore(string directory, int maxEntries = 100)
    {
        _filePath = Path.Combine(directory, "guard-history.jsonl");
        _maxEntries = maxEntries;
    }

    public void Append(string message, GuardEventLevel level = GuardEventLevel.Info)
    {
        var entry = new GuardEvent(DateTimeOffset.Now, level, message);
        var lines = File.Exists(_filePath)
            ? File.ReadAllLines(_filePath).ToList()
            : [];
        lines.Add(JsonSerializer.Serialize(entry));
        if (lines.Count > _maxEntries)
        {
            lines.RemoveRange(0, lines.Count - _maxEntries);
        }

        File.WriteAllLines(_filePath, lines);
    }

    public IReadOnlyList<GuardEvent> Load()
    {
        if (!File.Exists(_filePath))
        {
            return [];
        }

        var result = new List<GuardEvent>();
        foreach (var line in File.ReadAllLines(_filePath))
        {
            try
            {
                if (JsonSerializer.Deserialize<GuardEvent>(line) is { } e)
                {
                    result.Add(e);
                }
            }
            catch (JsonException)
            {
                // 跳过损坏行
            }
        }

        return result;
    }

    public void Clear()
    {
        if (File.Exists(_filePath))
        {
            File.Delete(_filePath);
        }
    }
}

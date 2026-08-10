using System.Text.Json;
using System.Text.Json.Serialization;
using DesktopLayoutManager.Core.Model;

namespace DesktopLayoutManager.Core.Services;

/// <summary>
/// 快照持久化：JSON 文件存储，兼容文档的 desktop-icon-layout.json 字段（Name/Index/X/Y 可缺省），
/// 并扩展 Grid/Topology/ViewState/IconLayouts 字段。文件按拓扑签名自动匹配。
/// </summary>
public sealed class SnapshotStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly string _directory;

    public SnapshotStore(string directory)
    {
        _directory = directory;
        Directory.CreateDirectory(directory);
    }

    public string DirectoryPath => _directory;

    public IReadOnlyList<Snapshot> List()
    {
        if (!Directory.Exists(_directory))
        {
            return [];
        }

        return Directory.EnumerateFiles(_directory, "snapshot-*.json")
            .Select(TryLoad)
            .Where(s => s != null)
            .Select(s => s!)
            .OrderByDescending(s => s.CreatedAt)
            .ToList();
    }

    public Snapshot? Load(string id) => List().FirstOrDefault(s => s.Id == id);

    /// <summary>从任意路径加载快照 JSON（CLI --restore 用）。</summary>
    public static Snapshot? LoadFromFile(string path) => TryLoad(path);

    /// <summary>序列化快照并写入指定路径（CLI --capture 用；与快照目录格式一致）。</summary>
    public static void SaveToFile(string path, Snapshot snapshot)
    {
        string? directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var json = JsonSerializer.Serialize(snapshot with { SourceFile = path }, JsonOptions);
        File.WriteAllText(path, json);
    }

    public string Save(Snapshot snapshot)
    {
        var path = Path.Combine(_directory, $"snapshot-{snapshot.CreatedAt:yyyyMMdd-HHmmss}-{snapshot.Id[..8]}.json");
        var json = JsonSerializer.Serialize(snapshot with { SourceFile = path }, JsonOptions);
        File.WriteAllText(path, json);
        return path;
    }

    public bool Delete(string id)
    {
        var snapshot = Load(id);
        if (snapshot?.SourceFile != null && File.Exists(snapshot.SourceFile))
        {
            File.Delete(snapshot.SourceFile);
            return true;
        }

        return false;
    }

    /// <summary>按拓扑签名匹配快照；无匹配时返回 null。</summary>
    public Snapshot? MatchByTopology(TopologySignature topology)
    {
        return List().FirstOrDefault(s => s.Topology.Key == topology.Key);
    }

    /// <summary>
    /// 自动恢复的最优匹配：模式覆盖 &gt; 网格相同 &gt; 拓扑签名相同。
    /// 文档实测同网格模式间布局不变（扩展/仅电脑/复制），网格匹配可减少快照矩阵。
    /// </summary>
    public Snapshot? FindBestMatch(Grid grid, TopologySignature topology, DisplayMode? currentMode = null)
    {
        var snapshots = List();

        if (currentMode != null)
        {
            var byOverride = snapshots.FirstOrDefault(s => s.DisplayModeOverride == currentMode);
            if (byOverride != null)
            {
                return byOverride;
            }
        }

        if (grid.Columns > 0 && grid.Rows > 0)
        {
            var byGrid = snapshots.FirstOrDefault(s => s.Layout.Grid.Columns == grid.Columns && s.Layout.Grid.Rows == grid.Rows);
            if (byGrid != null)
            {
                return byGrid;
            }
        }

        return snapshots.FirstOrDefault(s => s.Topology.Key == topology.Key);
    }

    private static Snapshot? TryLoad(string path)
    {
        try
        {
            return JsonSerializer.Deserialize<Snapshot>(File.ReadAllText(path), JsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

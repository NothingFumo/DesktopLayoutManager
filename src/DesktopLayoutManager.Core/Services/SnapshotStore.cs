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

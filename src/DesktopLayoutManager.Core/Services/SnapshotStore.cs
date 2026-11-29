using System.Text.Json;
using System.Text.Json.Serialization;
using DesktopLayoutManager.Core.Model;

namespace DesktopLayoutManager.Core.Services;

/// <summary>
///     快照持久化：JSON 文件存储，兼容文档的 desktop-icon-layout.json 字段（Name/Index/X/Y 可缺省），
///     并扩展 Grid/Topology/ViewState/IconLayouts 字段。文件按拓扑签名自动匹配。
/// </summary>
public sealed class SnapshotStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public SnapshotStore(string directory)
    {
        DirectoryPath = directory;
        Directory.CreateDirectory(directory);
    }

    public string DirectoryPath { get; }

    public IReadOnlyList<Snapshot> List()
    {
        if (!Directory.Exists(DirectoryPath)) return [];

        return Directory.EnumerateFiles(DirectoryPath, "snapshot-*.json")
            .Select(TryLoad)
            .Where(s => s != null)
            .Select(s => s!)
            .OrderByDescending(s => s.CreatedAt)
            .ToList();
    }

    public Snapshot? Load(string id)
    {
        return List().FirstOrDefault(s => s.Id == id);
    }

    /// <summary>从任意路径加载快照 JSON（CLI --restore 用）。</summary>
    public static Snapshot? LoadFromFile(string path)
    {
        return TryLoad(path);
    }

    /// <summary>序列化快照并写入指定路径（CLI --capture 用；与快照目录格式一致）。</summary>
    public static void SaveToFile(string path, Snapshot snapshot)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

        var json = JsonSerializer.Serialize(snapshot with { SourceFile = path }, JsonOptions);
        File.WriteAllText(path, json);
    }

    public string Save(Snapshot snapshot)
    {
        var path = Path.Combine(DirectoryPath,
            $"snapshot-{snapshot.CreatedAt:yyyyMMdd-HHmmss}-{snapshot.Id.Substring(0, 8)}.json");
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
using System.Text.Json;

namespace DesktopLayoutManager.Core.Services;

/// <summary>
/// 图标分组存储：组 + 名称归一化 → 组 ID 归属。持久化于 <c>icon-groups.json</c>。
/// 用途仅为批量显隐的快捷选择；改名后图标自动脱组（名称是唯一键）。
/// </summary>
public sealed class IconGroupStore
{
    public sealed record GroupInfo(string Id, string Name);

    private readonly string _filePath;
    private List<GroupInfo> _groups = [];
    private Dictionary<string, string> _assignments = new(StringComparer.OrdinalIgnoreCase);

    public IconGroupStore(string filePath)
    {
        _filePath = filePath;
        Load();
    }

    public IReadOnlyList<GroupInfo> Groups => _groups;

    /// <summary>名称归一化 → 组 ID；未分配返回 null。</summary>
    public string? GroupOf(string normalizedName)
        => _assignments.TryGetValue(normalizedName, out var groupId) ? groupId : null;

    /// <summary>组 ID → 组名。</summary>
    public string? GroupName(string? groupId)
        => _groups.FirstOrDefault(g => g.Id == groupId)?.Name;

    /// <summary>组内全部图标（名称归一化键）。</summary>
    public IReadOnlyList<string> IconsIn(string groupId)
        => _assignments.Where(kv => kv.Value == groupId).Select(kv => kv.Key).ToList();

    /// <summary>创建组；重名抛 InvalidOperationException。</summary>
    public GroupInfo Create(string name)
    {
        name = name.Trim();
        if (name.Length == 0)
        {
            throw new ArgumentException("分组名称不能为空", nameof(name));
        }

        if (_groups.Any(g => string.Equals(g.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException($"分组“{name}”已存在");
        }

        var group = new GroupInfo(Guid.NewGuid().ToString("N")[..8], name);
        _groups.Add(group);
        Save();
        return group;
    }

    /// <summary>重命名组；重名抛 InvalidOperationException。</summary>
    public void Rename(string groupId, string name)
    {
        name = name.Trim();
        if (name.Length == 0)
        {
            throw new ArgumentException("分组名称不能为空", nameof(name));
        }

        var group = _groups.FirstOrDefault(g => g.Id == groupId)
            ?? throw new InvalidOperationException("分组不存在");
        if (_groups.Any(g => g.Id != groupId && string.Equals(g.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException($"分组“{name}”已存在");
        }

        _groups[_groups.IndexOf(group)] = group with { Name = name };
        Save();
    }

    /// <summary>删除组并清空归属。</summary>
    public void Delete(string groupId)
    {
        _groups.RemoveAll(g => g.Id == groupId);
        var stale = _assignments.Where(kv => kv.Value == groupId).Select(kv => kv.Key).ToList();
        foreach (var key in stale)
        {
            _assignments.Remove(key);
        }

        Save();
    }

    /// <summary>分配图标到组（groupId 为 null 时移出分组）。</summary>
    public void Assign(string normalizedName, string? groupId)
    {
        if (groupId != null && !_groups.Any(g => g.Id == groupId))
        {
            throw new InvalidOperationException("分组不存在");
        }

        if (groupId == null)
        {
            _assignments.Remove(normalizedName);
        }
        else
        {
            _assignments[normalizedName] = groupId;
        }

        Save();
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(_filePath))
            {
                return;
            }

            using var doc = JsonDocument.Parse(File.ReadAllText(_filePath),
                new JsonDocumentOptions { AllowTrailingCommas = true });
            var root = doc.RootElement;
            if (root.TryGetProperty("groups", out var groups))
            {
                _groups = groups.EnumerateArray()
                    .Select(g => new GroupInfo(
                        g.GetProperty("id").GetString() ?? "",
                        g.GetProperty("name").GetString() ?? ""))
                    .Where(g => g.Id.Length > 0)
                    .ToList();
            }

            if (root.TryGetProperty("assignments", out var assignments))
            {
                _assignments = assignments.EnumerateObject()
                    .ToDictionary(kv => kv.Name, kv => kv.Value.GetString() ?? "", StringComparer.OrdinalIgnoreCase);
            }
        }
        catch
        {
            _groups = [];
            _assignments = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }
    }

    private void Save()
    {
        var payload = new
        {
            groups = _groups.Select(g => new { g.Id, g.Name }).ToList(),
            assignments = _assignments
        };
        var json = JsonSerializer.Serialize(payload, new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        });
        string? directory = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var temporary = _filePath + ".tmp";
        File.WriteAllText(temporary, json);
        File.Move(temporary, _filePath, overwrite: true);
    }
}

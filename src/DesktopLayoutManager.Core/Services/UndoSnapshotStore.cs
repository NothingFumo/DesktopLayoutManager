using DesktopLayoutManager.Core.Model;

namespace DesktopLayoutManager.Core.Services;

/// <summary>
/// 撤销快照存储：恢复操作前自动保存当前现场（保留最近 1 个），供"撤销上次恢复"。
/// </summary>
public sealed class UndoSnapshotStore
{
    private readonly string _directory;

    public UndoSnapshotStore(string snapshotsRoot)
    {
        _directory = Path.Combine(snapshotsRoot, "undo");
    }

    /// <summary>保存撤销快照（覆盖旧的）。</summary>
    public void Save(Snapshot snapshot)
    {
        Directory.CreateDirectory(_directory);
        foreach (var old in Directory.EnumerateFiles(_directory, "*.json"))
        {
            File.Delete(old);
        }

        var store = new SnapshotStore(_directory);
        store.Save(snapshot with { Name = "撤销快照" });
    }

    /// <summary>读取撤销快照；不存在返回 null。</summary>
    public Snapshot? Load()
    {
        if (!Directory.Exists(_directory))
        {
            return null;
        }

        var store = new SnapshotStore(_directory);
        return store.List().FirstOrDefault();
    }

    public void Clear()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    public bool Exists => Load() != null;
}

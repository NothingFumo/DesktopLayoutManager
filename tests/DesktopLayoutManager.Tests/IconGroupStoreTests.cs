using DesktopLayoutManager.Core.Services;

namespace DesktopLayoutManager.Tests;

public class IconGroupStoreTests
{
    private static IconGroupStore NewStore(out string path)
    {
        path = Path.Combine(Path.GetTempPath(), $"icongroups-{Guid.NewGuid():N}.json");
        return new IconGroupStore(path);
    }

    [Fact]
    public void Create_Assign_PersistsAcrossReload()
    {
        var store = NewStore(out var path);
        var group = store.Create("工作");
        store.Assign("counter-strike-2", group.Id);

        var reloaded = new IconGroupStore(path);
        Assert.Equal("工作", reloaded.GroupName(group.Id));
        Assert.Equal(group.Id, reloaded.GroupOf("counter-strike-2"));

        File.Delete(path);
    }

    [Fact]
    public void Create_DuplicateName_Throws()
    {
        var store = NewStore(out var path);
        store.Create("工作");
        Assert.Throws<InvalidOperationException>(() => store.Create("工作"));
        Assert.Throws<InvalidOperationException>(() => store.Create(" 工作 ")); // 空白归一

        File.Delete(path);
    }

    [Fact]
    public void Rename_UpdatesName_KeepsAssignments()
    {
        var store = NewStore(out var path);
        var group = store.Create("工作");
        store.Assign("steam", group.Id);

        store.Rename(group.Id, "常用");
        Assert.Equal("常用", store.GroupName(group.Id));
        Assert.Equal(group.Id, store.GroupOf("steam"));

        File.Delete(path);
    }

    [Fact]
    public void Delete_ClearsAssignments()
    {
        var store = NewStore(out var path);
        var group = store.Create("工作");
        store.Assign("steam", group.Id);

        store.Delete(group.Id);
        Assert.Empty(store.Groups);
        Assert.Null(store.GroupOf("steam"));

        File.Delete(path);
    }

    [Fact]
    public void Assign_Null_RemovesFromGroup()
    {
        var store = NewStore(out var path);
        var group = store.Create("工作");
        store.Assign("steam", group.Id);

        store.Assign("steam", null);
        Assert.Null(store.GroupOf("steam"));

        File.Delete(path);
    }

    [Fact]
    public void IconsIn_ReturnsOnlyGroupMembers()
    {
        var store = NewStore(out var path);
        var work = store.Create("工作");
        var other = store.Create("众");
        store.Assign("a", work.Id);
        store.Assign("b", other.Id);
        store.Assign("c", work.Id);

        var icons = store.IconsIn(work.Id);
        Assert.Equal(2, icons.Count);
        Assert.Contains("a", icons);
        Assert.Contains("c", icons);

        File.Delete(path);
    }

    [Fact]
    public void CorruptFile_LoadsEmpty()
    {
        var path = Path.Combine(Path.GetTempPath(), $"icongroups-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, "{{{ 不是 JSON");
        var store = new IconGroupStore(path);

        Assert.Empty(store.Groups);
        Assert.Null(store.GroupOf("anything"));

        File.Delete(path);
    }
}

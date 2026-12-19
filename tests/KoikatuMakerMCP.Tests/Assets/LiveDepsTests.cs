using KoikatuMakerMCP.Maker.Assets;
using Xunit;

namespace KoikatuMakerMCP.Tests.Assets;

public sealed class LiveDepsTests
{
    private static readonly ModInfo Alpha = new("alpha.pack", "Alpha Pack", "1.0", "Anna");
    private static readonly ModInfo Beta = new("beta.pack", "Beta Hairs", "2.0", "Bob");

    private static LiveUse Use(string where, int cat, int rid, string? guid = null, int slot = 0, ModInfo? mod = null, bool inList = true)
        => new() { Where = where, Category = cat, Rid = rid, Guid = guid, Slot = slot, Mod = mod, InList = inList };

    [Fact]
    public void GroupsByModAndCountsVanilla()
    {
        var r = LiveDeps.Group(new[]
        {
            Use("hair back", 101, 3),
            Use("outfit 0 top", 105, 100000010, "alpha.pack", 4, Alpha),
            Use("outfit 0 bottom", 106, 100000011, "alpha.pack", 5, Alpha),
            Use("accessory slot 2", 124, 100000012, "beta.pack", 1, Beta),
        });
        Assert.Equal(1, r.VanillaItems);
        Assert.Equal(2, r.Mods.Count);
        Assert.Equal("alpha.pack", r.Mods[0].Mod.Guid); // more uses first
        Assert.Equal(2, r.Mods[0].Uses.Count);
        Assert.Empty(r.Unresolved);
    }

    [Fact]
    public void ModRangeIdWithoutMappingAndMissingRowsAreUnresolvedNotVanilla()
    {
        var r = LiveDeps.Group(new[]
        {
            Use("face nose", 414, 100000500),
            Use("hair front", 102, 100000600, "beta.pack", 2, Beta, inList: false),
            Use("body sunburn", 422, 0),
        });
        Assert.Equal(2, r.Unresolved.Count);
        Assert.Equal(1, r.VanillaItems);
        Assert.Empty(r.Mods);
    }

    [Fact]
    public void ModRangeBoundary()
    {
        Assert.False(LiveDeps.IsModRange(99999999));
        Assert.True(LiveDeps.IsModRange(100000000));
    }

    [Fact]
    public void ModWithoutManifestInfoStillGroupsByGuid()
    {
        var r = LiveDeps.Group(new[] { Use("x", 105, 100000001, "gone.mod", 1) });
        Assert.Equal("gone.mod", Assert.Single(r.Mods).Mod.Guid);
    }
}

public sealed class RestartCheckTests
{
    private static readonly DateTime Launch = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    private static ArchiveFile F(string path, int hoursAfterLaunch) => new() { Path = path, NewestUtc = Launch.AddHours(hoursAfterLaunch) };

    [Fact]
    public void FilesNewerThanLaunchNeedARestart()
    {
        var rep = RestartCheck.Evaluate(new[] { F(@"C:\mods\a.zipmod", -5), F(@"C:\mods\sub\new.zipmod", 2) }, Launch, new[] { @"C:\mods\a.zipmod" }, 10);
        Assert.True(rep.RestartNeeded);
        Assert.Equal(new[] { "new.zipmod" }, rep.ChangedSinceLaunch);
        Assert.Equal(2, rep.Scanned);
        Assert.Equal(1, rep.NotLoadedByPath);
    }

    [Fact]
    public void UnchangedFilesNeedNoRestartEvenWhenNotLoadedByPath()
    {
        var rep = RestartCheck.Evaluate(new[] { F(@"C:\mods\old-dup.zipmod", -100) }, Launch, new string[0], 10);
        Assert.False(rep.RestartNeeded);
        Assert.Equal(1, rep.NotLoadedByPath);
    }

    [Fact]
    public void NameListIsCappedButCountIsNot()
    {
        var files = Enumerable.Range(0, 5).Select(i => F($@"C:\mods\n{i}.zipmod", 1)).ToList();
        var rep = RestartCheck.Evaluate(files, Launch, new string[0], 2);
        Assert.Equal(2, rep.ChangedSinceLaunch.Count);
        Assert.Equal(5, rep.ChangedCount);
    }

    [Fact]
    public void PathMatchIgnoresCase()
    {
        var rep = RestartCheck.Evaluate(new[] { F(@"C:\Mods\A.zipmod", -1) }, Launch, new[] { @"c:\mods\a.zipmod" }, 10);
        Assert.Equal(0, rep.NotLoadedByPath);
    }
}

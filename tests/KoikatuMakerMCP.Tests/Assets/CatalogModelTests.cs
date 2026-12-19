using KoikatuMakerMCP.Maker.Assets;
using Xunit;

namespace KoikatuMakerMCP.Tests.Assets;

public sealed class CatalogModelTests
{
    private static readonly ModInfo Alpha = new("alpha.pack", "Alpha Pack", "1.0", "Anna");
    private static readonly ModInfo Beta = new("beta.pack", "Beta Hairs", "2.0", "Bob");

    private static CatalogRow Row(int cat, int rid, string name, ModInfo? mod, int slot, string sex = "1", string parent = "0")
    {
        return new CatalogRow
        {
            Category = cat, Rid = rid, Mod = mod, Slot = slot, Name = name, NameLower = name.ToLowerInvariant(), Sex = sex,
            Parent = parent, ThumbAB = "a", ThumbTex = "b",
            Stable = mod == null ? StableId.Format(null, slot) : StableId.Format(mod.Guid, slot),
        };
    }

    private static CatalogIndex Sample()
    {
        var ix = new CatalogIndex();
        ix.Add(Row(102, 100000002, "Cat ears", Beta, 2));
        ix.Add(Row(102, 100000001, "Ponytail", Alpha, 1));
        ix.Add(Row(102, 5, "Bangs", null, 5));
        ix.Add(Row(102, 3, "Ponytail short", null, 3));
        ix.Add(Row(105, 1, "Sailor top", null, 1, sex: "3"));
        ix.Add(Row(105, 2, "Male shirt", null, 2, sex: "2"));
        ix.Add(Row(105, 100000009, "School shirt", Alpha, 9));
        ix.Seal();
        return ix;
    }

    [Fact]
    public void SealOrdersByCategoryThenVanillaThenModThenSlot()
    {
        var ix = Sample();
        var order = ix.Rows.Where(r => r.Category == 102).Select(r => r.Stable).ToList();
        Assert.Equal(new[] { "vanilla:3", "vanilla:5", "alpha.pack:1", "beta.pack:2" }, order);
    }

    [Fact]
    public void EmptyQueryPaginatesWithTotal()
    {
        var ix = Sample();
        var r = ix.Search(new CatalogQuery { Categories = new List<int> { 102 }, Limit = 2 });
        Assert.Equal(4, r.Total);
        Assert.Equal(2, r.Rows.Count);
        var r2 = ix.Search(new CatalogQuery { Categories = new List<int> { 102 }, Limit = 2, Offset = 2 });
        Assert.Equal(new[] { "alpha.pack:1", "beta.pack:2" }, r2.Rows.Select(x => x.Stable));
        Assert.Empty(ix.Search(new CatalogQuery { Categories = new List<int> { 102 }, Offset = 99 }).Rows);
    }

    [Fact]
    public void RanksExactThenPrefixThenSubstring()
    {
        var ix = Sample();
        var r = ix.Search(new CatalogQuery { Text = "ponytail" });
        Assert.Equal(new[] { "alpha.pack:1", "vanilla:3" }, r.Rows.Select(x => x.Stable));
        Assert.Equal(2, r.Total);
    }

    [Fact]
    public void EveryTokenMustMatchSomeField()
    {
        var ix = Sample();
        Assert.Single(ix.Search(new CatalogQuery { Text = "ponytail anna" }).Rows);
        Assert.Empty(ix.Search(new CatalogQuery { Text = "ponytail zzz" }).Rows);
    }

    [Fact]
    public void MatchesStableIdAndModName()
    {
        var ix = Sample();
        Assert.Equal("beta.pack:2", ix.Search(new CatalogQuery { Text = "beta.pack:2" }).Rows[0].Stable);
        Assert.Single(ix.Search(new CatalogQuery { Text = "beta hairs" }).Rows);
    }

    [Fact]
    public void SourceAndModFilters()
    {
        var ix = Sample();
        Assert.Equal(2, ix.Search(new CatalogQuery { Categories = new List<int> { 102 }, Source = "vanilla" }).Total);
        Assert.Equal(2, ix.Search(new CatalogQuery { Categories = new List<int> { 102 }, Source = "mod" }).Total);
        Assert.Equal(1, ix.Search(new CatalogQuery { Source = "alpha.pack", Categories = new List<int> { 102 } }).Total);
        Assert.Equal(1, ix.Search(new CatalogQuery { Mod = "bob" }).Total);
        Assert.Equal(2, ix.Search(new CatalogQuery { Mod = "alpha" }).Total);
    }

    [Fact]
    public void SexFilterHidesRowsTheSexCannotUse()
    {
        var ix = Sample();
        var female = ix.Search(new CatalogQuery { Categories = new List<int> { 105 }, Sex = "female" }).Rows.Select(r => r.Name);
        Assert.Contains("Sailor top", female);
        Assert.DoesNotContain("Male shirt", female);
        var male = ix.Search(new CatalogQuery { Categories = new List<int> { 105 }, Sex = "male" }).Rows.Select(r => r.Name);
        Assert.Contains("Male shirt", male);
        Assert.DoesNotContain("Sailor top", male);
        Assert.Equal(3, ix.Search(new CatalogQuery { Categories = new List<int> { 105 } }).Total);
    }

    [Fact]
    public void LookupByRuntimeAndStableId()
    {
        var ix = Sample();
        Assert.Equal("alpha.pack:1", ix.Get(102, 100000001)!.Stable);
        Assert.Null(ix.Get(105, 100000001));
        Assert.Equal(100000001, ix.GetByStable(102, "alpha.pack:1")!.Rid);
        Assert.Null(ix.GetByStable(105, "alpha.pack:1"));
        Assert.Equal(2, ix.CountIn(105, false));
    }

    [Fact]
    public void CompactRowCarriesUntrustedNameAsPlainData()
    {
        var row = Row(102, 5, "Evil\nname {\"x\":1}", Alpha, 4, sex: "3");
        row.ThumbAB = "0";
        var d = row.ToCompact();
        Assert.Equal("alpha.pack:4", d["id"]);
        Assert.Equal("hair_front", d["cat"]);
        Assert.Equal("female", d["usableBy"]);
        Assert.Equal(false, d["thumb"]);
        Assert.Equal("Evil\nname {\"x\":1}", d["name"]);
    }

    [Fact]
    public void CloseMatchSuggestsNearIdsAndNames()
    {
        var best = CloseMatch.Best("hair_frnt", AssetCategories.All.Select(c => c.Name), 3);
        Assert.Equal("hair_front", best[0]);
        Assert.Contains("face_eyebrow", CloseMatch.Best("eyebrow", AssetCategories.All.Select(c => c.Name), 5));
        Assert.Empty(CloseMatch.Best("qqqqqqqqqqqq", new[] { "abc", "def" }, 3));
    }
}

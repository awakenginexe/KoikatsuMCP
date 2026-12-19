using KoikatuMakerMCP.Maker.Bones;
using Xunit;

namespace KoikatuMakerMCP.Tests.Bones;

public sealed class BoneCatalogTests
{
    [Fact]
    public void ListedNamesAreUniqueAndEveryConcreteNameResolves()
    {
        var all = BoneCatalog.AllNames().ToList();
        Assert.Equal(all.Count, all.Distinct(StringComparer.Ordinal).Count());
        foreach (var e in BoneCatalog.All)
        {
            Assert.NotNull(BoneCatalog.Find(e.ListName));
            foreach (var n in e.Names()) Assert.Equal(e.Id, BoneCatalog.Find(n)!.Entry.Id);
        }
    }

    [Fact]
    public void EntriesHaveSaneRangesGroupsAndText()
    {
        foreach (var e in BoneCatalog.All)
        {
            Assert.True(BoneCatalog.IsGroup(e.Group), e.Id + " group " + e.Group);
            Assert.False(string.IsNullOrWhiteSpace(e.Label), e.Id);
            Assert.False(string.IsNullOrWhiteSpace(e.Effect), e.Id);
            Assert.True(e.ScaleMin > 0 && e.ScaleMin < 1, e.Id + " min");
            Assert.True(e.ScaleMax > 1 && e.ScaleMax <= BoneCatalog.ExtraScaleMax, e.Id + " max");
            Assert.True(e.LengthMax == 0 || e.LengthMax > 1, e.Id + " length");
        }
        Assert.All(BoneCatalog.Groups, g => Assert.Contains(BoneCatalog.All, e => e.Group == g));
    }

    [Fact]
    public void EntriesThatNameANativeSliderAreReallyDrivenByTheNativeSet()
    {
        foreach (var e in BoneCatalog.All.Where(x => x.Vanilla != null))
            Assert.True(e.Driver != null, e.Id + " says " + e.Vanilla + " but is not in the vanilla bone sets");
    }

    [Fact]
    public void PairShorthandExpandsToBothSides()
    {
        var r = BoneCatalog.Find("cf_s_thigh01_LR")!;
        Assert.Equal(new[] { "cf_s_thigh01_L", "cf_s_thigh01_R" }, r.Names);
        Assert.Single(BoneCatalog.Find("cf_s_thigh01_L")!.Names);
        Assert.Single(BoneCatalog.Find("cf_n_height")!.Names);
        Assert.Null(BoneCatalog.Find("cf_s_thigh01"));
        Assert.Null(BoneCatalog.Find("CF_S_THIGH01_L"));
    }

    [Fact]
    public void CollisionAndGenitalBonesAreNotOffered()
    {
        Assert.DoesNotContain(BoneCatalog.AllNames(), n => n.StartsWith("cf_hit_") || n.Contains("kokan") || n.Contains("ana"));
    }

    [Fact]
    public void SuggestFindsTyposAndIgnoresNonsense()
    {
        Assert.Contains("cf_s_thigh01_L", BoneCatalog.Suggest("cf_s_thigh1_L", 4));
        Assert.Contains("cf_s_thigh01_L", BoneCatalog.Suggest("CF_S_THIGH01_l", 4));
        Assert.Empty(BoneCatalog.Suggest("zzzzzzzzzzzzzzzz", 4));
        Assert.True(BoneCatalog.Suggest("thigh", 3).Count <= 3);
    }

    [Fact]
    public void QueryMatchesNameLabelAndGroupTokens()
    {
        var thigh = BoneCatalog.All.Where(e => BoneCatalog.Matches(e, "thigh")).ToList();
        Assert.NotEmpty(thigh);
        Assert.All(BoneCatalog.All.Where(e => BoneCatalog.Matches(e, "LEG thigh")), e => Assert.Equal("leg", e.Group));
        Assert.Equal(BoneCatalog.All.Count, BoneCatalog.All.Count(e => BoneCatalog.Matches(e, "")));
    }

    [Fact]
    public void VanillaSetsHaveTheDocumentedSizesAndNoOverlapProblems()
    {
        Assert.Equal(86, VanillaBones.Body.Length);
        Assert.Equal(59, VanillaBones.Head.Length);
        Assert.Equal("body", VanillaBones.Driver(VanillaBones.Body[0]));
        Assert.Null(VanillaBones.Driver("cf_j_hips_not_there"));
    }
}

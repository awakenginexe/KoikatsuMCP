using KoikatuMakerMCP.Maker.Assets;
using Xunit;

namespace KoikatuMakerMCP.Tests.Assets;

public sealed class StableIdTests
{
    [Theory]
    [InlineData("vanilla:12", StableKind.Vanilla, null, 12)]
    [InlineData("com.some.mod:7", StableKind.Mod, "com.some.mod", 7)]
    [InlineData("runtime:100000123", StableKind.Runtime, null, 100000123)]
    [InlineData("42", StableKind.Numeric, null, 42)]
    [InlineData("  vanilla:0  ", StableKind.Vanilla, null, 0)]
    public void ParsesAllForms(string text, StableKind kind, string? guid, int slot)
    {
        var id = StableId.Parse(text);
        Assert.Equal(kind, id.Kind);
        Assert.Equal(guid, id.Guid);
        Assert.Equal(slot, id.Slot);
        Assert.True(id.IsValid);
    }

    [Fact]
    public void SplitsAtTheLastColon()
    {
        var id = StableId.Parse("weird:guid:with:colons:9");
        Assert.Equal(StableKind.Mod, id.Kind);
        Assert.Equal("weird:guid:with:colons", id.Guid);
        Assert.Equal(9, id.Slot);
    }

    [Fact]
    public void GuidIsCaseSensitiveAndKeptVerbatim()
    {
        Assert.Equal("Abc.Def:3", StableId.Parse("Abc.Def:3").ToString());
        Assert.NotEqual(StableId.Parse("Abc.Def:3").Guid, StableId.Parse("abc.def:3").Guid);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(":5")]
    [InlineData("guid:")]
    [InlineData("guid:-1")]
    [InlineData("guid:abc")]
    [InlineData("-3")]
    [InlineData("1.5")]
    public void RejectsMalformed(string? text)
    {
        Assert.False(StableId.Parse(text!).IsValid);
    }

    [Fact]
    public void FormatRoundTrips()
    {
        Assert.Equal("vanilla:5", StableId.Format(null, 5));
        Assert.Equal("a.b:5", StableId.Format("a.b", 5));
        Assert.Equal("runtime:100000007", StableId.FormatRuntime(100000007));
        foreach (var s in new[] { "vanilla:5", "a.b:5", "runtime:100000007", "17" })
            Assert.Equal(s, StableId.Parse(s).ToString());
    }
}

public sealed class AssetCategoriesTests
{
    [Fact]
    public void NumbersAreUnique()
    {
        var nos = AssetCategories.All.Select(c => c.No).ToList();
        Assert.Equal(nos.Count, nos.Distinct().Count());
        var names = AssetCategories.All.Select(c => c.Name).ToList();
        Assert.Equal(names.Count, names.Distinct().Count());
    }

    [Theory]
    [InlineData("hair_front", 102)]
    [InlineData("HAIR_BACK", 101)]
    [InlineData("hair_option", 104)]
    [InlineData("shoes", 112)]
    [InlineData("clothes_panties", 108)]
    [InlineData("acc_groin", 130)]
    [InlineData("105", 105)]
    [InlineData("face_eyebrow", 406)]
    public void FindsByNameAliasOrNumber(string text, int no)
    {
        Assert.Equal(no, AssetCategories.Find(text)!.No);
    }

    [Fact]
    public void UnknownIsNull()
    {
        Assert.Null(AssetCategories.Find("nonsense"));
        Assert.Null(AssetCategories.Find(""));
        Assert.Null(AssetCategories.Find("99999"));
    }

    [Fact]
    public void GroupsExpandToEveryMember()
    {
        Assert.Equal(10, AssetCategories.FindMany("accessory").Count);
        Assert.Equal(4, AssetCategories.FindMany("hair").Count(c => c.Apply == "hair"));
        Assert.Single(AssetCategories.FindMany("clothes_top"));
        Assert.Empty(AssetCategories.FindMany("zzz"));
    }

    [Fact]
    public void ApplyTargetsMapToCategories()
    {
        Assert.Equal(112, AssetTarget.Find("shoes_indoor")!.Category);
        Assert.Equal(7, AssetTarget.Find("shoes_indoor")!.Index);
        Assert.Equal(8, AssetTarget.Find("shoes_outdoor")!.Index);
        Assert.Equal(104, AssetTarget.Find("hair_option")!.Category);
        Assert.Equal(-1, AssetTarget.Find("accessory")!.Index);
        Assert.Null(AssetTarget.Find("face_eyebrow"));
    }

    [Fact]
    public void TopPartCategoryDependsOnTopKind()
    {
        Assert.Equal(200, AssetTarget.PartCategory(1, 0));
        Assert.Equal(202, AssetTarget.PartCategory(1, 2));
        Assert.Equal(211, AssetTarget.PartCategory(2, 1));
        Assert.Equal(0, AssetTarget.PartCategory(0, 1));
        Assert.Equal(0, AssetTarget.PartCategory(1, 3));
    }
}

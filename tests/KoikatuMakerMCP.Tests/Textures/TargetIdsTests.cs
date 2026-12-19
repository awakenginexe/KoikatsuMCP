using KoikatuMakerMCP.Maker;
using Xunit;

namespace KoikatuMakerMCP.Tests;

public sealed class TargetIdsTests
{
    [Theory]
    [InlineData("body", "Body", 0)]
    [InlineData("face", "Face", 0)]
    [InlineData("eye_l", "EyeL", 0)]
    [InlineData("eyebrow", "Eyebrow", 0)]
    [InlineData("clothes:top", "Clothes", 0)]
    [InlineData("clothes:shoes_outer", "Clothes", 8)]
    [InlineData("clothes_sub:c", "ClothesSub", 2)]
    [InlineData("hair:front", "Hair", 1)]
    [InlineData("hair:3", "Hair", 3)]
    [InlineData("acc:12", "Accessory", 12)]
    [InlineData(" Face ", "Face", 0)]
    public void ParsesAndRoundTrips(string text, string kind, int index)
    {
        Assert.True(TargetIds.TryParse(text, out var r, out var error), error);
        Assert.Equal(Enum.Parse<TexTargetKind>(kind), r.Kind);
        Assert.Equal(index, r.Index);
        Assert.True(TargetIds.TryParse(TargetIds.Format(r), out var again, out _));
        Assert.Equal(r.Kind, again.Kind);
        Assert.Equal(r.Index, again.Index);
    }

    [Theory]
    [InlineData("")]
    [InlineData("clothes")]
    [InlineData("clothes:hat")]
    [InlineData("clothes:9")]
    [InlineData("hair:4")]
    [InlineData("hair:-1")]
    [InlineData("hair:x")]
    [InlineData("acc:")]
    [InlineData("acc:abc")]
    [InlineData("acc:-1")]
    [InlineData("../face")]
    [InlineData("face:1")]
    public void RejectsGarbage(string text)
    {
        Assert.False(TargetIds.TryParse(text, out _, out var error));
        Assert.False(string.IsNullOrEmpty(error));
    }

    [Fact]
    public void MechanismsAndModes()
    {
        Assert.Equal(Mechanism.Ksox, TargetIds.MechanismOf(TexTargetKind.Face));
        Assert.Equal(Mechanism.Kcox, TargetIds.MechanismOf(TexTargetKind.Clothes));
        Assert.Equal(Mechanism.Me, TargetIds.MechanismOf(TexTargetKind.Hair));
        Assert.Equal(Mechanism.Me, TargetIds.MechanismOf(TexTargetKind.Accessory));
        Assert.Equal(new[] { "over", "under" }, TargetIds.Modes(TexTargetKind.Body));
        Assert.Equal(new[] { "under" }, TargetIds.Modes(TexTargetKind.Eyebrow));
    }

    [Fact]
    public void DirectClothingTexturesRequireMaterialReplacement()
    {
        foreach (var kind in new[] { TexTargetKind.Clothes, TexTargetKind.ClothesSub })
        {
            Assert.Equal(Mechanism.Me, TargetIds.MechanismOf(kind, true));
            Assert.Equal("replace", TargetIds.ResolveMode(kind, null, out _, true));
            Assert.Null(TargetIds.ResolveMode(kind, "overlay", out _, true));
            Assert.Equal("overlay", TargetIds.ResolveMode(kind, null, out _, false));
        }
    }

    [Fact]
    public void ResolveModeDefaultsAndRejects()
    {
        Assert.Equal("over", TargetIds.ResolveMode(TexTargetKind.Face, null, out _));
        Assert.Equal("under", TargetIds.ResolveMode(TexTargetKind.Face, "UNDER", out _));
        Assert.Null(TargetIds.ResolveMode(TexTargetKind.Face, "replace", out var err));
        Assert.False(string.IsNullOrEmpty(err));
        Assert.Equal("overlay", TargetIds.ResolveMode(TexTargetKind.Clothes, null, out _));
        Assert.Equal("replace", TargetIds.ResolveMode(TexTargetKind.Hair, null, out _));
    }

    [Fact]
    public void KsoxAndKcoxNames()
    {
        Assert.Equal("FaceOver", TargetIds.KsoxTypeName(TexTargetKind.Face, "over"));
        Assert.Equal("EyeUnderL", TargetIds.KsoxTypeName(TexTargetKind.EyeL, "under"));
        Assert.Equal("EyebrowUnder", TargetIds.KsoxTypeName(TexTargetKind.Eyebrow, "under"));
        Assert.Equal("BodyUnder", TargetIds.KsoxTypeName(TexTargetKind.Body, "under"));
        Assert.Equal("ct_clothesTop", TargetIds.KcoxId(TargetIds.Parse("clothes:top")));
        Assert.Equal("ct_top_parts_B", TargetIds.KcoxId(TargetIds.Parse("clothes_sub:b")));
    }

    [Fact]
    public void SafeNameHasNoPathCharacters()
    {
        foreach (string id in new[] { "clothes:top", "acc:3", "hair:front" })
            Assert.Matches("^[a-z0-9_-]+$", TargetIds.SafeName(id));
    }
}

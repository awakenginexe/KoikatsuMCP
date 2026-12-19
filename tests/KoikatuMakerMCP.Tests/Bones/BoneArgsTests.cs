using KoikatuMakerMCP.Core;
using KoikatuMakerMCP.Maker.Bones;
using Xunit;

namespace KoikatuMakerMCP.Tests.Bones;

public sealed class BoneArgsTests
{
    private static Dictionary<string, object> Obj(params (string, object)[] kv) => kv.ToDictionary(x => x.Item1, x => x.Item2);
    private static List<object> Vec(double x, double y, double z) => new() { x, y, z };

    [Fact]
    public void PairKeyExpandsAndNumberScaleIsUniform()
    {
        var edits = BoneArgs.ParseSet(Obj(("cf_s_thigh01_LR", Obj(("scale", 1.2)))), null);
        Assert.Equal(new[] { "cf_s_thigh01_L", "cf_s_thigh01_R" }, edits.Select(e => e.Name));
        Assert.All(edits, e => { Assert.True(e.Scale!.Value.Is(1.2)); Assert.NotNull(e.Entry); Assert.Null(e.Length); });
    }

    [Fact]
    public void IntegersAndVectorsAreAccepted()
    {
        var e = BoneArgs.ParseSet(Obj(("cf_n_height", Obj(("scale", 1L)))), null).Single();
        Assert.True(e.Scale!.Value.Is(1));
        var v = BoneArgs.ParseSet(Obj(("cf_s_thigh01_L", Obj(("scale", Vec(1, 1.1, 1)), ("position", Vec(0, 0.01, 0)), ("rotation", Vec(0, 0, 5)), ("length", 1.1)))), null).Single();
        Assert.Equal(1.1, v.Scale!.Value.Y);
        Assert.Equal(0.01, v.Position!.Value.Y);
        Assert.Equal(5, v.Rotation!.Value.Z);
        Assert.Equal(1.1, v.Length);
    }

    [Fact]
    public void UnknownBoneGivesSuggestionsInTheErrorPayload()
    {
        var ex = Assert.Throws<CommandException>(() => BoneArgs.ParseSet(Obj(("cf_s_thigh1_L", Obj(("scale", 1.1)))), null));
        Assert.Equal(ErrorCodes.BadArgs, ex.Code);
        Assert.Contains("cf_s_thigh01_L", ex.Hint);
        var data = (Dictionary<string, object>)ex.Payload!;
        Assert.Equal("cf_s_thigh1_L", data["unknown"]);
        Assert.Contains("cf_s_thigh01_L", (List<string>)data["suggestions"]);
    }

    [Fact]
    public void NonCatalogBoneIsAcceptedOnlyWhenTheCharacterAlreadyCarriesIt()
    {
        var known = new HashSet<string> { "cf_j_custom" };
        var e = BoneArgs.ParseSet(Obj(("cf_j_custom", Obj(("scale", 1.1)))), known).Single();
        Assert.Null(e.Entry);
        Assert.Throws<CommandException>(() => BoneArgs.ParseSet(Obj(("cf_j_custom", Obj(("scale", 1.1)))), null));
    }

    [Theory]
    [InlineData("scale", "big")]
    [InlineData("scale", null)]
    [InlineData("length", "x")]
    [InlineData("position", 1.0)]
    [InlineData("rotation", "[0,0,0]")]
    public void WrongTypesAreRejected(string channel, object? value)
    {
        Assert.Throws<CommandException>(() => BoneArgs.ParseSet(Obj(("cf_n_height", Obj((channel, value!)))), null));
    }

    [Fact]
    public void BadShapesAreRejected()
    {
        void Bad(Dictionary<string, object> bones) => Assert.Equal(ErrorCodes.BadArgs, Assert.Throws<CommandException>(() => BoneArgs.ParseSet(bones, null)).Code);
        Bad(new());
        Bad(Obj(("cf_n_height", Obj())));                                    // empty spec
        Bad(Obj(("cf_n_height", "scale")));                                  // spec not an object
        Bad(Obj(("cf_n_height", Obj(("scael", 1.0)))));                      // unknown channel
        Bad(Obj(("cf_s_thigh01_LR", Obj(("scale", 1.1))), ("cf_s_thigh01_L", Obj(("scale", 1.2))))); // duplicate through pair
        Bad(Obj(("cf_n_height", Obj(("scale", new List<object> { 1.0, 1.0 })))));                    // 2 components
        Bad(Obj(("cf_n_height", Obj(("scale", double.NaN)))));
    }

    [Fact]
    public void TooManyBonesInOneCallIsRejected()
    {
        var edits = new Dictionary<string, object>();
        foreach (var e in BoneCatalog.All) edits[e.ListName] = Obj(("scale", 1.0));
        int concrete = BoneCatalog.AllNames().Count();
        if (concrete > BoneArgs.MaxBonesPerCall) Assert.Throws<CommandException>(() => BoneArgs.ParseSet(edits, null));
        else Assert.Equal(concrete, BoneArgs.ParseSet(edits, null).Count);
    }

    [Fact]
    public void SelectorExpandsGroupsAndNamesWithoutDuplicates()
    {
        Assert.Null(BoneArgs.ParseSelector(null, null, null));
        var sel = BoneArgs.ParseSelector(new List<object> { "cf_s_thigh01_LR", "cf_s_thigh01_L" }, null, null)!;
        Assert.Equal(2, sel.Count);
        var legs = BoneArgs.ParseSelector(null, "leg", null)!;
        Assert.Contains("cf_s_thigh01_R", legs);
        Assert.Throws<CommandException>(() => BoneArgs.ParseSelector(null, "tail", null));
        Assert.Throws<CommandException>(() => BoneArgs.ParseSelector(new List<object> { 5L }, null, null));
    }
}

public sealed class BoneRulesTests
{
    private static BoneEdit Edit(string name, double? scale = null, double? length = null, V3? pos = null, V3? rot = null) => new()
    {
        Name = name, Entry = BoneCatalog.Find(name)?.Entry, Scale = scale == null ? null : V3.Uniform(scale.Value), Length = length, Position = pos, Rotation = rot
    };

    [Fact]
    public void AbsoluteReplacesAndRelativeMultipliesOrAdds()
    {
        var cur = new BoneValues { Scale = V3.Uniform(1.2), Length = 1.5, Position = new V3(0.01, 0, 0), Rotation = new V3(10, 0, 0) };
        var e = Edit("cf_s_thigh01_L", 1.1, 2, new V3(0.02, 0, 0), new V3(5, 0, 0));
        var abs = BoneRules.Compose(cur, e, false);
        Assert.Equal(1.1, abs.Scale.X); Assert.Equal(2, abs.Length); Assert.Equal(0.02, abs.Position.X); Assert.Equal(5, abs.Rotation.X);
        var rel = BoneRules.Compose(cur, e, true);
        Assert.Equal(1.32, rel.Scale.X, 6); Assert.Equal(3, rel.Length, 6); Assert.Equal(0.03, rel.Position.X, 6); Assert.Equal(15, rel.Rotation.X);
        Assert.Equal(1.2, cur.Scale.X); // the input is never mutated
    }

    [Fact]
    public void UntouchedChannelsKeepTheirCurrentValue()
    {
        var cur = new BoneValues { Length = 1.4, Rotation = new V3(0, 3, 0) };
        var r = BoneRules.Compose(cur, Edit("cf_s_thigh01_L", 1.1), false);
        Assert.Equal(1.4, r.Length); Assert.Equal(3, r.Rotation.Y);
    }

    [Fact]
    public void ValidateEnforcesScaleLengthPositionAndRotationLimits()
    {
        var entry = BoneCatalog.Find("cf_s_thigh01_L")!.Entry;
        Assert.Empty(BoneRules.Validate("b", entry, new BoneValues { Scale = V3.Uniform(1.5), Length = 1.2 }));
        Assert.NotEmpty(BoneRules.Validate("b", entry, new BoneValues { Scale = V3.Uniform(entry.ScaleMax + 0.1) }));
        Assert.NotEmpty(BoneRules.Validate("b", entry, new BoneValues { Scale = V3.Uniform(0) }));
        Assert.NotEmpty(BoneRules.Validate("b", entry, new BoneValues { Length = 0.01 }));
        Assert.NotEmpty(BoneRules.Validate("b", entry, new BoneValues { Position = new V3(0, 0.31, 0) }));
        Assert.NotEmpty(BoneRules.Validate("b", entry, new BoneValues { Rotation = new V3(0, 0, 181) }));
        Assert.NotEmpty(BoneRules.Validate("b", entry, new BoneValues { Scale = V3.Uniform(double.NaN) }));
    }

    [Fact]
    public void LengthIsRefusedOnBonesThatHaveNoLengthChannel()
    {
        var noLength = BoneCatalog.All.First(e => e.LengthMax == 0);
        Assert.Single(BoneRules.Validate(noLength.Id, noLength, new BoneValues { Length = 1.2 }));
        Assert.Empty(BoneRules.Validate(noLength.Id, noLength, new BoneValues { Length = 1 }));
    }

    [Fact]
    public void HeightHasItsOwnRangeAndNonCatalogBonesAreBounded()
    {
        var h = BoneCatalog.Find("cf_n_height")!.Entry;
        Assert.Empty(BoneRules.Validate("h", h, new BoneValues { Scale = V3.Uniform(0.5) }));
        Assert.NotEmpty(BoneRules.Validate("h", h, new BoneValues { Scale = V3.Uniform(1.6) }));
        Assert.Empty(BoneRules.Validate("x", null, new BoneValues { Scale = V3.Uniform(5) }));
        Assert.NotEmpty(BoneRules.Validate("x", null, new BoneValues { Scale = V3.Uniform(7) }));
    }

    [Fact]
    public void WarningsCoverExtremesNonUniformAxesAndJoints()
    {
        var thigh = BoneCatalog.Find("cf_s_thigh01_L")!.Entry;
        Assert.Empty(BoneRules.Warnings("t", thigh, new BoneValues { Scale = V3.Uniform(1.1) }));
        Assert.Single(BoneRules.Warnings("t", thigh, new BoneValues { Scale = V3.Uniform(2.5) }));
        Assert.Single(BoneRules.Warnings("t", thigh, new BoneValues { Scale = new V3(1, 1.1, 1) }));
        var joint = BoneCatalog.All.First(e => e.IsJoint);
        Assert.Single(BoneRules.Warnings("j", joint, new BoneValues { Rotation = new V3(0, 0, 10) }));
    }

    [Fact]
    public void CoordinateSelectionParsesNamesIndexesAndRejectsTheRest()
    {
        Assert.Equal(CoordSel.Kind.All, CoordSel.Parse(null, 7).Mode);
        Assert.Equal(CoordSel.Kind.All, CoordSel.Parse("ALL", 7).Mode);
        Assert.Equal(CoordSel.Kind.Current, CoordSel.Parse("current", 7).Mode);
        Assert.Equal(2, CoordSel.Parse("Gym", 7).Index);
        Assert.Equal(5, CoordSel.Single("casual", 7, 0));
        Assert.Equal(3, CoordSel.Single("swimsuit", 7, 0));
        Assert.Equal(6, CoordSel.Single("current", 7, 6));
        Assert.Throws<CommandException>(() => CoordSel.Single("all", 7, 0));
        Assert.Throws<CommandException>(() => CoordSel.Single(long.MaxValue, 7, 0));
        Assert.Equal(3, CoordSel.Parse(3L, 7).Index);
        Assert.Equal(4, CoordSel.Parse("4", 7).Index);
        Assert.Throws<CommandException>(() => CoordSel.Parse(7L, 7));
        Assert.Throws<CommandException>(() => CoordSel.Parse("Kimono", 7));
        Assert.Throws<CommandException>(() => CoordSel.Parse(true, 7));
    }

    [Fact]
    public void SlotPlanningCoversSharedAndPerOutfitModifiers()
    {
        var all = CoordSel.Parse(null, 7);
        Assert.Equal(new[] { 0 }, all.PlanSlots(1, 2, 7, out var make));
        Assert.False(make);
        Assert.Equal(7, all.PlanSlots(7, 2, 7, out _).Length);

        var cur = CoordSel.Parse("current", 7);
        Assert.Equal(new[] { 5 }, cur.PlanSlots(1, 5, 7, out make));
        Assert.True(make); // a shared modifier must first be split per outfit
        Assert.Equal(new[] { 5 }, cur.PlanSlots(7, 5, 7, out make));
        Assert.False(make);
        Assert.Throws<CommandException>(() => cur.PlanSlots(3, 5, 7, out _));
    }
}

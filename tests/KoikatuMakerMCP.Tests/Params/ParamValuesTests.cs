using KoikatuMakerMCP.Maker;
using Xunit;

namespace KoikatuMakerMCP.Tests.Params;

public class ParamValuesTests
{
    private static readonly ParamRegistry Reg = ParamRegistry.Parse(RepoFiles.ParamsJson());
    private static long NoAssets(ParamDef d, object raw) => Convert.ToInt64(raw);

    [Theory]
    [InlineData("#FF8000", 1f, 128 / 255f, 0f, 1f)]
    [InlineData("#00000000", 0f, 0f, 0f, 0f)]
    [InlineData("ff0000cc", 1f, 0f, 0f, 0.8f)]
    public void Colour_text_parses(string text, float r, float g, float b, float a)
    {
        Assert.True(Colors.TryParse(text, out var c, out _));
        Assert.Equal(new[] { r, g, b, a }, c, new FloatCmp());
    }

    [Fact]
    public void Colour_array_parses_and_defaults_alpha()
    {
        Assert.True(Colors.TryParse(new List<object> { 0.5, 1L, 0L }, out var c, out _));
        Assert.Equal(new[] { 0.5f, 1f, 0f, 1f }, c, new FloatCmp());
    }

    [Theory]
    [InlineData("#12345")]
    [InlineData("#GG0000")]
    [InlineData(12L)]
    public void Bad_colour_text_is_rejected(object raw)
    {
        Assert.False(Colors.TryParse(raw, out _, out var err));
        Assert.False(string.IsNullOrEmpty(err));
    }

    [Fact]
    public void Colour_array_rejects_255_scale()
    {
        Assert.False(Colors.TryParse(new List<object> { 255L, 0L, 0L }, out _, out var err));
        Assert.Contains("#RRGGBB", err);
    }

    [Fact]
    public void Colour_roundtrips_through_text()
    {
        Assert.True(Colors.TryParse("#12AB34CD", out var c, out _));
        Assert.Equal("#12AB34CD", Colors.Format(c));
    }

    [Fact]
    public void Float_range_follows_slider_unlocker()
    {
        var d = Reg.Get("face.head.width");
        Assert.Equal(1.7, (double)ParamValues.Coerce(d, 1.7, true, NoAssets));
        var e = Assert.Throws<ParamException>(() => ParamValues.Coerce(d, 1.7, false, NoAssets));
        Assert.Contains("face.head.width", e.Message);
        Assert.Contains("0..1", e.Message);
        Assert.Contains("SliderUnlocker", e.Hint);
    }

    [Fact]
    public void Scale_safe_limit_applies_even_when_unlocked()
    {
        var d = Reg.Get("body.breast.size"); // scale goes non-positive below -0.17
        Assert.Throws<ParamException>(() => ParamValues.Coerce(d, -0.5, true, NoAssets));
        Assert.Equal(-0.17, (double)ParamValues.Coerce(d, -0.17, true, NoAssets), 6);
    }

    [Fact]
    public void Non_unlockable_rows_stay_in_unit_range()
    {
        var d = Reg.Get("body.hip.lower_width");
        Assert.Throws<ParamException>(() => ParamValues.Coerce(d, 1.2, true, NoAssets));
        Assert.Throws<ParamException>(() => ParamValues.Coerce(Reg.Get("face.skin.detail_power"), 1.2, true, NoAssets));
    }

    [Fact]
    public void Wrong_types_are_rejected_with_the_key()
    {
        Assert.Contains("face.head.width", Assert.Throws<ParamException>(() => ParamValues.Coerce(Reg.Get("face.head.width"), "wide", true, NoAssets)).Message);
        Assert.Throws<ParamException>(() => ParamValues.Coerce(Reg.Get("face.mouth.double_tooth"), 1L, true, NoAssets));
        Assert.Throws<ParamException>(() => ParamValues.Coerce(Reg.Get("face.head.width"), double.NaN, true, NoAssets));
        Assert.Throws<ParamException>(() => ParamValues.Coerce(Reg.Get("face.head.width"), null!, true, NoAssets));
    }

    [Fact]
    public void Enum_accepts_value_or_name_and_lists_options_on_error()
    {
        var d = Reg.Get("face.brow.in_front");
        Assert.Equal(2L, ParamValues.Coerce(d, 2L, true, NoAssets));
        Assert.Equal(1L, ParamValues.Coerce(d, "HAIR IN FRONT OF THE BROWS", true, NoAssets));
        var e = Assert.Throws<ParamException>(() => ParamValues.Coerce(d, 7L, true, NoAssets));
        Assert.Contains("0=follow game setting", e.Message);
    }

    [Fact]
    public void Asset_ids_go_through_the_resolver()
    {
        var d = Reg.Get("face.eye.hl_up_id");
        long r = (long)ParamValues.Coerce(d, 5L, true, (def, raw) => 100000042L);
        Assert.Equal(100000042L, r);
    }

    [Fact]
    public void Plan_collects_all_errors_and_changes_nothing()
    {
        var vals = new Dictionary<string, object> { ["face.head.width"] = 9.0, ["body.nope.x"] = 1L, ["face.mouth.double_tooth"] = true };
        var e = Assert.Throws<ParamException>(() => ParamValues.BuildPlan(Reg, vals, false, NoAssets));
        Assert.Contains("2 invalid values", e.Message);
        Assert.Contains("face.head.width", e.Message);
        Assert.Contains("body.nope.x", e.Message);
    }

    [Fact]
    public void Plan_orders_head_then_presets_then_rest()
    {
        var vals = new Dictionary<string, object>
        {
            ["face.head.width"] = 0.3,
            ["body.tattoo1.x"] = 0.4,
            ["body.tattoo1.layout_id"] = 3L,
            ["face.head.type"] = 1L,
        };
        var plan = ParamValues.BuildPlan(Reg, vals, false, NoAssets);
        Assert.Equal(new[] { "face.head.type", "body.tattoo1.layout_id" }, plan.Take(2).Select(i => i.Def.Key));
        Assert.Equal(4, plan.Count);
    }

    [Fact]
    public void Same_compares_with_tolerance()
    {
        var d = Reg.Get("face.head.width");
        Assert.True(ParamValues.Same(d, 0.5, 0.50001));
        Assert.False(ParamValues.Same(d, 0.5, 0.52));
        Assert.True(ParamValues.Same(d, new[] { 1f, 0f, 0f, 1f }, new[] { 1f, 0.001f, 0f, 1f }));
        Assert.False(ParamValues.Same(d, 1L, 2L));
    }

    [Fact]
    public void Restore_set_adds_layout_numbers_of_a_preset_slot_and_replays_in_order()
    {
        var layoutId = Reg.Get("body.tattoo2.layout_id");
        var restore = ParamValues.RestoreSet(Reg, new[] { layoutId });
        Assert.Equal(new[] { "body.tattoo2.layout_id", "body.tattoo2.x", "body.tattoo2.y", "body.tattoo2.rotation", "body.tattoo2.size" }, restore.Select(d => d.Key));

        var snap = restore.ToDictionary(d => d.Key, d => d.Default);
        var plan = ParamValues.PlanFromSnapshot(restore.AsEnumerable().Reverse().ToList(), snap);
        Assert.Equal("body.tattoo2.layout_id", plan[0].Def.Key);
    }

    [Fact]
    public void Restore_set_leaves_plain_rows_alone()
    {
        var d = Reg.Get("face.eye.width");
        Assert.Single(ParamValues.RestoreSet(Reg, new[] { d }));
    }

    private sealed class FloatCmp : IEqualityComparer<float>
    {
        public bool Equals(float a, float b) => Math.Abs(a - b) < 0.005f;
        public int GetHashCode(float f) => 0;
    }
}

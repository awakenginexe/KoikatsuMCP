using System.Text.RegularExpressions;
using KoikatuMakerMCP.Maker;
using Xunit;

namespace KoikatuMakerMCP.Tests.Params;

public class ParamRegistryTests
{
    private static readonly ParamRegistry Reg = ParamRegistry.Parse(RepoFiles.ParamsJson());

    [Fact]
    public void Shape_tables_are_complete()
    {
        Assert.Equal(52, Reg.FaceShapeCount);
        Assert.Equal(44, Reg.BodyShapeCount);
        var face = Reg.Params.Where(p => p.Kind == TargetKind.ShapeFace).Select(p => p.ShapeIndex).OrderBy(i => i).ToList();
        var body = Reg.Params.Where(p => p.Kind == TargetKind.ShapeBody).Select(p => p.ShapeIndex).OrderBy(i => i).ToList();
        Assert.Equal(Enumerable.Range(0, 52), face);
        Assert.Equal(Enumerable.Range(0, 44), body);
    }

    [Fact]
    public void Keys_are_unique_and_rows_have_text()
    {
        Assert.Equal(Reg.Params.Count, Reg.Params.Select(p => p.Key).Distinct().Count());
        foreach (var p in Reg.Params)
        {
            Assert.False(string.IsNullOrEmpty(p.Label), p.Key);
            Assert.True(p.Desc.Length > 10, p.Key);
            Assert.NotNull(Reg.FindGroup(p.Group));
            Assert.StartsWith(p.Group.Split('.')[0] + ".", p.Key);
        }
    }

    [Fact]
    public void Float_defaults_and_unlocked_ranges_are_sane()
    {
        foreach (var p in Reg.Params.Where(p => p.Type == ParamType.Float))
        {
            Assert.InRange((double)p.Default, p.Min, p.Max);
            Assert.True(p.ExtMin <= p.Min && p.ExtMax >= p.Max, p.Key);
            if (!p.Unlockable) Assert.True(p.ExtMin == p.Min && p.ExtMax == p.Max, p.Key);
        }
    }

    [Fact]
    public void Waist_low_width_is_not_unlockable()
    {
        // Maker blacklists CvsBodyLower slider 5 (body shape index 24) in SliderUnlocker.
        var d = Reg.Params.Single(p => p.Kind == TargetKind.ShapeBody && p.ShapeIndex == 24);
        Assert.False(d.Unlockable);
    }

    [Fact]
    public void Known_shape_defaults()
    {
        double Def(string k) => (double)Reg.Get(k).Default;
        Assert.Equal(0.5, Def("body.breast.size"));
        Assert.Equal(0.0, Def("face.mouth.position_y"));
        Assert.Equal(0.0, Def("face.head.upper_depth"));
    }

    [Fact]
    public void Paint_colours_default_to_transparent()
    {
        Assert.Equal("#00000000", Colors.Format((float[])Reg.Get("body.tattoo1.color").Default));
        Assert.Equal("#00000000", Colors.Format((float[])Reg.Get("face.makeup.paint2_color").Default));
    }

    [Fact]
    public void Every_apply_token_parses_and_asset_ids_name_a_category()
    {
        foreach (var p in Reg.Params)
        {
            Assert.Equal(p.Apply.Count, p.Ops.Count);
            if (p.Type == ParamType.AssetId) Assert.True(p.Category > 0, p.Key);
            if (p.Kind == TargetKind.Field) Assert.Matches(new Regex(@"^[A-Za-z]\w*(\[\d\])?(\.\w+)?$"), p.Path);
        }
    }

    [Fact]
    public void Shape_rows_match_report_table_names()
    {
        string report = File.ReadAllText(Path.Combine(RepoFiles.Root(), "docs", "reference", "maker-parameters.md"));
        int face = 0, body = 0;
        foreach (Match m in Regex.Matches(report, @"^\| (\d+) \| ((?:fs|bs)_\w+) \|", RegexOptions.Multiline))
        {
            bool isFace = m.Groups[2].Value.StartsWith("fs_");
            int idx = int.Parse(m.Groups[1].Value);
            var d = Reg.Params.Single(p => p.Kind == (isFace ? TargetKind.ShapeFace : TargetKind.ShapeBody) && p.ShapeIndex == idx);
            Assert.NotEmpty(d.Tags);
            if (isFace) face++; else body++;
        }
        Assert.Equal(52, face);
        Assert.Equal(44, body);
    }

    [Fact]
    public void Group_selection_by_prefix_and_key()
    {
        Assert.Equal(52 + Reg.Params.Count(p => p.Kind == TargetKind.Field && p.Key.StartsWith("face.")), Reg.Select(null, new[] { "face" }).Count);
        var eye = Reg.Select(new[] { "face.eye.width" }, new[] { "face.iris_l" });
        Assert.Contains(eye, d => d.Key == "face.eye.width");
        Assert.Contains(eye, d => d.Key == "face.iris_l.color");
        Assert.Equal(Reg.Params.Count, Reg.Select(null, null).Count);
    }

    [Fact]
    public void Unknown_key_and_group_are_rejected_with_suggestions()
    {
        var e = Assert.Throws<ParamException>(() => Reg.Get("body.breast.sizee"));
        Assert.Contains("body.breast.size", e.Hint);
        var g = Assert.Throws<ParamException>(() => Reg.Select(null, new[] { "nope" }));
        Assert.Contains("face.eye", g.Hint);
    }

    [Fact]
    public void Search_matches_all_words()
    {
        Assert.Contains(Reg.Search("eyelash lashes", null), d => d.Key == "face.eye.eyeline_up_id");
        Assert.Empty(Reg.Search("zzzznothing", null));
        Assert.All(Reg.Search("size", "body.breast"), d => Assert.StartsWith("body.breast", d.Group));
    }

    [Theory]
    [InlineData("{\"face_shape_count\":1}")]
    [InlineData("[]")]
    public void Malformed_data_is_rejected(string json)
    {
        Assert.Throws<ParamException>(() => ParamRegistry.Parse(json));
    }

    [Fact]
    public void Duplicate_key_in_data_is_rejected()
    {
        string json = RepoFiles.ParamsJson();
        string dup = json.Replace("\"key\": \"face.head.upper_depth\"", "\"key\": \"face.head.width\"");
        Assert.Throws<ParamException>(() => ParamRegistry.Parse(dup));
    }
}

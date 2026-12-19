using KoikatuMakerMCP.Maker;
using Xunit;

namespace KoikatuMakerMCP.Tests.Params;

public class FieldPathTests
{
    public struct Col { public float r, g, b, a; }
    public struct Vec { public float x, y, z, w; }

    public class Pupil { public int id { get; set; } public Col baseColor { get; set; } }

    public class Face
    {
        public Pupil[] pupil { get; set; } = { new Pupil(), new Pupil() };
        public Vec moleLayout { get; set; }
        public Vec[] paintLayout { get; set; } = new Vec[2];
        public float width { get; set; }
        public int ReadOnly => 1;
    }

    [Fact]
    public void Reads_and_writes_plain_members()
    {
        var f = new Face();
        FieldPath.Set(f, "width", 0.25);
        Assert.Equal(0.25f, FieldPath.Get(f, "width"));
    }

    [Fact]
    public void Writes_through_array_elements_and_struct_properties()
    {
        var f = new Face();
        FieldPath.Set(f, "pupil[1].id", 7L);
        FieldPath.Set(f, "pupil[1].baseColor.g", 0.5f);
        FieldPath.Set(f, "moleLayout.w", 0.75f);
        FieldPath.Set(f, "paintLayout[1].z", 0.9f);
        Assert.Equal(7, f.pupil[1].id);
        Assert.Equal(0, f.pupil[0].id);
        Assert.Equal(0.5f, f.pupil[1].baseColor.g);
        Assert.Equal(0.75f, f.moleLayout.w);
        Assert.Equal(0.9f, f.paintLayout[1].z);
        Assert.Equal(0f, f.paintLayout[0].z);
    }

    [Fact]
    public void Leaf_type_resolves_on_types_only()
    {
        Assert.Equal(typeof(Col), FieldPath.LeafType(typeof(Face), "pupil[0].baseColor"));
        Assert.Equal(typeof(float), FieldPath.LeafType(typeof(Face), "paintLayout[1].z"));
        Assert.Throws<ParamException>(() => FieldPath.LeafType(typeof(Face), "pupil.id"));
        Assert.Throws<ParamException>(() => FieldPath.LeafType(typeof(Face), "nope"));
    }

    [Theory]
    [InlineData("pupil[2].id")]
    [InlineData("width[0]")]
    [InlineData("ReadOnly")]
    [InlineData("pupil[x].id")]
    [InlineData("a..b")]
    public void Bad_paths_throw_param_exception(string path)
    {
        var f = new Face();
        Assert.Throws<ParamException>(() => FieldPath.Set(f, path, 1L));
    }
}

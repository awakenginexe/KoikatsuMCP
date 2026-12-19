using KoikatuMakerMCP.Maker;
using Xunit;

namespace KoikatuMakerMCP.Tests;

public sealed class UvRasterAndPropsTests
{
    private static readonly byte[] Red = { 255, 0, 0, 255 };

    [Fact]
    public void DrawsTheThreeEdgesOfATriangle()
    {
        var buf = UvRaster.NewBuffer(64, 64);
        var st = UvRaster.DrawTriangles(buf, 64, 64, new[] { 0.1f, 0.9f, 0.5f }, new[] { 0.1f, 0.1f, 0.9f }, new[] { 0, 1, 2 }, Red, 1);
        Assert.Equal(1, st.Triangles);
        Assert.Equal(0, st.Skipped);
        int px = UvRaster.CountDrawn(buf);
        Assert.InRange(px, 100, 400);
        Assert.Equal(255, buf[((6 * 64) + 32) * 4]); // bottom edge, v=0.1 -> row 6 (row 0 is the bottom)
        Assert.Equal(0, buf[((32 * 64) + 32) * 4 + 3]); // interior stays transparent
    }

    [Fact]
    public void TiledIslandsAreShiftedBackIntoTheImage()
    {
        var buf = UvRaster.NewBuffer(64, 64);
        UvRaster.DrawTriangles(buf, 64, 64, new[] { 1.1f, 1.9f, 1.5f }, new[] { 0.1f, 0.1f, 0.9f }, new[] { 0, 1, 2 }, Red, 1);
        Assert.True(UvRaster.CountDrawn(buf) > 100);
    }

    [Fact]
    public void BadTrianglesAreSkippedAndCounted()
    {
        var buf = UvRaster.NewBuffer(32, 32);
        var u = new[] { 0.1f, float.NaN, 0.5f, 0.2f };
        var v = new[] { 0.1f, 0.5f, 0.9f, 0.2f };
        var st = UvRaster.DrawTriangles(buf, 32, 32, u, v, new[] { 0, 1, 2, 0, 2, 9 }, Red, 1);
        Assert.Equal(0, st.Triangles);
        Assert.Equal(2, st.Skipped);
        Assert.Equal(0, UvRaster.CountDrawn(buf));
    }

    [Fact]
    public void HugeExtentsDoNotHang()
    {
        var buf = UvRaster.NewBuffer(32, 32);
        var st = UvRaster.DrawTriangles(buf, 32, 32, new[] { 0f, 5000f, 0f }, new[] { 0f, 0f, 5000f }, new[] { 0, 1, 2 }, Red, 1);
        Assert.Equal(1, st.Skipped);
    }

    [Fact]
    public void ThickerLinesCoverMorePixels()
    {
        var a = UvRaster.NewBuffer(64, 64); var b = UvRaster.NewBuffer(64, 64);
        UvRaster.Line(a, 64, 64, 0.1f, 0.5f, 0.9f, 0.5f, Red, 1);
        UvRaster.Line(b, 64, 64, 0.1f, 0.5f, 0.9f, 0.5f, Red, 3);
        Assert.True(UvRaster.CountDrawn(b) > UvRaster.CountDrawn(a));
    }

    [Theory]
    [InlineData("#ff0000", 1f, 0f, 0f, 1f)]
    [InlineData("#00ff0080", 0f, 1f, 0f, 0.502f)]
    [InlineData("#fff", 1f, 1f, 1f, 1f)]
    [InlineData("ff8000", 1f, 0.502f, 0f, 1f)]
    public void ParsesHexColors(string text, float r, float g, float b, float a)
    {
        Assert.True(ShaderProps.TryParseColor(text, out var c, out var error), error);
        Assert.Equal(new[] { r, g, b, a }, c, new FloatCompare());
    }

    [Fact]
    public void ParsesArrayColorsAndRejectsGarbage()
    {
        Assert.True(ShaderProps.TryParseColor(new List<object> { 1L, 0.5, 0L }, out var c, out _));
        Assert.Equal(1f, c[3]);
        Assert.False(ShaderProps.TryParseColor(new List<object> { 2L, 0L, 0L }, out _, out var e1)); Assert.NotNull(e1);
        Assert.False(ShaderProps.TryParseColor(new List<object> { 1L, 0L }, out _, out _));
        Assert.False(ShaderProps.TryParseColor("#12345", out _, out _));
        Assert.False(ShaderProps.TryParseColor("#gggggg", out _, out _));
        Assert.False(ShaderProps.TryParseColor(42L, out _, out _));
    }

    [Fact]
    public void FormatsColorsWithClamping() =>
        Assert.Equal("#ff800000", ShaderProps.FormatColor(1f, 0.5f, -1f, 0f));

    [Fact]
    public void PropertyKindsAreKnownAndUnderscoreAgnostic()
    {
        Assert.True(ShaderProps.TryKind("_MainTex", out var k1)); Assert.Equal(PropKind.Texture, k1);
        Assert.True(ShaderProps.TryKind("MainTex", out _));
        Assert.False(ShaderProps.TryKind("NotAProperty", out _));
        Assert.NotEmpty(ShaderProps.Names(PropKind.Color));
        Assert.NotEmpty(ShaderProps.Names(PropKind.Float));
        Assert.Equal("MainTex", ShaderProps.Strip("_MainTex"));
    }

    [Fact]
    public void SampleImageHasTheRequestedSizeAndAlpha()
    {
        var px = SamplePattern.Rgba("checker", 128, 64, new byte[] { 255, 0, 0, 200 });
        Assert.Equal(128 * 64 * 4, px.Length);
        Assert.Contains(px.Where((_, i) => i % 4 == 3), a => a == 200);
        Assert.Contains(px.Where((_, i) => i % 4 == 3), a => a == 0);
        Assert.Throws<ArgumentException>(() => SamplePattern.Rgba("nope", 64, 64, new byte[] { 1, 2, 3, 4 }));
        Assert.True(SamplePattern.IsValidStem("freckles-1"));
        Assert.False(SamplePattern.IsValidStem("../x"));
        Assert.False(SamplePattern.IsValidStem("A"));
        Assert.False(SamplePattern.IsValidStem(""));
    }

    private sealed class FloatCompare : IEqualityComparer<float>
    {
        public bool Equals(float x, float y) => Math.Abs(x - y) < 0.01f;
        public int GetHashCode(float obj) => 0;
    }
}

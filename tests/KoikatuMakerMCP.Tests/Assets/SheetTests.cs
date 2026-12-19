using KoikatuMakerMCP.Maker.Assets;
using Xunit;

namespace KoikatuMakerMCP.Tests.Assets;

public sealed class SheetTests
{
    [Fact]
    public void LayoutFitsAllCellsWithinBounds()
    {
        for (int n = 1; n <= SheetLayout.MaxCells; n++)
        {
            var l = SheetLayout.Create(n, 0, 0);
            Assert.True(l.Columns * l.Rows >= n);
            Assert.True(l.Columns * (l.Rows - 1) < n, "no empty trailing row");
            Assert.True(l.Width <= SheetLayout.MaxSide && l.Height <= SheetLayout.MaxSide);
            l.CellOrigin(n - 1, out int x, out int y);
            Assert.True(x + l.Cell <= l.Width && y + l.Cell <= l.Height);
        }
    }

    [Fact]
    public void RejectsBadCounts()
    {
        Assert.Throws<ArgumentException>(() => SheetLayout.Create(0, 0, 0));
        Assert.Throws<ArgumentException>(() => SheetLayout.Create(SheetLayout.MaxCells + 1, 0, 0));
    }

    [Fact]
    public void ColumnsAndCellAreClamped()
    {
        var l = SheetLayout.Create(10, 100, 9999);
        Assert.Equal(SheetLayout.MaxCell, l.Cell);
        Assert.True(l.Columns <= 10);
        Assert.True(l.Width <= SheetLayout.MaxSide);
        Assert.Equal(SheetLayout.MinCell, SheetLayout.Create(4, 2, 1).Cell);
        Assert.Equal(2, SheetLayout.Create(4, 2, 0).Columns);
        Assert.Equal(4, SheetLayout.Create(4, 2, 0).Count);
    }

    [Fact]
    public void CellOriginsAreRowMajorTopDown()
    {
        var l = SheetLayout.Create(6, 3, 64);
        l.CellOrigin(0, out int x0, out int y0);
        l.CellOrigin(2, out int x2, out int y2);
        l.CellOrigin(3, out int x3, out int y3);
        Assert.Equal(SheetLayout.Pad, x0);
        Assert.Equal(y0, y2);
        Assert.True(x2 > x0);
        Assert.Equal(x0, x3);
        Assert.True(y3 > y0);
        Assert.Throws<ArgumentOutOfRangeException>(() => l.CellOrigin(6, out _, out _));
    }

    [Fact]
    public void FitKeepsAspectAndCentres()
    {
        var l = SheetLayout.Create(1, 1, 128);
        l.Fit(256, 128, out int w, out int h, out int ox, out int oy);
        Assert.Equal(128, w);
        Assert.Equal(64, h);
        Assert.Equal(0, ox);
        Assert.Equal(32, oy);
        l.Fit(0, 5, out w, out h, out _, out _);
        Assert.Equal(0, w);
    }

    [Fact]
    public void DigitFontGlyphsAreDistinctAndKnown()
    {
        var shapes = new HashSet<string>();
        for (int d = 0; d <= 9; d++)
        {
            var sb = new System.Text.StringBuilder();
            for (int r = 0; r < 5; r++)
                for (int c = 0; c < 3; c++) sb.Append(SheetCanvas.DigitBit(d, r, c) ? '#' : '.');
            Assert.True(shapes.Add(sb.ToString()), "digit " + d + " duplicates another glyph");
        }
        // 1 is a vertical stroke with a base; 7 has a top bar and a right edge only.
        Assert.True(SheetCanvas.DigitBit(1, 4, 0) && SheetCanvas.DigitBit(1, 4, 2) && SheetCanvas.DigitBit(1, 0, 1));
        Assert.True(SheetCanvas.DigitBit(7, 0, 0) && !SheetCanvas.DigitBit(7, 3, 0) && SheetCanvas.DigitBit(7, 3, 2));
        Assert.False(SheetCanvas.DigitBit(10, 0, 0));
    }

    private static readonly byte[] White = { 255, 255, 255 };
    private static readonly byte[] Black = { 0, 0, 0 };

    [Fact]
    public void DrawnDigitLandsTopLeftOfItsAnchor()
    {
        var c = new SheetCanvas(40, 20, 128, 128, 128);
        int w = c.DrawNumber(5, 5, 7, 2, White, Black);
        Assert.Equal(SheetCanvas.TextWidth(1, 2) + 4, w);
        // '7' top row is solid: pixel (5,5) white, and the glyph row 1 col 0 is empty -> background black.
        c.Pixel(5, 5, out byte r, out _, out _);
        Assert.Equal(255, r);
        c.Pixel(5, 7, out r, out _, out _);
        Assert.Equal(0, r);
        // right edge column continues down to the last glyph row
        c.Pixel(9, 13, out r, out _, out _);
        Assert.Equal(255, r);
        // outside the padded box stays untouched
        c.Pixel(30, 15, out r, out _, out _);
        Assert.Equal(128, r);
    }

    [Fact]
    public void MultiDigitNumbersAdvanceFourColumnsPerDigit()
    {
        Assert.Equal(11, SheetCanvas.TextWidth(3, 1));
        var c = new SheetCanvas(30, 10, 0, 0, 0);
        c.DrawNumber(2, 2, 10, 1, White, Black);
        // second digit '0' starts at x = 2 + 4
        c.Pixel(6, 2, out byte r, out _, out _);
        Assert.Equal(255, r);
        c.Pixel(7, 4, out r, out _, out _);
        Assert.Equal(0, r);
    }

    [Fact]
    public void BlitScaledBlendsAlphaOverBackground()
    {
        var c = new SheetCanvas(4, 4, 100, 100, 100);
        // 1x1 half-transparent white source stretched over a 2x2 box at (1,1)
        c.BlitScaled(new byte[] { 200, 200, 200, 128 }, 1, 1, 1, 1, 2, 2);
        c.Pixel(1, 1, out byte r, out _, out _);
        Assert.InRange((int)r, 148, 152);
        c.Pixel(0, 0, out r, out _, out _);
        Assert.Equal(100, r);
        c.Pixel(3, 3, out r, out _, out _);
        Assert.Equal(100, r);
        c.BlitScaled(null!, 1, 1, 0, 0, 2, 2); // ignored, no throw
    }

    [Fact]
    public void FlipRowsPinsBottomUpOrientation()
    {
        var top = new byte[] { 1, 1, 1, 1, 2, 2, 2, 2 }; // 1 px wide, 2 rows: row0=1, row1=2
        var flipped = SheetCanvas.FlipRows(top, 1, 2);
        Assert.Equal(new byte[] { 2, 2, 2, 2, 1, 1, 1, 1 }, flipped);
        Assert.Equal(top, SheetCanvas.FlipRows(flipped, 1, 2));
    }
}

public sealed class ThumbKeyTests
{
    [Fact]
    public void KeyIsStableAndSensitiveToEveryPart()
    {
        string k = ThumbKey.Compute(102, "a.b:1", "10@20", 192);
        Assert.Equal(40, k.Length);
        Assert.Equal(k, ThumbKey.Compute(102, "a.b:1", "10@20", 192));
        Assert.NotEqual(k, ThumbKey.Compute(103, "a.b:1", "10@20", 192));
        Assert.NotEqual(k, ThumbKey.Compute(102, "a.b:2", "10@20", 192));
        Assert.NotEqual(k, ThumbKey.Compute(102, "a.b:1", "11@20", 192));
        Assert.NotEqual(k, ThumbKey.Compute(102, "a.b:1", "10@20", 128));
    }

    [Fact]
    public void SignatureAndPathShape()
    {
        Assert.Equal("123@456", ThumbKey.Signature(123, 456));
        string k = ThumbKey.Compute(1, "x", null, 1);
        Assert.Equal("thumbs/" + k.Substring(0, 2) + "/" + k + ".png", ThumbKey.RelativePath(k));
        Assert.Throws<ArgumentException>(() => ThumbKey.RelativePath("a"));
    }
}

public sealed class AssetColorTests
{
    [Theory]
    [InlineData("#FF0000", 1f, 0f, 0f, 1f)]
    [InlineData("00ff00", 0f, 1f, 0f, 1f)]
    [InlineData("#0000FF80", 0f, 0f, 1f, 0.5f)]
    public void ParsesHex(string text, float r, float g, float b, float a)
    {
        Assert.True(AssetColors.TryParse(text, out var c));
        Assert.Equal(r, c.R, 2);
        Assert.Equal(g, c.G, 2);
        Assert.Equal(b, c.B, 2);
        Assert.Equal(a, c.A, 2);
    }

    [Theory]
    [InlineData("")]
    [InlineData("#12345")]
    [InlineData("#GGGGGG")]
    [InlineData("red")]
    [InlineData("#+12345")]
    public void RejectsBadHex(string text)
    {
        Assert.False(AssetColors.TryParse(text, out _));
    }

    [Fact]
    public void FormatRoundTripsAndOmitsOpaqueAlpha()
    {
        AssetColors.TryParse("#A1B2C3", out var c);
        Assert.Equal("#A1B2C3", AssetColors.Format(c));
        AssetColors.TryParse("#A1B2C380", out c);
        Assert.Equal("#A1B2C380", AssetColors.Format(c));
    }

    [Fact]
    public void HsvRoundTrip()
    {
        foreach (var hex in new[] { "#FF8000", "#336699", "#FFFFFF", "#000000", "#808080", "#E0115F" })
        {
            AssetColors.TryParse(hex, out var c);
            AssetColors.RgbToHsv(c, out float h, out float s, out float v);
            var back = AssetColors.HsvToRgb(h, s, v);
            Assert.Equal(hex, AssetColors.Format(back));
        }
    }

    [Fact]
    public void HairAutoGradientDarkensStartAndLightensEnd()
    {
        AssetColors.TryParse("#C08040", out var baseColor);
        AssetColors.HairAutoGradient(baseColor, out var start, out var end);
        AssetColors.RgbToHsv(baseColor, out float h, out float s, out float v);
        AssetColors.RgbToHsv(start, out float h1, out float s1, out float v1);
        AssetColors.RgbToHsv(end, out _, out _, out float v2);
        Assert.Equal(h, h1, 2);
        Assert.Equal(s, s1, 2);
        Assert.Equal(v - 0.3f, v1, 2);
        Assert.Equal(Math.Min(v + 0.15f, 1f), v2, 2);
        AssetColors.TryParse("#101010", out var dark);
        AssetColors.HairAutoGradient(dark, out start, out _);
        Assert.Equal("#000000", AssetColors.Format(start));
    }

    [Fact]
    public void AccessoryMathMirrorsTheGameClamps()
    {
        Assert.Equal(100f, AccessoryMath.Pos(0, 250f, false));
        Assert.Equal(-100f, AccessoryMath.Pos(0, -250f, false));
        Assert.Equal(1.3f, AccessoryMath.Pos(1.0f, 0.34f, true), 3);
        Assert.Equal(1.2f, AccessoryMath.Pos(0, 1.24f, false), 3);
        Assert.Equal(10f, AccessoryMath.Rot(0, 370.9f, false));
        Assert.Equal(350f, AccessoryMath.Rot(0, -10f, false));
        Assert.Equal(40f, AccessoryMath.Rot(30, 10.8f, true));
        Assert.Equal(0.01f, AccessoryMath.Scl(0, 0f, false), 4);
        Assert.Equal(100f, AccessoryMath.Scl(0, 500f, false), 4);
        Assert.Equal(1.51f, AccessoryMath.Scl(1f, 0.51f, true), 2);
    }
}

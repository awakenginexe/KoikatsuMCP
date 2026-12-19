using KoikatuMakerMCP.Maker;
using Xunit;

namespace KoikatuMakerMCP.Tests;

public sealed class PngAndRulesTests
{
    /// <summary>Signature + IHDR (CRC not checked by the parser) + optional extra chunks + IEND.</summary>
    internal static byte[] MakePng(int w, int h, byte colorType = 6, byte depth = 8, byte interlace = 0, params (string type, byte[] data)[] chunks)
    {
        var ms = new MemoryStream();
        ms.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });
        void Chunk(string type, byte[] data)
        {
            ms.Write(BitConverter.GetBytes(System.Net.IPAddress.HostToNetworkOrder(data.Length)));
            ms.Write(System.Text.Encoding.ASCII.GetBytes(type));
            ms.Write(data);
            ms.Write(new byte[4]);
        }
        var ihdr = new byte[13];
        BitConverter.GetBytes(System.Net.IPAddress.HostToNetworkOrder(w)).CopyTo(ihdr, 0);
        BitConverter.GetBytes(System.Net.IPAddress.HostToNetworkOrder(h)).CopyTo(ihdr, 4);
        ihdr[8] = depth; ihdr[9] = colorType; ihdr[12] = interlace;
        Chunk("IHDR", ihdr);
        foreach (var (type, data) in chunks) Chunk(type, data);
        Chunk("IDAT", new byte[] { 1, 2, 3 });
        Chunk("IEND", Array.Empty<byte>());
        return ms.ToArray();
    }

    [Fact]
    public void ParsesAValidRgbaPng()
    {
        var info = PngInfo.Parse(MakePng(2048, 1024), out var error);
        Assert.NotNull(info);
        Assert.Null(error);
        Assert.Equal(2048, info!.Width);
        Assert.Equal(1024, info.Height);
        Assert.True(info.HasAlpha);
    }

    [Fact]
    public void RgbWithoutTransparencyHasNoAlpha() =>
        Assert.False(PngInfo.Parse(MakePng(8, 8, 2), out _)!.HasAlpha);

    [Fact]
    public void TrnsChunkCountsAsAlpha() =>
        Assert.True(PngInfo.Parse(MakePng(8, 8, 3, 8, 0, ("tRNS", new byte[] { 0 })), out _)!.HasAlpha);

    [Fact]
    public void InterlaceIsReported() =>
        Assert.True(PngInfo.Parse(MakePng(8, 8, 6, 8, 1), out _)!.Interlaced);

    [Fact]
    public void RejectsNonPngAndDamagedFiles()
    {
        Assert.Null(PngInfo.Parse(new byte[10], out var e1)); Assert.NotNull(e1);
        var jpg = new byte[64]; jpg[0] = 0xFF; jpg[1] = 0xD8;
        Assert.Null(PngInfo.Parse(jpg, out var e2)); Assert.Contains("not a PNG", e2);
        var broken = MakePng(8, 8); broken[12] = (byte)'X';
        Assert.Null(PngInfo.Parse(broken, out var e3)); Assert.Contains("IHDR", e3);
        Assert.Null(PngInfo.Parse(MakePng(8, 8, 5), out var e4)); Assert.Contains("color type", e4);
        Assert.Null(PngInfo.Parse(null!, out _));
    }

    [Fact]
    public void RejectsEmptyAndOversizedPictures()
    {
        Assert.Null(PngInfo.Parse(MakePng(0, 8), out var e1)); Assert.Contains("empty", e1);
        Assert.Null(PngInfo.Parse(MakePng(8193, 8), out var e2)); Assert.Contains("8192", e2);
        Assert.NotNull(PngInfo.Parse(MakePng(8192, 8192), out _));
    }

    [Fact]
    public void ExactAndDoubleSizesPassForOverlays()
    {
        Assert.True(ImportRules.Check(Mechanism.Ksox, 2048, 2048, 2048, 2048, false).Ok);
        var v = ImportRules.Check(Mechanism.Kcox, 1024, 1024, 2048, 2048, false);
        Assert.True(v.Ok); Assert.False(v.Resize); Assert.NotEmpty(v.Warnings);
    }

    [Fact]
    public void WrongSizeIsRejectedWithAClearReasonAndNoSilentResize()
    {
        var v = ImportRules.Check(Mechanism.Ksox, 2048, 2048, 1024, 1024, false);
        Assert.False(v.Ok);
        Assert.Contains("2048x2048", v.Reason);
        Assert.Contains("resize=true", v.Reason);
    }

    [Fact]
    public void ResizeFlagScalesSameAspectToBase()
    {
        var v = ImportRules.Check(Mechanism.Ksox, 2048, 2048, 1000, 1000, true);
        Assert.True(v.Ok); Assert.True(v.Resize);
        Assert.Equal(2048, v.Width); Assert.Equal(2048, v.Height);
    }

    [Fact]
    public void AspectMismatchIsNeverAccepted()
    {
        Assert.False(ImportRules.Check(Mechanism.Ksox, 2048, 2048, 2048, 1024, true).Ok);
        Assert.False(ImportRules.Check(Mechanism.Me, 1024, 512, 512, 512, true).Ok);
    }

    [Fact]
    public void MaterialEditorAcceptsQuarterToDouble()
    {
        Assert.True(ImportRules.Check(Mechanism.Me, 1024, 1024, 256, 256, false).Ok);
        Assert.True(ImportRules.Check(Mechanism.Me, 1024, 1024, 2048, 2048, false).Ok);
        Assert.False(ImportRules.Check(Mechanism.Me, 1024, 1024, 128, 128, false).Ok);
        Assert.False(ImportRules.Check(Mechanism.Me, 1024, 1024, 4096, 4096, false).Ok);
    }

    [Fact]
    public void UnknownBaseSizeWarnsInsteadOfFailing()
    {
        var v = ImportRules.Check(Mechanism.Me, 0, 0, 100, 100, false);
        Assert.True(v.Ok); Assert.NotEmpty(v.Warnings);
    }

    [Fact]
    public void PixelHashIsOrderSensitiveAndStable()
    {
        Assert.Equal(PixelHash.Of(new byte[] { 1, 2, 3 }), PixelHash.Of(new byte[] { 1, 2, 3 }));
        Assert.NotEqual(PixelHash.Of(new byte[] { 1, 2, 3 }), PixelHash.Of(new byte[] { 3, 2, 1 }));
        Assert.Equal(16, PixelHash.Of(Array.Empty<byte>()).Length);
    }
}

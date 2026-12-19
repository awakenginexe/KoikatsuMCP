using System.Text;
using KoikatuMakerMCP.Maker.Assets;
using Xunit;

namespace KoikatuMakerMCP.Tests.Assets;

/// <summary>Synthetic cards only: built here, never read from a real card.</summary>
public sealed class CardDepsTests
{
    // ---- tiny MessagePack writer (tests only)
    internal static byte[] Mp(object? v)
    {
        var o = new List<byte>();
        Write(o, v);
        return o.ToArray();
    }

    private static void Write(List<byte> o, object? v)
    {
        switch (v)
        {
            case null: o.Add(0xc0); break;
            case bool b: o.Add(b ? (byte)0xc3 : (byte)0xc2); break;
            case int i when i >= 0 && i < 128: o.Add((byte)i); break;
            case int i when i >= -32 && i < 0: o.Add((byte)(i & 0xff)); break;
            case int i: o.Add(0xd2); o.AddRange(BE(i, 4)); break;
            case string s:
                var d = Encoding.UTF8.GetBytes(s);
                if (d.Length < 32) o.Add((byte)(0xa0 | d.Length)); else { o.Add(0xd9); o.Add((byte)d.Length); }
                o.AddRange(d); break;
            case byte[] bin: o.Add(0xc5); o.AddRange(BE(bin.Length, 2)); o.AddRange(bin); break;
            case List<object?> l: o.Add((byte)(0x90 | l.Count)); foreach (var x in l) Write(o, x); break;
            case Dictionary<string, object?> m:
                o.Add((byte)(0x80 | m.Count));
                foreach (var kv in m) { Write(o, kv.Key); Write(o, kv.Value); }
                break;
            case ValueTuple<int, byte[]> ext: // ext with 4-byte length
                o.Add(0xc9); o.AddRange(BE(ext.Item2.Length, 4)); o.Add((byte)ext.Item1); o.AddRange(ext.Item2); break;
            default: throw new NotSupportedException(v.GetType().Name);
        }
    }

    private static byte[] BE(long v, int n)
    {
        var r = new byte[n];
        for (int i = 0; i < n; i++) r[n - 1 - i] = (byte)(v >> (8 * i));
        return r;
    }

    private static byte[] BwString(string s)
    {
        var d = Encoding.UTF8.GetBytes(s);
        var o = new List<byte>();
        int n = d.Length;
        do { byte b = (byte)(n & 0x7f); n >>= 7; if (n != 0) b |= 0x80; o.Add(b); } while (n != 0);
        o.AddRange(d);
        return o.ToArray();
    }

    private static byte[] Png()
    {
        byte[] Chunk(string t, byte[] d) => BE(d.Length, 4).Concat(Encoding.ASCII.GetBytes(t)).Concat(d).Concat(new byte[4]).ToArray();
        return new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }
            .Concat(Chunk("IHDR", new byte[13])).Concat(Chunk("IDAT", new byte[] { 1, 2, 3 })).Concat(Chunk("IEND", Array.Empty<byte>())).ToArray();
    }

    private static Dictionary<string, object?> Row(string guid, int slot, int local, string prop, int cat = 121) => new()
    {
        ["ModID"] = guid, ["Slot"] = slot, ["LocalSlot"] = local, ["Property"] = prop, ["CategoryNo"] = cat,
        ["Author"] = "TestAuthor", ["Website"] = "https://example.invalid", ["Name"] = "Alpha pack",
    };

    internal static (byte[] card, byte[] lz4Ext) BuildCard(bool withPng = true, bool kkexFirst = false, string marker = "【KoiKatuChara】")
    {
        var rows = new List<object?>
        {
            Mp(Row("test.mod.alpha", 7, 7, "outfit0.accessory3.ChaFileAccessory.PartsInfo.id")),
            Mp(Row("test.mod.alpha", 8, 8, "outfit1.ChaFileClothes.ClothesTop", 105)),
            Mp(Row("other.mod", 2, 2, "ChaFileFace.headId", 100)),
        };
        var plain = Mp(new Dictionary<string, object?> { ["k"] = new List<object?> { 1, 2, 3 }, ["v"] = new string('x', 20) });
        // LZ4 block holding the whole payload as one literal run, wrapped as ext 99 like MessagePack-CSharp v1.
        var lz4 = new List<byte> { 0xf0, (byte)(plain.Length - 15) };
        lz4.AddRange(plain);
        var inner = Mp(plain.Length).Concat(lz4).ToArray();
        var ext = new Dictionary<string, object?>
        {
            [CardDeps.UarId] = new List<object?> { 1, new Dictionary<string, object?> { ["info"] = rows } },
            ["KKABMPlugin.ABMData"] = new List<object?> { 2, new Dictionary<string, object?> { ["boneData"] = (99, inner) } },
            ["KSOX"] = new List<object?> { 1, new Dictionary<string, object?> { ["overlay"] = new byte[33], ["flag"] = true } },
            ["marco.authordata"] = new List<object?> { 1, new Dictionary<string, object?> { ["Authors"] = Encoding.UTF8.GetBytes("secret-author-name") } },
            ["Test.NullPluginData"] = null,
        };
        var kkex = Mp(ext);
        var blocks = new List<(string n, byte[] d)> { ("Custom", new byte[10]), ("Coordinate", new byte[6]), ("Parameter", new byte[4]) };
        var infos = new List<object?>();
        var body = new List<byte>();
        void AddKkex() { infos.Add(new Dictionary<string, object?> { ["name"] = "KKEx", ["version"] = "3", ["pos"] = body.Count, ["size"] = kkex.Length }); body.AddRange(kkex); }
        if (kkexFirst) AddKkex();
        foreach (var (n, d) in blocks)
        {
            infos.Add(new Dictionary<string, object?> { ["name"] = n, ["version"] = "0.0.0", ["pos"] = body.Count, ["size"] = d.Length });
            body.AddRange(d);
        }
        if (!kkexFirst) AddKkex();
        var hdr = Mp(new Dictionary<string, object?> { ["lstInfo"] = infos });

        var card = new List<byte>();
        if (withPng) card.AddRange(Png());
        card.AddRange(BitConverter.GetBytes(100));
        card.AddRange(BwString(marker));
        card.AddRange(BwString("0.0.0"));
        card.AddRange(BitConverter.GetBytes(3)); card.AddRange(new byte[] { 1, 2, 3 });
        card.AddRange(BitConverter.GetBytes(hdr.Length)); card.AddRange(hdr);
        card.AddRange(BitConverter.GetBytes((long)body.Count)); card.AddRange(body);
        return (card.ToArray(), inner);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void DecodesResolveInfosFromSyntheticCard(bool png, bool kkexFirst)
    {
        var (card, _) = BuildCard(png, kkexFirst);
        var r = CardDeps.Decode(card);
        Assert.Equal(3, r.Rows.Count);
        Assert.Equal("test.mod.alpha", r.Rows[0].ModId);
        Assert.Equal(7, r.Rows[0].Slot);
        Assert.Equal(121, r.Rows[0].CategoryNo);
        Assert.Equal("accessory", AssetCategories.ByNo(r.Rows[0].CategoryNo)!.Group);
        Assert.Equal("Alpha pack", r.Rows[0].Name);
        Assert.Equal(new[] { "Custom", "Coordinate", "Parameter", "KKEx" }.OrderBy(x => x), r.Blocks.Select(b => b.Name).OrderBy(x => x));
    }

    [Fact]
    public void DescribesWhereEachRowIsUsed()
    {
        var r = CardDeps.Decode(BuildCard().card);
        Assert.Equal("outfit 0 accessory slot 3", r.Rows[0].Where);
        Assert.Equal("outfit 1 top", r.Rows[1].Where);
        Assert.Equal("face headId", r.Rows[2].Where);
    }

    [Fact]
    public void GroupsByGuidKeepingFirstSeenOrder()
    {
        var r = CardDeps.Decode(BuildCard().card);
        var g = CardDeps.Group(r.Rows);
        Assert.Equal(new[] { "test.mod.alpha", "other.mod" }, g.Select(x => x.Guid));
        Assert.Equal(2, g[0].Uses.Count);
        Assert.Equal(new[] { 7, 8 }, g[0].Slots);
    }

    [Fact]
    public void ListsExtDataButNeverDecodesAuthorData()
    {
        var r = CardDeps.Decode(BuildCard().card);
        var ids = r.ExtData.Select(e => e.Id).ToList();
        Assert.Contains("KKABMPlugin.ABMData", ids);
        Assert.Contains("Test.NullPluginData", ids);
        var author = r.ExtData.Single(e => e.Id == "marco.authordata");
        Assert.True(author.Hidden);
        Assert.DoesNotContain("Authors", author.Keys.Keys);
        Assert.All(author.Keys.Values, v => Assert.DoesNotContain("secret", v));
        Assert.StartsWith("bin 33B", r.ExtData.Single(e => e.Id == "KSOX").Keys["overlay"]);
    }

    [Fact]
    public void Lz4WrappedValuesRoundTrip()
    {
        var (_, inner) = BuildCard();
        var v = MpReader.Loads(Mp((99, inner)));
        var m = Assert.IsType<Dictionary<string, object>>(v);
        Assert.Equal(3, ((List<object>)m["k"]).Count);
    }

    [Fact]
    public void Lz4OverlappingMatchAndErrors()
    {
        // literal "abc" then a match of offset 3, length 9
        Assert.Equal(Encoding.ASCII.GetBytes("abcabcabcabc"), MpReader.Lz4Block(new byte[] { 0x35, (byte)'a', (byte)'b', (byte)'c', 3, 0 }, 12));
        Assert.Throws<CardFormatException>(() => MpReader.Lz4Block(new byte[] { 0x35, (byte)'a', (byte)'b', (byte)'c', 9, 0 }, 12));
        Assert.Throws<CardFormatException>(() => MpReader.Lz4Block(new byte[] { 0x35, (byte)'a', (byte)'b', (byte)'c', 3, 0 }, 11));
        Assert.Throws<CardFormatException>(() => MpReader.Lz4Block(new byte[] { 0xf0, 200 }, 4));
    }

    [Fact]
    public void MessagePackScalarsAndLimits()
    {
        Assert.Equal(300L, MpReader.Loads(new byte[] { 0xcd, 0x01, 0x2c }));
        Assert.Equal(-300L, MpReader.Loads(new byte[] { 0xd1, 0xfe, 0xd4 }));
        Assert.Equal(1.5, (double)MpReader.Loads(new byte[] { 0xca, 0x3f, 0xc0, 0, 0 })!);
        Assert.Equal("é", MpReader.Loads(new byte[] { 0xa2, 0xc3, 0xa9 }));
        Assert.Throws<CardFormatException>(() => MpReader.Loads(new byte[] { 0xc1 }));
        Assert.Throws<CardFormatException>(() => MpReader.Loads(new byte[] { 0xa5, 1 }));
        // array claiming 4 billion entries must not allocate
        Assert.Throws<CardFormatException>(() => MpReader.Loads(new byte[] { 0xdd, 0xff, 0xff, 0xff, 0xff }));
        // deep nesting is refused
        Assert.Throws<CardFormatException>(() => MpReader.Loads(Enumerable.Repeat((byte)0x91, 200).Concat(new byte[] { 0xc0 }).ToArray()));
    }

    [Fact]
    public void LargeBinsAreStubbed()
    {
        var big = new byte[MpReader.MaxBin + 1];
        var data = new byte[] { 0xc6 }.Concat(BE(big.Length, 4)).Concat(big).ToArray();
        var v = MpReader.Loads(data);
        Assert.Equal(big.Length, Assert.IsType<MpBlob>(v).Length);
    }

    [Fact]
    public void RejectsNonCardsAndTruncation()
    {
        Assert.Throws<CardFormatException>(() => CardDeps.Decode(new byte[8]));
        Assert.Throws<CardFormatException>(() => CardDeps.Decode(Encoding.ASCII.GetBytes("this is plainly not a koikatsu card file")));
        var (card, _) = BuildCard(marker: "【OtherGame】");
        Assert.Throws<CardFormatException>(() => CardDeps.Decode(card));
        var (good, _) = BuildCard();
        for (int cut = 20; cut < good.Length; cut += 37)
        {
            var part = good.Take(cut).ToArray();
            try { CardDeps.Decode(part); }
            catch (CardFormatException) { /* expected for most cuts */ }
        }
    }

    [Fact]
    public void CardWithoutKkexHasNoRows()
    {
        var hdr = Mp(new Dictionary<string, object?> { ["lstInfo"] = new List<object?>() });
        var card = new List<byte>();
        card.AddRange(BitConverter.GetBytes(100));
        card.AddRange(BwString("【KoiKatuChara】"));
        card.AddRange(BwString("0.0.0"));
        card.AddRange(BitConverter.GetBytes(0));
        card.AddRange(BitConverter.GetBytes(hdr.Length)); card.AddRange(hdr);
        card.AddRange(BitConverter.GetBytes(0L));
        var r = CardDeps.Decode(card.ToArray());
        Assert.Empty(r.Rows);
        Assert.Empty(r.ExtData);
    }

    [Theory]
    [InlineData("outfit2.ChaFileClothes.ClothesShoesInner", "outfit 2 shoes_indoor")]
    [InlineData("outfit0.ChaFileClothes.ClothesJacketSubB", "outfit 0 top_part_b (jacket)")]
    [InlineData("outfit4.ChaFileClothes.ClothesTopEmblem", "outfit 4 emblem")]
    [InlineData("ChaFileHair.HairBack", "hair HairBack")]
    [InlineData("ChaFileMakeup.lipId", "makeup lipId")]
    [InlineData("", "unknown")]
    public void PropertyGrammar(string prop, string expected)
    {
        Assert.Equal(expected, CardDeps.DescribeProperty(prop));
    }

    [Fact]
    public void UntrustedTextIsStrippedAndCapped()
    {
        Assert.Equal("a b c", CardDeps.Printable("a\nb" + (char)0x2028 + "c", 20));
        Assert.Equal(5, CardDeps.Printable(new string('z', 100), 5).Length);
        Assert.Equal("", CardDeps.Printable(null, 5));
        Assert.DoesNotContain('\n', CardDeps.Printable("outfit1.accessory\nx.y", 60));
    }
}

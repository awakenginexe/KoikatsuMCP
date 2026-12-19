using KoikatuMakerMCP.Core;
using Xunit;

namespace KoikatuMakerMCP.Tests;

public class JsonTests
{
    [Fact]
    public void RoundTripsNestedStructures()
    {
        var src = new Dictionary<string, object>
        {
            ["s"] = "héllo \"q\" \\ \n\t",
            ["i"] = 42,
            ["l"] = 9007199254740993L,
            ["d"] = 0.25,
            ["f"] = 0.1f,
            ["b"] = true,
            ["n"] = null,
            ["arr"] = new List<object> { 1, "x", new Dictionary<string, object> { ["k"] = false } },
        };
        var parsed = (Dictionary<string, object>)Json.Parse(Json.Serialize(src));

        Assert.Equal("héllo \"q\" \\ \n\t", parsed["s"]);
        Assert.Equal(42L, parsed["i"]);
        Assert.Equal(9007199254740993L, parsed["l"]);
        Assert.Equal(0.25, parsed["d"]);
        Assert.Equal(0.1, (double)parsed["f"], 6);
        Assert.Equal(true, parsed["b"]);
        Assert.Null(parsed["n"]);
        var arr = (List<object>)parsed["arr"];
        Assert.Equal(3, arr.Count);
        Assert.Equal(false, ((Dictionary<string, object>)arr[2])["k"]);
    }

    [Fact]
    public void ParsesStandardEscapesAndUnicode()
    {
        var v = (string)Json.Parse("\"a\\u0041\\n\\/\\ud83d\\ude00\"");
        Assert.Equal("aA\n/😀", v);
    }

    [Fact]
    public void NonFiniteNumbersBecomeNull()
    {
        Assert.Equal("[null,null]", Json.Serialize(new List<object> { double.NaN, float.PositiveInfinity }));
    }

    [Fact]
    public void ControlAndLineSeparatorsAreEscaped()
    {
        string raw = "a" + (char)1 + "b" + (char)0x2028 + "c";
        string json = Json.Serialize(raw);
        Assert.DoesNotContain((char)0x2028, json);
        Assert.Equal(raw, Json.Parse(json));
    }

    [Theory]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("{\"a\":}")]
    [InlineData("[1,]")]
    [InlineData("{\"a\":1} x")]
    [InlineData("\"unterminated")]
    [InlineData("tru")]
    public void RejectsMalformedInput(string text)
    {
        Assert.Throws<FormatException>(() => Json.Parse(text));
    }

    [Fact]
    public void RejectsPathologicalNesting()
    {
        string deep = new string('[', 500) + new string(']', 500);
        Assert.Throws<FormatException>(() => Json.Parse(deep));
    }

    [Fact]
    public void IntegersStayIntegers()
    {
        Assert.IsType<long>(Json.Parse("7"));
        Assert.IsType<double>(Json.Parse("7.0"));
        Assert.IsType<double>(Json.Parse("1e3"));
    }
}

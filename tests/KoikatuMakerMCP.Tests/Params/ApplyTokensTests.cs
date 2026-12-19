using KoikatuMakerMCP.Maker;
using Xunit;

namespace KoikatuMakerMCP.Tests.Params;

public class ApplyTokensTests
{
    [Fact]
    public void Parses_each_token_family()
    {
        Assert.Equal(ApplyKind.Method, ApplyTokens.Parse("m:ChangeSettingNose").Kind);
        var eye = ApplyTokens.Parse("eye:1:1:0:1");
        Assert.Equal((1, true, false, true), (eye.Slot, eye.A, eye.B, eye.C));
        var white = ApplyTokens.Parse("white:0:1");
        Assert.Equal((false, true), (white.A, white.B));
        Assert.Equal(5, ApplyTokens.Parse("ftex:lipline").Bit);
        Assert.Equal(6, ApplyTokens.Parse("flay:mole").Bit);
        Assert.Equal(4, ApplyTokens.Parse("bcol:sunburn").Bit);
        Assert.Equal(5, ApplyTokens.Parse("bcol:nail").Bit);
        Assert.Equal(1, ApplyTokens.Parse("layout_preset:1").Slot);
        Assert.Equal(ApplyKind.Head, ApplyTokens.Parse("head").Kind);
        Assert.Equal(ApplyKind.ShapeUpdate, ApplyTokens.Parse("shape_update").Kind);
    }

    [Theory]
    [InlineData("m:Nope")]
    [InlineData("eye:2:1:0:0")]
    [InlineData("flay:cheek")]
    [InlineData("blay:sunburn")]
    [InlineData("btex:nail")]
    [InlineData("layout_preset:2")]
    [InlineData("head:1")]
    [InlineData("bogus")]
    public void Invalid_tokens_are_rejected(string token)
    {
        Assert.Throws<ParamException>(() => ApplyTokens.Parse(token));
    }
}

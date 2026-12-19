using KoikatuMakerMCP.Server;
using Xunit;

namespace KoikatuMakerMCP.Tests;

public class ToolNamesTests
{
    [Theory]
    [InlineData("Call maker.exit, then maker.enter with the matching sex.", "Call maker_close, then maker_open with the matching sex.")]
    [InlineData("written by card.save.", "written by card_save.")]
    [InlineData("{\"next\":\"texture.import {target}, then capture.shot\"}", "{\"next\":\"texture_import {target}, then capture\"}")]
    [InlineData("asset.apply accessory slot 3", "asset_apply accessory slot 3")]
    public void PluginCommandNamesBecomeToolNames(string input, string expected) => Assert.Equal(expected, ToolNames.Rewrite(input));

    [Theory]
    [InlineData("face.eye.width stays a parameter key")]
    [InlineData("bone.setting and xchara.get and chara.getter are not commands")]
    [InlineData("cf_s_thigh01_L")]
    public void OtherTextIsLeftAlone(string input) => Assert.Equal(input, ToolNames.Rewrite(input));

    [Fact]
    public void OnlySentencesInResultsAreRewritten()
    {
        var node = System.Text.Json.Nodes.JsonNode.Parse("{\"cmd\":\"camera.get\",\"hint\":\"Call maker.exit first\",\"list\":[\"card.save\",\"then card.save\"],\"n\":3}")!;
        string json = ToolNames.RewriteStrings(node)!.ToJsonString();
        Assert.Contains("\"cmd\":\"camera.get\"", json);
        Assert.Contains("Call maker_close first", json);
        Assert.Contains("\"card.save\",\"then card_save\"", json);
        Assert.Contains("\"n\":3", json);
    }
}

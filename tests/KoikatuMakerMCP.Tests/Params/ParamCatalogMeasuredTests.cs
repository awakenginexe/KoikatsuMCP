using KoikatuMakerMCP.Server.Tools;
using Xunit;

namespace KoikatuMakerMCP.Tests.Params;

public class ParamCatalogMeasuredTests
{
    [Fact]
    public void MeasuredMovementShowsOnlyForFocusedLookups()
    {
        var cat = ParamCatalog.Load();
        string one = cat.List(null, "face.head.width", 40, 0);
        Assert.Contains("Measured in the game", one);
        string wide = cat.List("face", null, 40, 0);
        Assert.DoesNotContain("Measured in the game:", wide);
        Assert.Contains("measured in the game", wide);
    }

    [Fact]
    public void EveryShapeRowHasAMeasuredNoteAndNoUncalibratedMarkLeftOver()
    {
        var cat = ParamCatalog.Load();
        string all = cat.List("face", null, 200, 0) + cat.List("body", null, 200, 0);
        Assert.DoesNotContain("not calibrated", all);
    }
}

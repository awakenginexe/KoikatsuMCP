using KoikatuMakerMCP.Maker;
using Xunit;

namespace KoikatuMakerMCP.Tests;

public sealed class TaskDocsTests
{
    private static TaskTargetSpec Spec(string id, string mode, string mech, bool replace) => new()
    {
        TargetId = id, Label = id, Mode = mode, Mechanism = mech, BaseW = 2048, BaseH = 2048,
        FullReplacement = replace, AllowedWidths = replace ? new[] { 2048 } : new[] { 2048, 4096 },
        PaintFile = "paint/" + TaskDocs.PaintName(id, mode) + ".png", CanvasFile = "canvas/x.png"
    };

    [Fact]
    public void PaintNameUsesSafeIdAndModeSuffixOnlyForNonDefault()
    {
        string def = TaskDocs.PaintName("face", TargetIds.DefaultMode("face"));
        Assert.DoesNotContain(":", def);
        Assert.NotEqual(def, TaskDocs.PaintName("face", "under"));
        Assert.DoesNotContain(":", TaskDocs.PaintName("clothes:top", "overlay"));
    }

    [Fact]
    public void LatestPaintFilePicksHighestVersion()
    {
        var files = new[] { "face.png", "face_v2.png", "face_v10.png", "face_v3.png", "face_vx.png", "face-under.png", "notes.txt", "other.png" };
        Assert.Equal("face_v10.png", TaskDocs.LatestPaintFile("face", files));
        Assert.Equal("face-under.png", TaskDocs.LatestPaintFile("face-under", files));
        Assert.Null(TaskDocs.LatestPaintFile("missing", files));
        Assert.Equal("FACE_V2.PNG", TaskDocs.LatestPaintFile("face", new[] { "C:\\x\\FACE.PNG", "C:\\x\\FACE_V2.PNG" }));
    }

    [Fact]
    public void ManifestListsTargetsAndSizes()
    {
        var m = TaskDocs.Manifest("t1", "Title", "Goal", new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc), true, 0,
            new Dictionary<string, object>(), new List<TaskTargetSpec> { Spec("face", "over", "Ksox", false) });
        Assert.Equal(1, m["schema"]);
        Assert.Equal("2026-01-02T03:04:05Z", m["createdUtc"]);
        var targets = (List<object>)m["targets"];
        var t = (Dictionary<string, object>)targets[0];
        Assert.Equal("face", t["id"]);
        Assert.Equal(2, ((List<object>)t["allowedSizes"]).Count);
        string json = KoikatuMakerMCP.Core.Json.Serialize(m);
        Assert.Contains("\"baseSize\":[2048,2048]", json);
    }

    [Fact]
    public void TaskMdTellsThePainterWhatToDo()
    {
        string md = TaskDocs.TaskMd("t1", "Freckles", "light freckles on the cheeks", new List<TaskTargetSpec>
        {
            Spec("face", "over", "Ksox", false), Spec("hair:front", "replace", "Me", true)
        });
        Assert.Contains("# Paint task: Freckles", md);
        Assert.Contains("light freckles on the cheeks", md);
        Assert.Contains("2 images", md);
        Assert.Contains("drawn OVER", md);
        Assert.Contains("REPLACES the original", md);
        Assert.Contains("_v2.png", md);
        Assert.Contains("t1 is ready", md);
        Assert.Contains("4096", md);
    }
}

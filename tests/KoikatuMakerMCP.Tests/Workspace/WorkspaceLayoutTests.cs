using KoikatuMakerMCP.Maker;
using Xunit;

namespace KoikatuMakerMCP.Tests;

public sealed class WorkspaceLayoutTests
{
    [Theory]
    [InlineData("Face Freckles!", "face-freckles")]
    [InlineData("  --Hello__World--  ", "hello-world")]
    [InlineData("", "task")]
    [InlineData("日本語", "task")]
    [InlineData("a/../b", "a-b")]
    public void SlugIsAsciiAndNeverEmpty(string title, string expected) =>
        Assert.Equal(expected, WorkspaceLayout.Slug(title, 40));

    [Fact]
    public void SlugIsCutWithoutTrailingDash() =>
        Assert.Equal("abc", WorkspaceLayout.Slug("abc def ghi", 4));

    [Fact]
    public void TaskIdHasTimestampAndSlug() =>
        Assert.Equal("20261214-153000-body-tattoo", WorkspaceLayout.TaskId(new DateTime(2026, 12, 14, 15, 30, 0), "Body Tattoo", _ => false));

    [Fact]
    public void TaskIdAvoidsCollisions()
    {
        var taken = new HashSet<string> { "20261214-153000-x", "20261214-153000-x-2" };
        Assert.Equal("20261214-153000-x-3", WorkspaceLayout.TaskId(new DateTime(2026, 12, 14, 15, 30, 0), "x", taken.Contains));
    }

    [Theory]
    [InlineData("20261214-153000-body-tattoo", true)]
    [InlineData("", false)]
    [InlineData("..", false)]
    [InlineData("a/b", false)]
    [InlineData("a\\b", false)]
    [InlineData("Upper", false)]
    public void TaskIdValidation(string id, bool valid) => Assert.Equal(valid, WorkspaceLayout.IsValidTaskId(id));

    [Fact]
    public void ImportAllowedOnlyUnderImportsAndTasks()
    {
        string ws = Path.Combine(Path.GetTempPath(), "ws");
        Assert.True(WorkspaceLayout.ImportAllowed(ws, Path.Combine(ws, "imports", "a.png")));
        Assert.True(WorkspaceLayout.ImportAllowed(ws, Path.Combine(ws, "tasks", "t1", "paint", "a.png")));
        Assert.False(WorkspaceLayout.ImportAllowed(ws, Path.Combine(ws, "exports", "a.png")));
        Assert.False(WorkspaceLayout.ImportAllowed(ws, Path.Combine(ws, "cards", "a.png")));
        Assert.False(WorkspaceLayout.ImportAllowed(ws, Path.Combine(ws, "imports2", "a.png")));
        Assert.False(WorkspaceLayout.ImportAllowed(ws, Path.Combine(ws, "imports")));
        Assert.False(WorkspaceLayout.ImportAllowed(ws, Path.Combine(Path.GetTempPath(), "other", "imports", "a.png")));
    }

    [Fact]
    public void ReadmeMentionsEveryFolder()
    {
        string readme = WorkspaceLayout.Readme();
        foreach (string f in WorkspaceLayout.Folders) Assert.Contains(f + "/", readme);
    }
}

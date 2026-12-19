using KoikatuMakerMCP.Core;
using KoikatuMakerMCP.Maker.Bones;
using Xunit;

namespace KoikatuMakerMCP.Tests.Bones;

public sealed class HistoryOpsTests
{
    [Fact]
    public void EmptyHistoryIsANormalAnswerWithAMessage()
    {
        var stack = new UndoStack(10);
        var list = HistoryOps.List(stack, 1000);
        Assert.Equal(0, list["count"]);
        Assert.Contains("Nothing to undo", (string)list["message"]);
        var undo = HistoryOps.Undo(stack, 1);
        Assert.Empty((List<object>)undo["undone"]);
        Assert.Equal(0, undo["remaining"]);
        Assert.Contains("Nothing to undo", (string)undo["message"]);
        Assert.DoesNotContain("failed", undo.Keys);
    }

    [Fact]
    public void ListIsNewestFirstWithAges()
    {
        var stack = new UndoStack(10);
        stack.Push("first", 1000, () => { });
        stack.Push("second", 4000, () => { });
        var rows = (List<object>)HistoryOps.List(stack, 6000)["entries"];
        var top = (Dictionary<string, object>)rows[0];
        Assert.Equal("second", top["label"]);
        Assert.Equal(2L, top["ageSeconds"]);
        Assert.Equal("first", ((Dictionary<string, object>)rows[1])["label"]);
    }

    [Fact]
    public void UndoRunsNewestFirstAndReportsWhatRemains()
    {
        var stack = new UndoStack(10);
        var order = new List<string>();
        foreach (var n in new[] { "a", "b", "c" }) { var name = n; stack.Push(name, 0, () => order.Add(name)); }
        var r = HistoryOps.Undo(stack, 2);
        Assert.Equal(new[] { "c", "b" }, order);
        Assert.Equal(2, ((List<object>)r["undone"]).Count);
        Assert.Equal(1, r["remaining"]);
        Assert.DoesNotContain("message", r.Keys);
    }

    [Fact]
    public void AskingForMoreThanExistsUndoesWhatThereIsAndSaysSo()
    {
        var stack = new UndoStack(10);
        stack.Push("only", 0, () => { });
        var r = HistoryOps.Undo(stack, 5);
        Assert.Single((List<object>)r["undone"]);
        Assert.Contains("Only 1", (string)r["message"]);
    }

    [Fact]
    public void AFailingStepStopsTheRunAndOlderEntriesStayUntouched()
    {
        var stack = new UndoStack(10);
        bool oldestRan = false;
        stack.Push("oldest", 0, () => oldestRan = true);
        stack.Push("broken", 0, () => throw new InvalidOperationException("boom"));
        stack.Push("newest", 0, () => { });
        var r = HistoryOps.Undo(stack, 3);
        Assert.Single((List<object>)r["undone"]);
        var failed = (Dictionary<string, object>)r["failed"];
        Assert.Equal("broken", failed["label"]);
        Assert.Contains("boom", (string)failed["error"]);
        Assert.False(oldestRan);
        Assert.Equal(1, r["remaining"]);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(51)]
    public void StepsOutOfRangeAreBadArgs(int steps)
    {
        Assert.Equal(ErrorCodes.BadArgs, Assert.Throws<CommandException>(() => HistoryOps.Undo(new UndoStack(5), steps)).Code);
    }
}

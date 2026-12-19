using KoikatuMakerMCP.Core;
using Xunit;

namespace KoikatuMakerMCP.Tests;

public sealed class UndoStackTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SnapshotUndoSkipsManualChangesWithoutRunningAnyPartOfTheInverse(bool manual)
    {
        var stack = new UndoStack(4);
        int changes = 0;
        int id = stack.Group("outfit", 1, () => stack.Push("item", 1, () => changes++),
            () => changes++, () => changes++);
        stack.GuardLast(() => !manual, "outfit");
        Assert.Equal(id, stack.LastId);
        var entry = stack.UndoLast();
        Assert.Equal(manual ? 1 : 3, changes);
        Assert.Equal(manual, entry.Notes.Any());
        Assert.Equal(0, stack.LastId);
    }

    [Fact]
    public void GroupCommitsOnceAndUndoesInReverseEvenBeyondCapacity()
    {
        var s = new UndoStack(1);
        var log = new List<string>();
        var id = s.Group("batch", 1, () =>
        {
            s.Push("a", 1, () => log.Add("a"));
            s.Push("b", 1, () => log.Add("b"));
        }, () => log.Add("sync"));
        Assert.Equal(new[] { "sync" }, log);
        Assert.Equal(id, s.UndoLast().Id);
        Assert.Equal(new[] { "sync", "b", "a", "sync" }, log);
        Assert.Equal(0, s.Count);
    }

    [Fact]
    public void NativeSnapshotReplacesItemUndoOnSuccessAndFailure()
    {
        var s = new UndoStack(2);
        int restores = 0;
        void Edit() => s.Push("swap", 1, () => throw new InvalidOperationException("stale item"));
        void Restore() => restores++;
        s.Group("swap", 1, Edit, () => { }, Restore);
        s.UndoLast();
        Assert.Equal(1, restores);
        Assert.Throws<ArgumentException>(() => s.Group("swap", 2, () => { Edit(); throw new ArgumentException(); }, () => { }, Restore));
        Assert.Equal(2, restores);
        Assert.Equal(0, s.Count);
    }

    [Fact]
    public void FailedBatchRollsBackWithoutEvictingEarlierUndo()
    {
        var s = new UndoStack(1);
        int value = 1;
        s.Push("original", 0, () => value = 0);
        Assert.Throws<ArgumentException>(() => s.Group("batch", 1, () =>
        {
            value = 2;
            s.Push("item", 1, () => value = 1);
            throw new ArgumentException();
        }, () => throw new InvalidOperationException()));
        Assert.Equal(1, value);
        Assert.Equal("original", s.UndoLast().Label);
        Assert.Equal(0, value);
    }

    [Fact]
    public void UndoRunsNewestFirstAndRemovesTheEntry()
    {
        var s = new UndoStack(10);
        var log = new List<string>();
        s.Push("a", 1, () => log.Add("a"));
        s.Push("b", 2, () => log.Add("b"));
        Assert.Equal("b", s.UndoLast()!.Label);
        Assert.Equal("a", s.UndoLast()!.Label);
        Assert.Null(s.UndoLast());
        Assert.Equal(new[] { "b", "a" }, log);
    }

    [Fact]
    public void BoundedAndClearable()
    {
        var s = new UndoStack(2);
        for (int i = 0; i < 5; i++) s.Push("e" + i, i, () => { });
        Assert.Equal(2, s.Count);
        Assert.Equal("e4", s.List()[0].Label);
        s.Clear();
        Assert.Equal(0, s.Count);
    }

    [Fact]
    public void FailingUndoStaysRemoved()
    {
        var s = new UndoStack(3);
        s.Push("x", 0, () => throw new InvalidOperationException("boom"));
        Assert.Throws<InvalidOperationException>(() => s.UndoLast());
        Assert.Equal(0, s.Count);
    }

    [Fact]
    public void NotedUndoReportsWhatItLeftAlone()
    {
        var s = new UndoStack(5);
        s.PushNoted("edit", 0, notes => notes.Add("face.eye.width was changed after this edit"));
        var e = s.UndoLast()!;
        Assert.Single(e.Notes);
        var ops = new UndoStack(5);
        ops.PushNoted("edit", 0, notes => notes.Add("kept"));
        var res = KoikatuMakerMCP.Maker.Bones.HistoryOps.Undo(ops, 1);
        var row = (Dictionary<string, object>)((List<object>)res["undone"])[0];
        Assert.Equal(new List<string> { "kept" }, row["notes"]);
    }

    [Fact]
    public void SimulatedMissingParsesTheEnvironmentList()
    {
        var set = KoikatuMakerMCP.Core.SimulatedMissing.Parse(" ABMX, kcox;materialeditor ");
        Assert.Equal(new[] { "abmx", "kcox", "materialeditor" }, set.OrderBy(x => x).ToArray());
        Assert.Empty(KoikatuMakerMCP.Core.SimulatedMissing.Parse(null));
    }
}

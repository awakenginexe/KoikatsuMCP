using KoikatuMakerMCP.Core;
using KoikatuMakerMCP.Maker.Bones;
using Xunit;

namespace KoikatuMakerMCP.Tests.Bones;

public sealed class CheckpointIndexTests : IDisposable
{
    private readonly string work = Path.Combine(Path.GetTempPath(), "kkmcp-cp-" + Guid.NewGuid().ToString("N"));
    private readonly string game = Path.Combine(Path.GetTempPath(), "kkmcp-cpg-" + Guid.NewGuid().ToString("N"));

    public CheckpointIndexTests() { Directory.CreateDirectory(work); Directory.CreateDirectory(game); }

    public void Dispose()
    {
        try { Directory.Delete(work, true); } catch { }
        try { Directory.Delete(game, true); } catch { }
    }

    private CheckpointStore Store() => new(new Sandbox(work, game));

    private static CheckpointEntry Entry(string name, string file) => new()
    {
        Name = name, Slug = CheckpointIndex.Slugify(name), File = file, CreatedUtc = "2026-01-01T00:00:00Z", Note = "n", Bytes = 10, Sex = "female",
        ShapesHash = "s", AbmxHash = "a", AbmxCount = 3
    };

    [Theory]
    [InlineData("Wide hips v2", "wide-hips-v2")]
    [InlineData("  ../../evil\\name  ", "evil-name")]
    [InlineData("!!!", "checkpoint")]
    [InlineData("", "checkpoint")]
    public void SlugsAreLowerCaseAsciiWithSingleHyphens(string name, string slug) => Assert.Equal(slug, CheckpointIndex.Slugify(name));

    [Fact]
    public void SlugIsLengthBounded() => Assert.True(CheckpointIndex.Slugify(new string('a', 200)).Length <= 32);

    [Fact]
    public void NamesAreCleanedAndBounded()
    {
        Assert.Equal("a b", CheckpointIndex.CleanName("  a b "));
        Assert.Throws<CommandException>(() => CheckpointIndex.CleanName("   "));
        Assert.Throws<CommandException>(() => CheckpointIndex.CleanName(new string('x', 61)));
        Assert.Throws<CommandException>(() => CheckpointIndex.CleanName("a\nb"));
        Assert.Throws<CommandException>(() => CheckpointIndex.CleanName("a" + (char)0x2028 + "b"));
        Assert.Null(CheckpointIndex.CleanNote(null));
        Assert.Null(CheckpointIndex.CleanNote("  "));
        Assert.Equal("l1\nl2", CheckpointIndex.CleanNote("l1\nl2"));
        Assert.Throws<CommandException>(() => CheckpointIndex.CleanNote(new string('x', 301)));
        Assert.Throws<CommandException>(() => CheckpointIndex.CleanNote("a\u0001"));
    }

    [Fact]
    public void AutoNameUsesTheNextIdAndDuplicatesAreRefusedIgnoringCase()
    {
        var idx = new CheckpointIndex();
        Assert.Equal("cp1", idx.ChooseName(null));
        idx.Add(Entry("Base", "a.png"));
        Assert.Equal("cp2", idx.ChooseName(null));
        var ex = Assert.Throws<CommandException>(() => idx.ChooseName("base"));
        Assert.Equal(ErrorCodes.Exists, ex.Code);
        Assert.Equal("other", idx.ChooseName(" other "));
    }

    [Fact]
    public void FindNeedsExactlyOneSelectorAndExplainsMisses()
    {
        var idx = new CheckpointIndex();
        var a = idx.Add(Entry("Base", "a.png"));
        Assert.Same(a, idx.Find("BASE", null));
        Assert.Same(a, idx.Find(null, a.Id));
        Assert.Equal(ErrorCodes.BadArgs, Assert.Throws<CommandException>(() => idx.Find(null, null)).Code);
        Assert.Equal(ErrorCodes.BadArgs, Assert.Throws<CommandException>(() => idx.Find("Base", 1)).Code);
        var miss = Assert.Throws<CommandException>(() => idx.Find("nope", null));
        Assert.Equal(ErrorCodes.NotFound, miss.Code);
        Assert.Contains("1:Base", miss.Hint);
    }

    [Fact]
    public void PruneRemovesOnlyTheOldestBeyondTheLimit()
    {
        var idx = new CheckpointIndex { Limit = 3 };
        for (int i = 1; i <= 5; i++) idx.Add(Entry("n" + i, "f" + i + ".png"));
        var removed = idx.Prune();
        Assert.Equal(new[] { "n1", "n2" }, removed.Select(e => e.Name));
        Assert.Equal(new[] { "n3", "n4", "n5" }, idx.Entries.Select(e => e.Name));
        Assert.Empty(idx.Prune());
        Assert.Equal(6, idx.NextId); // ids are never reused
    }

    [Fact]
    public void FileNamesAreTimestampedAndCollisionsGetASuffix()
    {
        var t = new DateTime(2026, 3, 4, 5, 6, 7, DateTimeKind.Utc);
        Assert.Equal("20260304-050607-base.png", CheckpointIndex.MakeFileName(t, "base", _ => false));
        var taken = new HashSet<string> { "20260304-050607-base.png", "20260304-050607-base-2.png" };
        Assert.Equal("20260304-050607-base-3.png", CheckpointIndex.MakeFileName(t, "base", taken.Contains));
    }

    [Theory]
    [InlineData("a.png", true)]
    [InlineData("A.PNG", true)]
    [InlineData("../a.png", false)]
    [InlineData("sub/a.png", false)]
    [InlineData("a.txt", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void OnlyBarePngNamesAreAcceptedFromTheIndex(string? file, bool ok) => Assert.Equal(ok, CheckpointIndex.IsBareFileName(file));

    [Fact]
    public void IndexRoundTripsThroughJson()
    {
        var idx = new CheckpointIndex();
        idx.Add(Entry("Base", "a.png"));
        idx.Add(Entry("Two", "b.png"));
        var back = CheckpointIndex.TryParse(idx.ToJson())!;
        Assert.Equal(2, back.Entries.Count);
        Assert.Equal(3, back.NextId);
        var e = back.Entries[1];
        Assert.Equal(("Two", "two", "b.png", "n", 10L, "female", "s", "a", 3), (e.Name, e.Slug, e.File, e.Note, e.Bytes, e.Sex, e.ShapesHash, e.AbmxHash, e.AbmxCount));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("{\"checkpoints\":[{\"id\":1}]}")]
    [InlineData("{\"checkpoints\":[{\"id\":1,\"name\":\"x\",\"slug\":\"x\",\"file\":\"../x.png\"}]}")]
    public void CorruptOrHostileIndexTextParsesToNull(string text) => Assert.Null(CheckpointIndex.TryParse(text));

    [Fact]
    public void StoreStartsEmptyAndSavesAtomically()
    {
        var store = Store();
        var idx = store.Load(out var warning);
        Assert.Null(warning);
        Assert.Empty(idx.Entries);
        idx.Add(Entry("Base", "a.png"));
        store.Save(idx);
        Assert.False(File.Exists(Path.Combine(store.Folder, "index.json.tmp")));
        Assert.Equal("Base", Store().Load(out _).Entries.Single().Name);
    }

    [Fact]
    public void ACorruptIndexIsSetAsideNotCrashedOn()
    {
        var store = Store();
        File.WriteAllText(Path.Combine(store.Folder, "index.json"), "{{{{");
        var idx = store.Load(out var warning);
        Assert.Empty(idx.Entries);
        Assert.Contains("index.json.bad", warning);
        Assert.True(File.Exists(Path.Combine(store.Folder, "index.json.bad")));
        Assert.False(File.Exists(Path.Combine(store.Folder, "index.json")));
    }

    [Fact]
    public void NewCardPathRefusesOverwriteAndPathTricks()
    {
        var store = Store();
        string path = store.NewCardPath("a.png");
        Assert.StartsWith(store.Folder, path);
        File.WriteAllBytes(path, new byte[] { 1 });
        Assert.True(store.CardExists("a.png"));
        Assert.Throws<CommandException>(() => store.NewCardPath("a.png"));
        Assert.Throws<CommandException>(() => store.NewCardPath("..\\..\\escape.png"));
    }

    [Fact]
    public void DeleteRemovesOnlyTheIndexedCardAndToleratesAMissingOne()
    {
        var store = Store();
        string path = store.NewCardPath("a.png");
        File.WriteAllBytes(path, new byte[] { 1 });
        string stray = Path.Combine(store.Folder, "stray.png");
        File.WriteAllBytes(stray, new byte[] { 1 });
        var e = Entry("Base", "a.png");
        Assert.True(store.DeleteCard(e));
        Assert.False(File.Exists(path));
        Assert.True(File.Exists(stray));
        Assert.False(store.DeleteCard(e));
    }

    [Fact]
    public void AHandEditedIndexCannotPointOutsideTheFolder()
    {
        var store = Store();
        var evil = Entry("Evil", "..\\..\\x.png");
        Assert.Throws<CommandException>(() => store.ExistingCardPath(evil));
        Assert.Throws<CommandException>(() => store.DeleteCard(evil));
    }
}

public sealed class FingerprintTests
{
    private static ModLine Line(string name, int loc, params BoneValues[] slots) => new() { Name = name, Location = loc, Slots = slots.ToList() };
    private static BoneValues Scaled(double s) => new() { Scale = V3.Uniform(s) };

    [Fact]
    public void ShapesAreStableUnderTinyNoiseAndSensitiveToRealChanges()
    {
        var face = new float[] { 0.5f, 0.25f };
        var body = new float[] { 0.1f };
        string h = Fingerprint.Shapes(face, body);
        Assert.Equal(h, Fingerprint.Shapes(new float[] { 0.50001f, 0.25f }, body));
        Assert.NotEqual(h, Fingerprint.Shapes(new float[] { 0.51f, 0.25f }, body));
        Assert.NotEqual(h, Fingerprint.Shapes(body, face)); // face and body are not interchangeable
    }

    [Fact]
    public void ModifierDigestIgnoresOrderEmptyOnesAndTheLegacyLocationSpelling()
    {
        string a = Fingerprint.Modifiers(new[] { Line("x", 1, Scaled(1.2)), Line("y", 1, Scaled(1.3)) }, out int ca);
        string b = Fingerprint.Modifiers(new[] { Line("y", 0, Scaled(1.3)), Line("empty", 1, new BoneValues()), Line("x", 1, Scaled(1.2)) }, out int cb);
        Assert.Equal(a, b);
        Assert.Equal(2, ca);
        Assert.Equal(2, cb);
    }

    [Fact]
    public void ModifierDigestSeesValueSlotAndLocationDifferences()
    {
        string baseline = Fingerprint.Modifiers(new[] { Line("x", 1, Scaled(1.2)) }, out _);
        Assert.NotEqual(baseline, Fingerprint.Modifiers(new[] { Line("x", 1, Scaled(1.3)) }, out _));
        Assert.NotEqual(baseline, Fingerprint.Modifiers(new[] { Line("x", 1, Scaled(1.2), Scaled(1.2)) }, out _));
        Assert.NotEqual(baseline, Fingerprint.Modifiers(new[] { Line("x", 10, Scaled(1.2)) }, out _));
        Assert.NotEqual(Fingerprint.Modifiers(new List<ModLine>(), out int none), baseline);
        Assert.Equal(0, none);
    }

    [Fact]
    public void CompareNamesWhatDiffers()
    {
        Assert.Empty(Fingerprint.Compare("s", "s", "a", 2, "a", 2));
        var d = Fingerprint.Compare("s", "t", "a", 2, "b", 0);
        Assert.Equal(2, d.Count);
        Assert.Contains("checkpoint had 2", d[1]);
    }
}

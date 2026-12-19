using KoikatuMakerMCP.Core;
using Xunit;

namespace KoikatuMakerMCP.Tests;

public sealed class PathPolicyTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "kkmcp-pp-" + Guid.NewGuid().ToString("N"));
    private readonly string outside = Path.Combine(Path.GetTempPath(), "kkmcp-out-" + Guid.NewGuid().ToString("N"));
    private readonly PathPolicy policy;

    public PathPolicyTests()
    {
        Directory.CreateDirectory(root);
        Directory.CreateDirectory(outside);
        policy = new PathPolicy(new[] { root });
    }

    public void Dispose()
    {
        try { Directory.Delete(root, true); } catch { }
        try { Directory.Delete(outside, true); } catch { }
    }

    private CommandException Fails(Func<string> act, string code)
    {
        var e = Assert.Throws<CommandException>(act);
        Assert.Equal(code, e.Code);
        return e;
    }

    [Fact]
    public void RelativePathsResolveInsideDefaultRoot()
    {
        string p = policy.Resolve("cards/a.png", new[] { ".png" }, false, true, false);
        Assert.StartsWith(Path.GetFullPath(root), p, StringComparison.OrdinalIgnoreCase);
        Assert.EndsWith("a.png", p);
    }

    [Fact]
    public void AbsolutePathInsideRootIsAccepted()
    {
        string p = policy.Resolve(Path.Combine(root, "sub", "x.png"), new[] { ".png" }, false, true, false);
        Assert.Equal(Path.GetFullPath(Path.Combine(root, "sub", "x.png")), p);
    }

    [Theory]
    [InlineData("../escape.png")]
    [InlineData("a/../../escape.png")]
    public void TraversalOutOfRootIsRejected(string rel)
    {
        Fails(() => policy.Resolve(rel, new[] { ".png" }, false, true, false), ErrorCodes.ForbiddenPath);
    }

    [Fact]
    public void AbsolutePathOutsideRootIsRejected()
    {
        Fails(() => policy.Resolve(Path.Combine(outside, "x.png"), null, false, true, false), ErrorCodes.ForbiddenPath);
    }

    [Fact]
    public void SiblingFolderWithSamePrefixIsRejected()
    {
        Fails(() => policy.Resolve(root + "-evil\\x.png", null, false, true, false), ErrorCodes.ForbiddenPath);
    }

    [Theory]
    [InlineData("\\\\server\\share\\x.png")]
    [InlineData("//server/share/x.png")]
    [InlineData("\\\\?\\C:\\x.png")]
    public void UncAndDevicePathsAreRejected(string p)
    {
        Fails(() => policy.Resolve(p, null, false, true, false), ErrorCodes.ForbiddenPath);
    }

    [Fact]
    public void AlternateDataStreamsAreRejected()
    {
        Fails(() => policy.Resolve("a.png:hidden", null, false, true, false), ErrorCodes.ForbiddenPath);
    }

    [Theory]
    [InlineData("CON.png")]
    [InlineData("nul")]
    [InlineData("dir/COM1.txt")]
    [InlineData("trailingdot.")]
    [InlineData("trailingspace ")]
    public void WindowsReservedNamesAreRejected(string p)
    {
        Fails(() => policy.Resolve(p, null, false, true, false), ErrorCodes.ForbiddenPath);
    }

    [Fact]
    public void ExtensionAllowListIsEnforced()
    {
        Fails(() => policy.Resolve("evil.exe", new[] { ".png" }, false, true, false), ErrorCodes.ForbiddenPath);
        policy.Resolve("OK.PNG", new[] { ".png" }, false, true, false);
    }

    [Fact]
    public void OverwriteIsRefusedUnlessAllowed()
    {
        string f = Path.Combine(root, "exists.png");
        File.WriteAllText(f, "x");
        Fails(() => policy.Resolve("exists.png", new[] { ".png" }, false, true, false), ErrorCodes.Exists);
        Assert.Equal(f, policy.Resolve("exists.png", new[] { ".png" }, false, true, true), ignoreCase: true);
    }

    [Fact]
    public void MustExistReportsNotFound()
    {
        Fails(() => policy.Resolve("missing.png", new[] { ".png" }, true, false, false), ErrorCodes.NotFound);
    }

    [Fact]
    public void JunctionsAreNotFollowed()
    {
        if (!OperatingSystem.IsWindows()) return;
        string link = Path.Combine(root, "link");
        var psi = new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{outside}\"")
        { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true };
        using (var pr = System.Diagnostics.Process.Start(psi)!) pr.WaitForExit();
        if (!Directory.Exists(link)) return; // junction creation not permitted in this environment
        Fails(() => policy.Resolve("link/x.png", new[] { ".png" }, false, true, false), ErrorCodes.ForbiddenPath);
    }

    [Fact]
    public void SandboxReadsGameUserDataButWritesOnlyWorkspace()
    {
        string game = Path.Combine(outside, "game");
        Directory.CreateDirectory(Path.Combine(game, "UserData", "chara"));
        string card = Path.Combine(game, "UserData", "chara", "c.png");
        File.WriteAllText(card, "x");
        var sb = new Sandbox(Path.Combine(root, "ws"), game);

        Assert.Equal(card, sb.ResolveRead(card, ".png"), ignoreCase: true);
        Fails(() => sb.ResolveWrite(card, true, ".png"), ErrorCodes.ForbiddenPath);
        Assert.StartsWith(Path.GetFullPath(Path.Combine(root, "ws")), sb.ResolveWrite("cards/new.png", false, ".png"), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void SandboxRefusesToOverwriteUnlessTheCallerAsks()
    {
        var sb = new Sandbox(Path.Combine(root, "ws2"), Path.Combine(outside, "game2"));
        string first = sb.ResolveWrite("cards/a.png", false, ".png");
        File.WriteAllText(first, "x");
        Fails(() => sb.ResolveWrite("cards/a.png", false, ".png"), ErrorCodes.Exists);
        Assert.Equal(first, sb.ResolveWrite("cards/a.png", true, ".png"), ignoreCase: true);
        Assert.Equal("x", File.ReadAllText(first));
    }

    [Theory]
    [InlineData(".")]
    [InlineData("sub/..")]
    [InlineData("")]
    public void TheRootFolderItselfIsNeverAFileTarget(string p)
    {
        Assert.ThrowsAny<CommandException>(() => policy.Resolve(p, null, false, true, true));
    }

    [Fact]
    public void ExistingFilesOutsideTheWorkspaceStayUntouchedByAFailedWrite()
    {
        string victim = Path.Combine(outside, "victim.png");
        File.WriteAllText(victim, "keep");
        var sb = new Sandbox(Path.Combine(root, "ws3"), Path.Combine(outside, "game3"));
        Fails(() => sb.ResolveWrite(victim, true, ".png"), ErrorCodes.ForbiddenPath);
        Fails(() => sb.ResolveWrite("../../victim.png", true, ".png"), ErrorCodes.ForbiddenPath);
        Assert.Equal("keep", File.ReadAllText(victim));
    }
}

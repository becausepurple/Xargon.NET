using Xunit;
using XargonNET.Engine;

namespace XargonNET.Tests;

public sealed class UserDataNamespaceTests : IDisposable
{
    private readonly string _tmp = Path.Combine(Path.GetTempPath(), "xargon-nstest-" + Guid.NewGuid().ToString("N"));
    private UserDataStore Base() => new(Path.Combine(_tmp, "store"));
    private string Dir(params string[] parts) => Path.Combine(new[] { _tmp }.Concat(parts).ToArray());

    public void Dispose()
    {
        try { if (Directory.Exists(_tmp)) Directory.Delete(_tmp, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private static string Segment(UserDataStore baseStore, UserDataStore custom)
    {
        var prefix = baseStore.Root! + Path.DirectorySeparatorChar;
        Assert.StartsWith(prefix, custom.Root!);
        return custom.Root![prefix.Length..];
    }

    [Theory]
    [InlineData("a\0b")]
    [InlineData("")]
    public void ForAssetsIsTotal(string bad)
    {
        var s = Base();
        UserDataStore r = s.ForAssets(bad, false); // must not throw
        Assert.NotSame(s, r);
        // Observed: NUL and "" both make Path.GetFullPath throw ArgumentException on every OS, so the store is unavailable.
        // Holding either unavailable or a safe namespaced store keeps the assertion OS-independent.
        Assert.True(!r.IsAvailable || r.Root!.StartsWith(s.Root! + Path.DirectorySeparatorChar, StringComparison.Ordinal));
        Assert.False(r.IsAvailable);
    }

    [Fact]
    public void DefaultFolderKeepsTheSameStore()
    {
        var s = Base();
        Assert.Same(s, s.ForAssets(Dir("game"), isDefault: true));
        Assert.Equal(s.Root, s.ForAssets(Dir("game"), true).Root);
    }

    [Fact]
    public void CustomFolderGetsASubfolderOfTheStore()
    {
        var s = Base();
        var c = s.ForAssets(Dir("mygame"), false);
        Assert.NotSame(s, c);
        Assert.StartsWith(s.Root! + Path.DirectorySeparatorChar, c.Root!);
        Assert.Contains("assets-mygame-", c.Root!, StringComparison.OrdinalIgnoreCase); // leaf is upper-cased where case is ignored
        Assert.StartsWith("assets-mygame-", Segment(s, c), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void SameFolderDifferentSpellingGivesSameRoot()
    {
        var s = Base();
        var abs = s.ForAssets(Dir("a", "game"), false).Root;
        var trailing = s.ForAssets(Dir("a", "game") + Path.DirectorySeparatorChar, false).Root;
        var dots = s.ForAssets(Path.Combine(Dir("a", "b"), "..", "game"), false).Root;
        var rel = s.ForAssets(Path.GetRelativePath(Directory.GetCurrentDirectory(), Dir("a", "game")), false).Root;
        Assert.Equal(abs, trailing);
        Assert.Equal(abs, dots);
        if (Path.GetPathRoot(Directory.GetCurrentDirectory()) == Path.GetPathRoot(_tmp)) // relative path needs a common root (Windows drives)
            Assert.Equal(abs, rel);
    }

    [Fact]
    public void DifferentFoldersGetDifferentRoots()
    {
        var s = Base();
        Assert.NotEqual(s.ForAssets(Dir("p1", "game"), false).Root, s.ForAssets(Dir("p2", "game"), false).Root);
    }

    [Theory]
    [InlineData("my game")]
    [InlineData("caf\u00e9 \u65e5\u672c")]
    [InlineData("a;b:c*d?e")]
    [InlineData("CON")]
    [InlineData("NUL")]
    [InlineData("..")]
    [InlineData(".")]
    [InlineData("...")]
    [InlineData("this-is-a-very-long-folder-name-that-goes-on-and-on-and-on-and-on-and-on-and-on")]
    public void UnusualLeafNamesAreSanitised(string leaf)
    {
        var s = Base();
        var seg = Segment(s, s.ForAssets(Path.Combine(Dir("x"), leaf), false));
        Assert.Equal(-1, seg.IndexOfAny(new[] { '/', (char)92, Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }));
        Assert.Matches("^assets-[A-Za-z0-9._-]+-[0-9a-f]{8}$", seg);
        Assert.True(seg.Length <= "assets-".Length + 32 + 1 + 8);
        Assert.NotEqual(".", seg);
        Assert.NotEqual("..", seg);
    }

    [Fact]
    public void LeafIsSanitisedToExpectedText()
    {
        Assert.StartsWith("assets-my_game-", Name("my game"));
        Assert.StartsWith("assets-caf_-", Name("caf\u00e9"));   // one char, one underscore
        // Windows GetFullPath strips trailing dots, so the dot-only guard is tested on the helper directly.
        Assert.Equal("folder", UserDataStore.SanitiseLeaf(".."));
        Assert.Equal("folder", UserDataStore.SanitiseLeaf("."));
        Assert.Equal("folder", UserDataStore.SanitiseLeaf("..."));
        Assert.Equal("folder", UserDataStore.SanitiseLeaf(""));
        Assert.Equal(".a", UserDataStore.SanitiseLeaf(".a"));
        Assert.StartsWith("assets-" + new string('a', 32) + "-", Name(new string('a', 50)));
        Assert.StartsWith("assets-Keep.me_ok-1-", Name("Keep.me_ok-1"));

        static string Name(string leaf) => UserDataStore.NamespaceName(Path.Combine(Path.GetTempPath(), "p", leaf), false);
    }

    [Fact]
    public void RootFolderGetsFolderLeaf()
    {
        var root = Path.GetPathRoot(Path.GetTempPath())!;
        Assert.Matches("^assets-folder-[0-9a-f]{8}$", UserDataStore.NamespaceName(root, false));
    }

    [Fact]
    public void HashIsPinnedToSha256FirstEightHexDigits()
    {
        // SHA-256("/abc/def") starts with this; pins algorithm, encoding and length.
        Assert.Equal("9bfd2f9d", UserDataStore.HashOf("/abc/def"));
    }

    [Fact]
    public void NameIsStableAcrossCalls()
    {
        var p = Dir("stable");
        Assert.Equal(UserDataStore.NamespaceName(p, false), UserDataStore.NamespaceName(p, false));
    }

    [Fact]
    public void CaseIsFoldedOnlyWhenIgnoringCase()
    {
        var lower = Dir("Case", "game");
        var upper = lower.ToUpperInvariant();
        Assert.Equal(UserDataStore.NamespaceName(lower, true), UserDataStore.NamespaceName(upper, true));
        Assert.NotEqual(UserDataStore.NamespaceName(lower, false), UserDataStore.NamespaceName(upper, false));
    }

    [Fact]
    public void TrailingSeparatorIsTrimmedInBothModes()
    {
        var p = Dir("trim");
        foreach (var ic in new[] { true, false })
            Assert.Equal(UserDataStore.NamespaceName(p, ic), UserDataStore.NamespaceName(p + Path.DirectorySeparatorChar, ic));
    }

    [Fact]
    public void UnavailableStoreStaysUnavailable()
    {
        var u = UserDataStore.FromFolders(_ => "");
        Assert.False(u.IsAvailable);
        var c = u.ForAssets(Dir("game"), false);
        Assert.Same(u, c);
        Assert.False(c.IsAvailable);
        Assert.Null(c.Root);
    }

    [Fact]
    public void CustomFolderNeverSharesFilesWithTheDefault()
    {
        var def = Base();
        var custom = def.ForAssets(Dir("game"), false);
        var cfg = new ConfigFile();
        cfg.HiNames[0] = "CUSTOM";
        cfg.HiScores[0] = 1234;
        Assert.True(cfg.Save(custom, 1));

        Assert.True(File.Exists(Path.Combine(custom.Root!, "config.xr1")));
        Assert.False(File.Exists(def.PathFor("config.xr1")));

        var defCfg = new ConfigFile();
        defCfg.HiNames[0] = "DEFAULT";
        Assert.True(defCfg.Save(def, 1));
        Assert.Equal("CUSTOM", ConfigFile.Load(custom, 1).HiNames[0]);
        Assert.Equal("DEFAULT", ConfigFile.Load(def, 1).HiNames[0]);
    }
}

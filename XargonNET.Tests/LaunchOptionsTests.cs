using Xunit;
using XargonNET.Engine;

namespace XargonNET.Tests;

public class LaunchOptionsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "xargon-launch-" + Guid.NewGuid().ToString("N"));

    public LaunchOptionsTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private string MakeDir(string name, int[] episodes, bool lower = false, string[]? extra = null)
    {
        string dir = Path.Combine(_root, name);
        Directory.CreateDirectory(dir);
        foreach (int e in episodes)
            foreach (string n in new[] { "GRAPHICS", "TILES", "MAP" })
                Touch(dir, lower ? $"{n}.XR{e}".ToLowerInvariant() : $"{n}.XR{e}");
        foreach (string f in extra ?? Array.Empty<string>()) Touch(dir, f);
        return dir;
    }

    private static void Touch(string dir, string file) => File.WriteAllBytes(Path.Combine(dir, file), new byte[] { 1 });

    private static LaunchOptions Parse(params string[] args)
    {
        Assert.True(LaunchArgs.TryParse(args, out var o, out string error), error);
        return o;
    }

    private static string ParseError(params string[] args)
    {
        Assert.False(LaunchArgs.TryParse(args, out _, out string error));
        Assert.False(string.IsNullOrWhiteSpace(error));
        Assert.DoesNotContain('\n', error);
        return error;
    }

    private static string ResolveError(LaunchOptions o, Func<string>? def = null)
    {
        Assert.False(LaunchArgs.TryResolve(o, def ?? NoDefault, out _, out string error));
        Assert.False(string.IsNullOrWhiteSpace(error));
        Assert.DoesNotContain('\n', error);
        return error;
    }

    private static LaunchPlan Resolve(LaunchOptions o, Func<string>? def = null)
    {
        Assert.True(LaunchArgs.TryResolve(o, def ?? NoDefault, out var plan, out string error), error);
        return plan;
    }

    private static string NoDefault() => throw new DirectoryNotFoundException("no default");

    // ---- parser ----

    [Fact]
    public void NoArgsAreAllDefaults()
    {
        var o = Parse();
        Assert.Equal(new LaunchOptions(null, null, null, false), o);
    }

    [Fact]
    public void EachOptionInBothForms()
    {
        Assert.Equal("some dir", Parse("--assets", "some dir").AssetsDir);
        Assert.Equal("some dir", Parse("--assets=some dir").AssetsDir);
        Assert.Equal(2, Parse("--episode", "2").Episode);
        Assert.Equal(3, Parse("--episode=3").Episode);
        Assert.Equal("board_05", Parse("--board", "5").Board);
        Assert.Equal("board_07", Parse("--board=7").Board);
    }

    [Fact]
    public void AnyOrder()
    {
        var a = Parse("--board", "5", "--episode=1", "--assets", "x");
        var b = Parse("--assets=x", "--episode", "1", "--board=5");
        Assert.Equal(new LaunchOptions("x", 1, "board_05", false), a);
        Assert.Equal(a, b);
    }

    [Fact]
    public void HelpForms()
    {
        Assert.True(Parse("--help").Help);
        Assert.True(Parse("-h").Help);
        Assert.False(Parse().Help);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("4")]
    [InlineData("abc")]
    [InlineData("")]
    [InlineData("-1")]
    [InlineData("1.5")]
    public void BadEpisodeValues(string value)
    {
        Assert.Contains(value.Length == 0 ? "--episode" : value, ParseError("--episode=" + value));
    }

    [Fact]
    public void EpisodeValueFormats()
    {
        Assert.Equal(1, Parse("--episode", "01").Episode);
        ParseError("--episode", "+1");
        ParseError("--episode", " 2");
    }

    [Fact]
    public void EmptyAssetsValueIsMissing() => Assert.Contains("--assets", ParseError("--assets", ""));

    [Fact]
    public void AssetsPathWithNulIsAClearError()
    {
        string error = ResolveError(new LaunchOptions("a\0b", null, null, false));
        Assert.StartsWith("Assets folder not found", error);
    }

    [Fact]
    public void UsageMentionsTheEqualsForm() => Assert.Contains("--option=value", LaunchArgs.Usage);

    [Fact]
    public void BadEpisodeMessageNamesValue() =>
        Assert.Equal("Episode must be 1, 2 or 3 (got 'abc').", ParseError("--episode", "abc"));

    [Fact]
    public void MissingValues()
    {
        Assert.Contains("--episode", ParseError("--episode"));
        Assert.Contains("--assets", ParseError("--assets"));
        Assert.Contains("--board", ParseError("--board"));
        Assert.Contains("--assets", ParseError("--assets=")); // empty value counts as missing
        Assert.Contains("--board", ParseError("--board", "--help")); // next option is not a value
    }

    [Fact]
    public void RepeatedOptions()
    {
        Assert.Contains("--episode", ParseError("--episode", "1", "--episode", "2"));
        Assert.Contains("--assets", ParseError("--assets", "a", "--assets=b"));
        Assert.Contains("--board", ParseError("--board", "1", "--board", "2"));
        Assert.Contains("--help", ParseError("--help", "--help"));
    }

    [Fact]
    public void UnknownAndPositional()
    {
        Assert.Equal("Unknown option '--foo'.", ParseError("--foo"));
        Assert.Contains("'stray'", ParseError("stray"));
        Assert.Contains("'--foo=1'", ParseError("--foo=1"));
        Assert.Contains("'--episodes'", ParseError("--episodes", "1"));
    }

    [Theory]
    [InlineData("5", "board_05")]
    [InlineData("05", "board_05")]
    [InlineData("12", "board_12")]
    [InlineData("99", "board_99")]
    [InlineData("1", "board_01")]
    [InlineData("BOARD_05", "board_05")]
    [InlineData("Board_5", "board_5")]
    [InlineData("map", "map")]
    [InlineData("MAP", "map")]
    [InlineData("100", "100")]   // choice: only 1..99 are level numbers; longer digit runs are plain names
    [InlineData("0", "0")]
    public void BoardNormalisation(string given, string expected) =>
        Assert.Equal(expected, Parse("--board", given).Board);

    [Theory]
    [InlineData("../x")]
    [InlineData("a/b")]
    [InlineData("a\\b")]
    [InlineData("a.b")]
    [InlineData("C:x")]
    [InlineData("this_name_is_far_too_long_for_a_board_name")]
    public void BadBoardNames(string given) => Assert.Contains($"'{given}'", ParseError("--board", given));

    [Fact]
    public void EmptyBoardIsMissing() => Assert.Contains("--board", ParseError("--board="));

    // ---- resolver ----

    [Fact]
    public void SeveralEpisodesNoneRequested()
    {
        string dir = MakeDir("two", new[] { 1, 3 });
        var plan = Resolve(new LaunchOptions(dir, null, null, false));
        Assert.Equal(0, plan.Episode);
        Assert.False(plan.EpisodeFixed);
        Assert.Equal(new[] { 1, 3 }, plan.Episodes);
        Assert.Equal(dir, plan.AssetsDir);
        Assert.Null(plan.Board);
    }

    [Fact]
    public void RequestedEpisodeIsFixed()
    {
        string dir = MakeDir("two", new[] { 1, 3 });
        var plan = Resolve(new LaunchOptions(dir, 3, null, false));
        Assert.Equal(3, plan.Episode);
        Assert.True(plan.EpisodeFixed);
    }

    [Fact]
    public void MissingEpisodeListsAvailable()
    {
        string dir = MakeDir("two", new[] { 1, 3 });
        Assert.Equal($"Episode 2 is not in {dir} (available: 1, 3).", ResolveError(new LaunchOptions(dir, 2, null, false)));
    }

    [Fact]
    public void SingleEpisodeFolderIsAutoSelected()
    {
        string dir = MakeDir("one", new[] { 2 });
        var plan = Resolve(new LaunchOptions(dir, null, null, false));
        Assert.Equal(2, plan.Episode);
        Assert.True(plan.EpisodeFixed);
        Assert.Equal(new[] { 2 }, plan.Episodes);
    }

    [Fact]
    public void IncompleteEpisodeDoesNotCount()
    {
        string dir = MakeDir("partial", new[] { 1 });
        Touch(dir, "GRAPHICS.XR2"); // no TILES/MAP
        Assert.Equal(new[] { 1 }, Resolve(new LaunchOptions(dir, null, null, false)).Episodes);
    }

    [Fact]
    public void LowercaseAssetFilesAreDetected()
    {
        string dir = MakeDir("lower", new[] { 1, 2 }, lower: true);
        Assert.Equal(new[] { 1, 2 }, Resolve(new LaunchOptions(dir, null, null, false)).Episodes);
    }

    [Fact]
    public void EmptyFolderIsAnError()
    {
        string dir = MakeDir("empty", Array.Empty<int>());
        Assert.Contains(dir, ResolveError(new LaunchOptions(dir, null, null, false)));
    }

    [Fact]
    public void FileInsteadOfFolderIsAnError()
    {
        string dir = MakeDir("withfile", new[] { 1 });
        string file = Path.Combine(dir, "GRAPHICS.XR1");
        Assert.Equal($"Assets folder not found: {file}.", ResolveError(new LaunchOptions(file, null, null, false)));
    }

    [Fact]
    public void MissingFolderIsAnError()
    {
        string dir = Path.Combine(_root, "nope");
        Assert.Equal($"Assets folder not found: {dir}.", ResolveError(new LaunchOptions(dir, null, null, false)));
    }

    [Fact]
    public void BoardWithFixedEpisode()
    {
        string dir = MakeDir("b", new[] { 1 }, extra: new[] { "BOARD_05.XR1" });
        var plan = Resolve(new LaunchOptions(dir, 1, "board_05", false));
        Assert.Equal("board_05", plan.Board);
        Assert.Equal(1, plan.Episode);
    }

    [Fact]
    public void BoardWithLowercaseFileOnDisk()
    {
        string dir = MakeDir("blower", new[] { 1 }, lower: true, extra: new[] { "board_05.xr1" });
        Assert.Equal("board_05", Resolve(new LaunchOptions(dir, null, "board_05", false)).Board);
    }

    [Fact]
    public void BoardUsesTheResolvedEpisodeSuffix()
    {
        string dir = MakeDir("be", new[] { 1, 2 }, extra: new[] { "BOARD_05.XR2" });
        Assert.Equal("board_05", Resolve(new LaunchOptions(dir, 2, "board_05", false)).Board);
        Assert.Contains("board_05", ResolveError(new LaunchOptions(dir, 1, "board_05", false)));
    }

    [Fact]
    public void BoardNeedsEpisodeWhenSeveral()
    {
        string dir = MakeDir("bs", new[] { 1, 2 }, extra: new[] { "BOARD_05.XR1" });
        Assert.Contains("--episode", ResolveError(new LaunchOptions(dir, null, "board_05", false)));
    }

    [Fact]
    public void BoardWithSingleEpisodeNeedsNoEpisode()
    {
        string dir = MakeDir("b1", new[] { 3 }, extra: new[] { "BOARD_05.XR3" });
        var plan = Resolve(new LaunchOptions(dir, null, "board_05", false));
        Assert.Equal(3, plan.Episode);
    }

    [Fact]
    public void MissingBoardIsAnError()
    {
        string dir = MakeDir("bm", new[] { 1 });
        Assert.Equal($"Board 'board_99' was not found for episode 1 in {dir}.",
            ResolveError(new LaunchOptions(dir, 1, "board_99", false)));
    }

    [Fact]
    public void RelativePathWithDotDotAndTrailingSeparatorMatchesAbsolute()
    {
        string dir = MakeDir("rel dir with spaces", new[] { 1, 2 });
        string sep = Path.DirectorySeparatorChar.ToString();
        string other = MakeDir("other", Array.Empty<int>());
        string spelled = Path.Combine(other, "..", "rel dir with spaces") + sep;
        string relative = Path.GetRelativePath(Directory.GetCurrentDirectory(), spelled);
        // Same folder-equality rule as production: the relative spelling resolves against the cwd, whose drive-letter
        // case may differ from the temp path's.
        bool ignoreCase = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS();
        void Same(string given) =>
            Assert.True(LaunchArgs.PathsEqual(dir, Resolve(new LaunchOptions(given, null, null, false)).AssetsDir, ignoreCase), given);
        Same(dir);
        Same(spelled);
        Same(relative);
        Same(dir + sep);
    }

    [Fact]
    public void DefaultFolderUsedWhenNoPath()
    {
        string dir = MakeDir("def", new[] { 1, 2, 3 });
        var plan = Resolve(new LaunchOptions(null, null, null, false), () => dir);
        Assert.Equal(dir, plan.AssetsDir);
        Assert.True(plan.IsDefaultAssets);
        Assert.Equal(new[] { 1, 2, 3 }, plan.Episodes);
    }

    [Fact]
    public void NoDefaultFolderIsAnErrorMessage()
    {
        const string expected = "Assets folder not found (looked next to the program and in ./Assets).";
        Assert.Equal(expected, ResolveError(new LaunchOptions(null, null, null, false), () => throw new DirectoryNotFoundException("no default")));
        Assert.Equal(expected, ResolveError(new LaunchOptions(null, null, null, false), () => throw new IOException("boom")));
        Assert.Equal(expected, ResolveError(new LaunchOptions(null, null, null, false), () => throw new UnauthorizedAccessException("denied")));
        Assert.Equal(expected, ResolveError(new LaunchOptions(null, null, null, false), () => throw new InvalidOperationException("odd")));
    }

    [Fact]
    public void FinderFailuresNeverFailAnExplicitRun()
    {
        string dir = MakeDir("ex", new[] { 1 });
        foreach (Func<string> finder in new Func<string>[]
                 { () => throw new UnauthorizedAccessException("x"), () => throw new InvalidOperationException("x"),
                   () => throw new ArgumentException("x"), () => throw new NotSupportedException("x") })
            Assert.False(Resolve(new LaunchOptions(dir, null, null, false), finder).IsDefaultAssets);
    }

    [Fact]
    public void FinderIsNotCalledWhenAnExplicitFolderIsInvalid()
    {
        int calls = 0;
        string Finder() { calls++; return _root; }
        ResolveError(new LaunchOptions(Path.Combine(_root, "nope"), null, null, false), Finder);
        Assert.Equal(0, calls);
        string dir = MakeDir("one", new[] { 1 });
        Resolve(new LaunchOptions(dir, null, null, false), Finder);
        Assert.Equal(1, calls); // only to decide IsDefaultAssets
    }

    [Fact]
    public void ExplicitFolderDoesNotNeedADefault()
    {
        string dir = MakeDir("x", new[] { 1 });
        var plan = Resolve(new LaunchOptions(dir, null, null, false), () => throw new DirectoryNotFoundException("none"));
        Assert.False(plan.IsDefaultAssets);
    }

    [Fact]
    public void IsDefaultAssetsForOtherSpellingButNotForACopy()
    {
        string def = MakeDir("game", new[] { 1 });
        string copy = MakeDir("gamecopy", new[] { 1 });
        string sep = Path.DirectorySeparatorChar.ToString();
        string spelling = Path.Combine(_root, "x", "..", "game") + sep;
        Assert.True(Resolve(new LaunchOptions(spelling, null, null, false), () => def).IsDefaultAssets);
        Assert.False(Resolve(new LaunchOptions(copy, null, null, false), () => def).IsDefaultAssets);
        Assert.True(Resolve(new LaunchOptions(def, null, null, false), () => def + sep).IsDefaultAssets);
    }

    [Fact]
    public void IsDefaultAssetsCaseRuleFollowsThePlatform()
    {
        // The case folding itself is covered on every OS by PathsEqualCaseModes; here only the platform choice is
        // asserted, using a copy that exists only in the other case where the file system is case-sensitive.
        string def = MakeDir("CaseGame", new[] { 1 });
        string other = MakeDir("casegame2", new[] { 1 });
        Assert.False(Resolve(new LaunchOptions(other, null, null, false), () => def).IsDefaultAssets);
        bool insensitive = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS();
        if (insensitive)
            Assert.True(Resolve(new LaunchOptions(Path.Combine(_root, "casegame"), null, null, false), () => def).IsDefaultAssets);
        else
            Assert.False(Directory.Exists(Path.Combine(_root, "casegame")) && insensitive);
    }

    [Fact]
    public void PathsEqualCaseModes()
    {
        string a = Path.Combine(_root, "Game");
        string b = Path.Combine(_root, "GAME");
        Assert.True(LaunchArgs.PathsEqual(a, b, ignoreCase: true));
        Assert.False(LaunchArgs.PathsEqual(a, b, ignoreCase: false));
        Assert.True(LaunchArgs.PathsEqual(a, a, ignoreCase: false));
        Assert.False(LaunchArgs.PathsEqual(a, Path.Combine(_root, "Other"), ignoreCase: true));
    }

    [Fact]
    public void UsageMentionsTheOptions()
    {
        Assert.Contains("--assets", LaunchArgs.Usage);
        Assert.Contains("--episode", LaunchArgs.Usage);
        Assert.Contains("--board", LaunchArgs.Usage);
        Assert.Contains("--help", LaunchArgs.Usage);
    }
}

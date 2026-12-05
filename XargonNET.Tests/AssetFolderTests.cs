using Xunit;
using XargonNET.Assets;

namespace XargonNET.Tests;

public sealed class AssetFolderTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "xargon-assetfolder-" + Guid.NewGuid().ToString("N"));

    public AssetFolderTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private string Touch(string name)
    {
        string p = Path.Combine(_dir, name);
        File.WriteAllBytes(p, new byte[] { 1 });
        return p;
    }

    private bool FileSystemFoldsCase()
    {
        string probe = Touch("casefold-probe.tmp");
        return File.Exists(Path.Combine(_dir, "CASEFOLD-PROBE.TMP")) && File.Exists(probe);
    }

    [Fact]
    public void FindsExactCase()
    {
        string p = Touch("GRAPHICS.XR1");
        Assert.Equal(p, AssetFolder.FindFile(_dir, "GRAPHICS.XR1"));
    }

    [Fact]
    public void FindsLowercaseWhenAskedForUppercase()
    {
        string p = Touch("graphics.xr1");
        Assert.Equal(p, AssetFolder.FindFile(_dir, "GRAPHICS.XR1"));
    }

    [Fact]
    public void PrefersExactCaseWhenBothExist()
    {
        if (FileSystemFoldsCase()) return; // both names cannot coexist on a case-folding file system
        Touch("graphics.xr1");
        string upper = Touch("GRAPHICS.XR1");
        Touch("Graphics.Xr1");
        Assert.Equal(upper, AssetFolder.FindFile(_dir, "GRAPHICS.XR1"));
    }

    [Fact]
    public void MissingFileAndMissingDirectoryReturnNull()
    {
        Assert.Null(AssetFolder.FindFile(_dir, "NOPE.XR1"));
        Assert.Null(AssetFolder.FindFile(Path.Combine(_dir, "missing"), "GRAPHICS.XR1"));
        Assert.Empty(AssetFolder.DetectEpisodes(Path.Combine(_dir, "missing")));
    }

    [Fact]
    public void DetectEpisodesNeedsAllThreeFiles()
    {
        Touch("GRAPHICS.XR1");
        Touch("TILES.XR1");
        Assert.Empty(AssetFolder.DetectEpisodes(_dir)); // no MAP
        Touch("GRAPHICS.XR2");
        Touch("MAP.XR2");
        Assert.Empty(AssetFolder.DetectEpisodes(_dir)); // no TILES
        Touch("TILES.XR3");
        Touch("MAP.XR3");
        Assert.Empty(AssetFolder.DetectEpisodes(_dir)); // no GRAPHICS
        File.Delete(Path.Combine(_dir, "TILES.XR3"));
        File.Delete(Path.Combine(_dir, "MAP.XR3"));
        File.Delete(Path.Combine(_dir, "GRAPHICS.XR2"));
        File.Delete(Path.Combine(_dir, "MAP.XR2"));

        Touch("MAP.XR1");
        foreach (var n in new[] { "GRAPHICS", "TILES", "MAP" }) Touch($"{n}.XR3");
        Assert.Equal(new[] { 1, 3 }, AssetFolder.DetectEpisodes(_dir));
    }

    [Fact]
    public void DetectEpisodesWorksWithLowercaseNames()
    {
        foreach (var n in new[] { "graphics", "tiles", "map" }) Touch($"{n}.xr2");
        Assert.Equal(new[] { 2 }, AssetFolder.DetectEpisodes(_dir));
    }

    [Fact]
    public void DetectEpisodesOnRealAssets() =>
        Assert.Equal(new[] { 1, 2, 3 }, AssetFolder.DetectEpisodes(AssetSet.FindAssetsDir()));

    [Fact]
    public void MountWorksFromALowercaseCopy()
    {
        string real = AssetSet.FindAssetsDir();
        foreach (var n in new[] { "GRAPHICS.XR1", "TILES.XR1", "AUDIO.XR1", "MAP.XR1" })
            File.Copy(Path.Combine(real, n), Path.Combine(_dir, n.ToLowerInvariant()));

        var set = AssetSet.Mount(_dir, 1);
        var board = set.LoadBoard("MAP");
        Assert.NotNull(board);
        Assert.Equal(Path.Combine(_dir, "map.xr1"), set.PathFor("MAP"));
    }
}

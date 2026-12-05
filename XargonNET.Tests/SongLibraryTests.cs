using Xunit;
using XargonNET.Audio;

namespace XargonNET.Tests;

public class SongLibraryTests : IDisposable
{
    private readonly string _tmp = Path.Combine(Path.GetTempPath(), "xargon_sl_" + Guid.NewGuid().ToString("N"));

    public SongLibraryTests() => Directory.CreateDirectory(_tmp);

    public void Dispose()
    {
        try { Directory.Delete(_tmp, true); } catch (IOException) { }
    }

    [Fact]
    public void FindPathIsCaseInsensitiveWithEpisodeZeroFallback()
    {
        File.WriteAllBytes(Path.Combine(_tmp, "song_1.xr1"), new byte[1]);
        File.WriteAllBytes(Path.Combine(_tmp, "SONG_D.XR0"), new byte[1]);
        Assert.Equal("song_1.xr1", Path.GetFileName(SongLibrary.FindPath(_tmp, "1", 1)));
        Assert.Equal("SONG_D.XR0", Path.GetFileName(SongLibrary.FindPath(_tmp, "d", 3)));
        Assert.Null(SongLibrary.FindPath(_tmp, "1", 2));
        Assert.Null(SongLibrary.FindPath(_tmp, "../x", 1));
    }

    [Fact]
    public void TryLoadNeverThrows()
    {
        File.WriteAllBytes(Path.Combine(_tmp, "SONG_1.XR1"), new byte[3]); // not a CMF
        Assert.Null(SongLibrary.TryLoad(_tmp, "1", 1));
        Assert.Null(SongLibrary.TryLoad(_tmp, "nope", 1));
        Assert.Null(SongLibrary.TryLoad(_tmp, "a/b", 1));
        Assert.Null(SongLibrary.TryLoad(Path.Combine(_tmp, "missing"), "1", 1));
    }

    [Theory]
    [InlineData("*SONG_32.xr1", "32", 1)]
    [InlineData("#song_0.xr1", "0", 1)]
    [InlineData("SONG_D.XR0", "D", null)]
    [InlineData("&song_10.XR3", "10", 3)]
    [InlineData("*SONG_7", "7", null)]
    [InlineData("32", "32", null)]
    [InlineData("song_d.xr2", "d", 2)]
    public void ParseMarkerNameAcceptsMarkers(string marker, string name, int? episode)
    {
        var r = SongLibrary.ParseMarkerName(marker);
        Assert.NotNull(r);
        Assert.Equal(name, r!.Value.Name);
        Assert.Equal(episode, r.Value.Episode);
    }

    [Theory]
    [InlineData("")]
    [InlineData("*")]
    [InlineData("#")]
    [InlineData("**SONG_1.xr1")]
    [InlineData("*SONG_.xr1")]
    [InlineData("*../SONG_1.xr1")]
    [InlineData("*SONG_a/b.xr1")]
    [InlineData("*SONG_a\b.xr1")]
    [InlineData("*SONG_1.xr")]
    [InlineData("*SONG_1.xr12")]
    [InlineData("*SONG_1.txt")]
    [InlineData("*SONG_1.xr1.xr1")]
    [InlineData("C:")]
    public void ParseMarkerNameRejectsHostileStrings(string marker) => Assert.Null(SongLibrary.ParseMarkerName(marker));

    [Fact]
    public void ParseMarkerNameNull() => Assert.Null(SongLibrary.ParseMarkerName(null));
}

using Xunit;
using XargonNET.Assets;
using XargonNET.Audio;

namespace XargonNET.Tests;

public class MusicDirectorTests
{
    private sealed class FakeSource : IAudioSource
    {
        public int Render(Span<short> interleavedStereo) { interleavedStereo.Clear(); return interleavedStereo.Length / 2; }
    }

    private sealed class Rig
    {
        public readonly List<(string Dir, string Name, int Episode)> Opened = new();
        public readonly List<IAudioSource?> Sunk = new();
        public readonly HashSet<string> Missing = new();
        public bool ThrowOpen, ThrowSink;
        public readonly MusicDirector Director;

        public Rig(string dir = "d", int episode = 1)
        {
            Director = new MusicDirector(
                s => { Sunk.Add(s); if (ThrowSink) throw new InvalidOperationException(); },
                (d, n, e) =>
                {
                    Opened.Add((d, n, e));
                    if (ThrowOpen) throw new InvalidOperationException();
                    return Missing.Contains(n) ? null : new FakeSource();
                });
            Director.Configure(dir, episode);
        }
    }

    [Fact]
    public void StarMarkerStartsTheSongEveryTime()
    {
        var r = new Rig();
        r.Director.Apply("*song_5.xr1", 127);
        r.Director.Apply("*song_5.xr1", 127);
        Assert.Equal(new[] { ("d", "5", 1), ("d", "5", 1) }, r.Opened);
        Assert.Equal(2, r.Sunk.Count);
        Assert.NotSame(r.Sunk[0], r.Sunk[1]);
        Assert.Equal("5", r.Director.Playing);
        Assert.Equal("5", r.Director.Requested);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(32, true)]
    [InlineData(33, false)]
    [InlineData(127, false)]
    public void HashRestartsOnlyInLevelsOneToThirtyTwo(int level, bool restarts)
    {
        var r = new Rig();
        r.Director.Apply("#song_0.xr1", level);
        Assert.Equal(restarts ? 1 : 0, r.Opened.Count);
        Assert.Equal(restarts ? 1 : 0, r.Sunk.Count);
        Assert.Equal(restarts ? "0" : null, r.Director.Playing);
        Assert.Equal("0", r.Director.Requested);
    }

    [Fact]
    public void HashDoesNotInterruptACurrentSongOnTheMap()
    {
        var r = new Rig();
        r.Director.Apply("*song_5.xr1", 5);
        r.Director.Apply("#song_0.xr1", 127);
        Assert.Single(r.Opened);
        Assert.Equal("5", r.Director.Playing);
        Assert.Equal("0", r.Director.Requested);
    }

    [Fact]
    public void AmpersandIsIgnored()
    {
        var r = new Rig();
        r.Director.Apply("*song_5.xr1", 5);
        r.Director.Apply("&end_mac.xr1", 33);
        Assert.Single(r.Opened);
        Assert.Single(r.Sunk);
        Assert.Equal("5", r.Director.Playing);
        Assert.Equal("5", r.Director.Requested);
    }

    [Fact]
    public void MarkerEpisodeBeatsConfiguredEpisode()
    {
        var r = new Rig();
        r.Director.Apply("#song_0.xr2", 1);
        r.Director.Apply("*5", 5);
        Assert.Equal(new[] { ("d", "0", 2), ("d", "5", 1) }, r.Opened);
    }

    [Fact]
    public void MissingSongIsSilenceAndStopsTheOldOne()
    {
        var r = new Rig();
        r.Missing.Add("7");
        r.Director.Apply("*song_5.xr1", 5);
        r.Director.Apply("*song_7.xr1", 7);
        Assert.Null(r.Sunk[^1]);
        Assert.Null(r.Director.Playing);
        Assert.Equal("7", r.Director.Requested);
    }

    [Fact]
    public void ThrowingOpenerIsSilence()
    {
        var r = new Rig();
        r.Director.Apply("*song_5.xr1", 5);
        r.ThrowOpen = true;
        r.Director.Apply("*song_6.xr1", 6);
        Assert.Null(r.Sunk[^1]);
        Assert.Null(r.Director.Playing);
        Assert.Equal("6", r.Director.Requested);
    }

    [Fact]
    public void ThrowingSinkDoesNotPropagate()
    {
        var r = new Rig { ThrowSink = true };
        r.Director.Apply("*song_5.xr1", 5);
        r.Director.SetEnabled(false);
        r.Director.SetEnabled(true);
        r.Director.Stop();
        Assert.Equal("5", r.Director.Requested);
        Assert.Null(r.Director.Playing);
        Assert.True(r.Director.Enabled);
    }

    [Fact]
    public void RequestWhileDisabledStartsOnEnable()
    {
        var r = new Rig();
        r.Director.SetEnabled(false);
        r.Director.Apply("*song_5.xr1", 5);
        Assert.Empty(r.Opened);
        r.Director.SetEnabled(true);
        Assert.Equal(new[] { ("d", "5", 1) }, r.Opened);
        Assert.Equal("5", r.Director.Playing);
    }

    [Fact]
    public void HashThatDidNotRestartIsTheSongRestartedOnEnable()
    {
        var r = new Rig();
        r.Director.Apply("*song_5.xr1", 5);
        r.Director.Apply("#song_0.xr1", 127);
        Assert.Single(r.Opened);
        r.Director.SetEnabled(false);
        r.Director.SetEnabled(true);
        Assert.Equal(("d", "0", 1), r.Opened[^1]);
        Assert.Equal("0", r.Director.Playing);
    }

    [Fact]
    public void ZeroEpisodeMarkerFallsBackToConfiguredEpisode()
    {
        Assert.Null(SongLibrary.ParseMarkerName("*song_5.xr0")!.Value.Episode);
        var r = new Rig("d", 2);
        r.Director.Apply("*song_5.xr0", 5);
        Assert.Equal(new[] { ("d", "5", 2) }, r.Opened);
    }

    [Fact]
    public void ReEnableKeepsTheEpisodeOfTheLastRequestAfterReconfigure()
    {
        var r = new Rig("d", 1);
        r.Director.Apply("*song_5.xr1", 5);
        r.Director.SetEnabled(false);
        r.Director.Configure("d", 2);
        r.Director.SetEnabled(true);
        Assert.Equal(("d", "5", 1), r.Opened[^1]);
    }

    [Fact]
    public void BadMarkerNameIsSilence()
    {
        var r = new Rig();
        r.Director.Apply("*song_5.xr1", 5);
        r.Director.Apply("*../x", 1);
        Assert.Null(r.Sunk[^1]);
        Assert.Null(r.Director.Playing);
        Assert.Equal("5", r.Director.Requested);
    }

    [Fact]
    public void DisabledNeverOpensButRemembers()
    {
        var r = new Rig();
        r.Director.SetEnabled(false);
        r.Director.Apply("*song_5.xr1", 5);
        Assert.Empty(r.Opened);
        Assert.Equal("5", r.Director.Requested);
        Assert.False(r.Director.Enabled);
    }

    [Fact]
    public void DisablingStopsAndEnablingRestartsTheLastRequested()
    {
        var r = new Rig();
        r.Director.Apply("*song_5.xr1", 5);
        r.Director.SetEnabled(false);
        Assert.Null(r.Sunk[^1]);
        Assert.Null(r.Director.Playing);
        r.Director.SetEnabled(true);
        Assert.Equal(2, r.Opened.Count);
        Assert.Equal("5", r.Opened[1].Name);
        Assert.Equal("5", r.Director.Playing);
        r.Director.SetEnabled(true);
        Assert.Equal(2, r.Opened.Count);

        var r2 = new Rig();
        r2.Director.Apply("*song_5.xr1", 5);
        r2.Director.SetEnabled(false);
        r2.Director.SetEnabled(false);
        Assert.Equal(1, r2.Sunk.Count(s => s is null));
    }

    [Fact]
    public void EnablingWithNothingRequestedDoesNothing()
    {
        var r = new Rig();
        r.Director.SetEnabled(false);
        r.Director.SetEnabled(true);
        Assert.Empty(r.Opened);
        Assert.Null(r.Director.Playing);
    }

    [Fact]
    public void PlayIntroOpensSongZeroOfTheConfiguredEpisode()
    {
        var r = new Rig("d", 3);
        r.Director.PlayIntro();
        Assert.Equal(new[] { ("d", "0", 3) }, r.Opened);
        Assert.Equal("0", r.Director.Playing);
    }

    [Fact]
    public void PlayIntroRestartsAfterAnotherSong()
    {
        var r = new Rig();
        r.Director.PlayIntro();
        r.Director.Apply("*song_5.xr1", 5);
        r.Director.PlayIntro();
        Assert.Equal(3, r.Opened.Count);
        Assert.Equal("0", r.Director.Playing);
    }

    [Fact]
    public void StopDetachesButKeepsRequested()
    {
        var r = new Rig();
        r.Director.Apply("*song_5.xr1", 5);
        r.Director.Stop();
        Assert.Null(r.Sunk[^1]);
        Assert.Null(r.Director.Playing);
        Assert.Equal("5", r.Director.Requested);
    }

    [Fact]
    public void IsSongMarkerRecognisesOnlyTheThreePrefixes()
    {
        Assert.True(MusicDirector.IsSongMarker("*x"));
        Assert.True(MusicDirector.IsSongMarker("#x"));
        Assert.True(MusicDirector.IsSongMarker("&x"));
        Assert.False(MusicDirector.IsSongMarker("board_05"));
        Assert.False(MusicDirector.IsSongMarker("!"));
        Assert.False(MusicDirector.IsSongMarker(""));
        Assert.False(MusicDirector.IsSongMarker(null));
    }

    [SongFact]
    public void RealOpenerPlaysARealSong()
    {
        string dir = AssetSet.FindAssetsDir();
        IAudioSource? current = null;
        var d = new MusicDirector(s => current = s);
        d.Configure(dir, 1);
        d.Apply("*song_1.xr1", 1);
        Assert.NotNull(current);
        var buf = new short[4096];
        current!.Render(buf);
        Assert.Contains(buf, v => v != 0);
        d.Apply("*song_7.xr1", 7);
        Assert.Null(current);
    }
}

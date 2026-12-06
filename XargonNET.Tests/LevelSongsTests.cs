using Xunit;
using XargonNET.Assets;
using XargonNET.Audio;
using XargonNET.Engine;
using XargonNET.Objects;
using XargonNET.Video;

namespace XargonNET.Tests;

/// <summary>dolevelsong(): which song marker a (re)built world queues, and that the queue never overwrites a pending change.</summary>
public class LevelSongsTests
{
    private sealed class FakeSource : IAudioSource
    {
        public int Render(Span<short> stereo) { stereo.Clear(); return stereo.Length; }
    }

    private static (ShapeManager shapes, InfoTable info, VgaScreen screen, AssetSet set) Rig(int episode = 1)
    {
        var set = AssetSet.Mount(AssetSet.FindAssetsDir(), episode);
        var screen = new VgaScreen();
        set.LoadPalette(screen);
        return (new ShapeManager(set.Graphics), set.Info, screen, set);
    }

    private static ObjectManager Synth(params Obj[] objects)
    {
        var (shapes, info, screen, _) = Rig();
        var b = new Board();
        b.Objects.Add(new Obj { Kind = (byte)ObjectKind.Player, X = 100, Y = 100 });
        foreach (var o in objects) b.Objects.Add(o);
        b.Player = new PlayerState { Health = 5, Level = 1 };
        var w = new ObjectManager(b, shapes, info, screen, b.Player, 1);
        _ = new Behaviors(w);
        return w;
    }

    private static Obj Cp(int counter, string? inside) =>
        new() { Kind = (byte)ObjectKind.Checkpt, Counter = (byte)counter, X = 64, Y = 160, Inside = inside };

    private static (MusicDirector Director, List<(string Dir, string Name, int Episode)> Opened) Director()
    {
        var opened = new List<(string, string, int)>();
        var d = new MusicDirector(_ => { }, (dir, name, ep) => { opened.Add((dir, name, ep)); return new FakeSource(); });
        d.Configure("d", 1);
        return (d, opened);
    }

    [AssetFact]
    public void LevelCheckpointSongIsFound()
    {
        var w = TestWorld.Load(1, "board_01");
        Assert.Equal("*song_1.xr1", LevelSongs.MarkerFor(w, 1));
    }

    [AssetFact]
    public void MapFallsBackToCheckpointZeroMarker()
    {
        var w1 = TestWorld.Load(1, "MAP");
        Assert.Equal("#song_0.xr1", LevelSongs.MarkerFor(w1, 127));
        Assert.Equal("#song_0.xr1", LevelSongs.MarkerFor(w1, 5));
        var w2 = TestWorld.Load(2, "MAP");
        Assert.Equal("#song_0.xr2", LevelSongs.MarkerFor(w2, 127));
    }

    [AssetFact]
    public void CheckpointNameThatIsABoardNeverQueuesASong()
    {
        var w = Synth(Cp(5, "board_05"));
        Assert.Null(LevelSongs.MarkerFor(w, 5));
        LevelSongs.Queue(w, 5);
        Assert.Null(w.NewLevel);
    }

    [AssetFact]
    public void NoCheckpointAndNullInsideGiveNull()
    {
        Assert.Null(LevelSongs.MarkerFor(Synth(), 3));
        Assert.Null(LevelSongs.MarkerFor(Synth(Cp(3, null)), 3));
        Assert.Null(LevelSongs.MarkerFor(Synth(Cp(3, "")), 3));
    }

    [AssetFact]
    public void QueueDoesNotOverwriteAPendingChange()
    {
        var w = Synth(Cp(1, "*song_1.xr1"));
        w.NewLevel = "board_05";
        LevelSongs.Queue(w, 1);
        Assert.Equal("board_05", w.NewLevel);
    }

    [AssetFact]
    public void QueueSetsNewLevelWhenFree()
    {
        var w = Synth(Cp(1, "*song_1.xr1"));
        LevelSongs.Queue(w, 1);
        Assert.Equal("*song_1.xr1", w.NewLevel);
    }

    [AssetFact]
    public void QueueLeavesNewLevelNullWithoutMarker()
    {
        var w = Synth(Cp(1, "level"));
        LevelSongs.Queue(w, 1);
        Assert.Null(w.NewLevel);
    }

    private static LevelSession RealSession(PlayerState pl)
    {
        var (shapes, info, screen, set) = Rig();
        return new LevelSession(n => set.LoadBoard(n.ToUpperInvariant()), shapes, info, screen,
            new Viewport(0, 2, VgaScreen.Width, 158), pl);
    }

    [AssetFact]
    public void BoardStartKeepsThePendingBoard()
    {
        var pl = new PlayerState { Health = 5, Level = LevelSession.MapLevel };
        var session = RealSession(pl);
        var w = LaunchFlow.PrepareBoardStart(session, pl, "board_05");
        LevelSongs.Queue(w.Objects, pl.Level);
        Assert.Equal("board_05", w.Objects.NewLevel);

        Assert.True(session.TryEnterLevel("board_05", out var level));
        LevelSongs.Queue(level.Objects, pl.Level);
        Assert.Equal("*song_5.xr1", level.Objects.NewLevel);
    }

    [AssetFact]
    public void ReturnToMapQueuesTheMapSongWithTheCompletedLevelNumber()
    {
        var pl = new PlayerState { Health = 5, Level = LevelSession.MapLevel };
        var session = RealSession(pl);
        session.Load("MAP");
        pl.Level = 5;
        Assert.True(session.TryEnterLevel("board_05", out _));
        var map = session.ExitToMap();
        Assert.Equal(5, pl.Level);
        LevelSongs.Queue(map.Objects, pl.Level);
        Assert.Equal("#song_0.xr1", map.Objects.NewLevel);

        var (d, opened) = Director();
        d.Apply(map.Objects.NewLevel!, pl.Level);
        Assert.Equal(new[] { ("d", "0", 1) }, opened);
    }

    [AssetFact]
    public void DeathRespawnQueuesTheLevelSongAgain()
    {
        var pl = new PlayerState { Health = 5, Level = LevelSession.MapLevel };
        var session = RealSession(pl);
        session.Load("MAP");
        pl.Level = 5;
        Assert.True(session.TryEnterLevel("board_05", out _));
        var w = session.Die();
        LevelSongs.Queue(w.Objects, pl.Level);
        Assert.Equal("*song_5.xr1", w.Objects.NewLevel);
    }

    [Fact]
    public void LoadedGameOnTheMapDoesNotRestartTheMapSong()
    {
        var (d, opened) = Director();
        d.Apply("#song_0.xr1", LevelSession.MapLevel);
        Assert.Empty(opened);
        Assert.Equal("0", d.Requested);
    }
}

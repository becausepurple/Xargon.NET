using Xunit;
using XargonNET.Audio;
using XargonNET.Assets;
using XargonNET.Objects;
using XargonNET.Video;

namespace XargonNET.Tests;

/// <summary>msg_arrow (X_OBJ.C) and the arrow-tile spawner of msg_block (X_OBJ3.C): the arrow tiles 149/150
/// periodically fire a wobbling, accelerating arrow that hurts the hero.</summary>
public class ArrowTests
{
    /// <summary>Every distinct Snd id asserted below (Task 10 checks each exists in every episode's bank).</summary>
    public static readonly int[] UsedSoundIds = [Snd.EnemyFire];

    private static int _floorTile = -1;

    /// <summary>A tile id the real info table marks solid with no touch/update behaviour.</summary>
    private static int Floor()
    {
        if (_floorTile >= 0) return _floorTile;
        var info = AssetSet.Mount(AssetSet.FindAssetsDir(), 1).Info;
        for (int c = 1; c < 400; c++)
        {
            int f = info.Entries[c].Flags;
            if ((f & (GameFlags.PlayerThru | GameFlags.MsgTouch | GameFlags.MsgUpdate | GameFlags.MsgDraw)) == 0)
                return _floorTile = c;
        }
        throw new InvalidOperationException("no solid tile in the info table");
    }

    /// <summary>Cells (4..14, 2..8) empty with solid walls on columns 3 and 15; hero at (200,130), below the
    /// arrow rows so flying arrows never touch it.</summary>
    private static (ObjectManager w, RecordingSoundHost rec) World()
    {
        var w = TestWorld.Load(1, "BOARD_01");
        w.Pl.NumInv = 0;
        for (int y = 2; y < 9; y++)
            for (int x = 4; x < 15; x++) w.SetBoard(x, y, 0);
        for (int y = 2; y < 9; y++) { w.SetBoard(3, y, Floor()); w.SetBoard(15, y, Floor()); }
        var h = w.Obj(0); h.X = 200; h.Y = 130; h.State = 0; // st_stand: not invincible
        TestWorld.Step(w, 1); // establishes the viewport used by OnScreen
        var rec = new RecordingSoundHost();
        w.Sound = rec;
        return (w, rec);
    }

    private static int Add(ObjectManager w, int kind, int x, int y, int xd = 0, int yd = 0) => w.AddObj(kind, x, y, xd, yd);

    private static int CountArrows(ObjectManager w) => w.CountKind(ObjectKind.Arrow);

    [Fact]
    public void UpdateAcceleratesAndWobbles()
    {
        var (w, rec) = World();
        int a = Add(w, ObjectKind.Arrow, 100, 100, 4, 0);
        // ydtab = {1,0,-1,0}[counter/2] for counter = 1,2,...,7,0 gives these per-frame dy.
        int[] dy = [1, 0, 0, -1, -1, 0, 0, 1];
        int[] counters = [1, 2, 3, 4, 5, 6, 7, 0];
        int x = 100, y = 100;
        for (int k = 0; k < 8; k++)
        {
            Assert.Equal(1, w.Dispatch(a, Msg.Update, 0));
            int xd = 5 + k;
            x += xd; y += dy[k];
            var o = w.Obj(a);
            Assert.Equal(ObjectKind.Arrow, o.Kind);
            Assert.Equal(xd, o.Xd);
            Assert.Equal(x, o.X);
            Assert.Equal(y, o.Y);
            Assert.Equal(counters[k], o.Counter);
        }
        Assert.Equal(0, w.Obj(a).Yd); // the draw-frame selector is untouched
        Assert.Empty(rec.Calls);
    }

    [Fact]
    public void LeftArrowAcceleratesLeft()
    {
        var (w, _) = World();
        int a = Add(w, ObjectKind.Arrow, 200, 100, -4, 1);
        Assert.Equal(1, w.Dispatch(a, Msg.Update, 0));
        var o = w.Obj(a);
        Assert.Equal(-5, o.Xd);
        Assert.Equal(195, o.X);
        Assert.Equal(101, o.Y);
        Assert.Equal(1, o.Counter);
        Assert.Equal(1, o.Yd);
        Assert.Equal(1, w.Dispatch(a, Msg.Update, 0));
        Assert.Equal(-6, w.Obj(a).Xd);
        Assert.Equal(189, w.Obj(a).X);
        Assert.Equal(101, w.Obj(a).Y);
    }

    [Fact]
    public void BlockedArrowDies()
    {
        var (w, rec) = World();
        int a = Add(w, ObjectKind.Arrow, 228, 100, 4, 0); // the wall is at x = 240; 228+5+12 overlaps it
        Assert.Equal(1, w.Dispatch(a, Msg.Update, 0));
        Assert.Equal(ObjectKind.Killme, w.Obj(a).Kind);
        Assert.Empty(rec.Calls);
    }

    [Fact]
    public void OffscreenArrowDies()
    {
        var (w, rec) = World();
        for (int x = 24; x < 30; x++) w.SetBoard(x, 6, 0); // free space beyond the 320-pixel viewport
        int a = Add(w, ObjectKind.Arrow, 400, 100, 4, 0);
        Assert.Equal(1, w.Dispatch(a, Msg.Update, 0));
        Assert.Equal(ObjectKind.Killme, w.Obj(a).Kind);
        Assert.Equal(400, w.Obj(a).X); // killed before moving, not by a blocked move
        Assert.Empty(rec.Calls);
    }

    [Fact]
    public void TouchHeroHurtsAndKillsArrow()
    {
        var (w, _) = World();
        int a = Add(w, ObjectKind.Arrow, 205, 140, 4, 0);
        int before = w.Pl.Health;
        Assert.Equal(1, w.Dispatch(a, Msg.Touch, 0));
        Assert.Equal(before - 1, w.Pl.Health);
        Assert.Equal(ObjectKind.Killme, w.Obj(a).Kind);
        Assert.Equal(3, w.Obj(a).ZapHold);
        Assert.Equal(1, w.CountKind(ObjectKind.HitHero));
    }

    [Fact]
    public void TouchByAnotherObjectIsIgnored()
    {
        var (w, _) = World();
        int a = Add(w, ObjectKind.Arrow, 100, 100, 4, 0);
        int heart = Add(w, ObjectKind.Heart, 100, 100);
        int before = w.Pl.Health;
        Assert.Equal(0, w.Dispatch(a, Msg.Touch, heart));
        Assert.Equal(ObjectKind.Arrow, w.Obj(a).Kind);
        Assert.Equal(before, w.Pl.Health);
        Assert.Equal(0, w.CountKind(ObjectKind.HitHero));
    }

    /// <summary>The arrow kind has no msgtouch flag: the hero's side of the mutual touch loop must reach it.</summary>
    [Fact]
    public void ArrowFlyingIntoHeroHurtsHeroThroughUpdateObjects()
    {
        var (w, _) = World();
        var h = w.Obj(0); h.X = 200; h.Y = 60; h.State = 0;
        Add(w, ObjectKind.Arrow, 190, 70, 4, 0); // overlaps the hero after its first step to x=195
        int before = w.Pl.Health;
        TestWorld.Step(w, 1);
        Assert.Equal(before - 1, w.Pl.Health);
        Assert.Equal(0, CountArrows(w));
        Assert.Equal(1, w.CountKind(ObjectKind.HitHero));
    }

    private static List<(int X, int Y, int Xd, int Yd)> Fresh(ObjectManager w)
    {
        var l = new List<(int X, int Y, int Xd, int Yd)>();
        foreach (var o in w.Objects)
            if (o.Kind == ObjectKind.Arrow && o.Counter == 0 && Math.Abs(o.Xd) == 4) l.Add((o.X, o.Y, o.Xd, o.Yd));
        return l;
    }

    /// <summary>Steps <paramref name="frames"/> frames and returns every freshly spawned arrow (counter 0 and |xd| 4, so
    /// not yet updated); asserts one (2, EnemyFire) sound per spawn, frame by frame.</summary>
    private static List<(int X, int Y, int Xd, int Yd)> RunAndCollect(ObjectManager w, RecordingSoundHost rec, int frames)
    {
        var all = new List<(int X, int Y, int Xd, int Yd)>();
        for (int i = 0; i < frames; i++)
        {
            int soundsBefore = rec.Calls.Count;
            TestWorld.Step(w, 1);
            var fresh = Fresh(w);
            Assert.Equal(fresh.Count, rec.Calls.Count - soundsBefore);
            all.AddRange(fresh);
        }
        Assert.All(rec.Calls, c => Assert.Equal((2, Snd.EnemyFire), c));
        return all;
    }

    [Fact]
    public void Arrow1TileSpawnsRightFlyingArrowAndSound()
    {
        var (w, rec) = World();
        w.SetBoard(6, 3, Tiles.Arrow1);
        var spawned = RunAndCollect(w, rec, 3000);
        Assert.True(spawned.Count >= 10, $"only {spawned.Count} arrows in 3000 frames");
        Assert.All(spawned, s => Assert.Equal((6 * 16 + 12, 3 * 16 + 6, 4, 0), s));
        Assert.Equal(spawned.Count, rec.Calls.Count);
    }

    [Fact]
    public void Arrow2TileSpawnsLeftFlyingArrow()
    {
        var (w, rec) = World();
        w.SetBoard(12, 6, Tiles.Arrow2);
        var spawned = RunAndCollect(w, rec, 3000);
        Assert.True(spawned.Count >= 10, $"only {spawned.Count} arrows in 3000 frames");
        Assert.All(spawned, s => Assert.Equal((12 * 16 - 8, 6 * 16 + 6, -4, 1), s));
        Assert.Equal(spawned.Count, rec.Calls.Count);
    }

    /// <summary>The RNG is a fixed-seed System.Random (ObjectManager), so the run is deterministic. Expected
    /// counts over 200,000 frames are 2000 (1/100, sd ~44) and 2222 (1/90, sd ~47); the +-200 bands are
    /// ~4.5 sd, yet exclude the swapped odds (2222 for Arrow1, 2000 for Arrow2).</summary>
    [Fact]
    public void SpawnRateIsAboutOneInHundredAndOneInNinety()
    {
        var (w, rec) = World();
        w.SetBoard(6, 3, Tiles.Arrow1);
        w.SetBoard(12, 6, Tiles.Arrow2);
        var spawned = RunAndCollect(w, rec, 200_000);
        int right = spawned.Count(s => s.Xd == 4), left = spawned.Count(s => s.Xd == -4);
        Assert.Equal(spawned.Count, right + left);
        Assert.InRange(right, 1800, 2200);
        Assert.InRange(left, 2022, 2422);
    }

    [Fact]
    public void NoSpawnWhenTileIsOffScreen()
    {
        var (w, rec) = World();
        w.SetBoard(60, 30, Tiles.Arrow1);
        w.SetBoard(61, 30, Tiles.Arrow2);
        TestWorld.Step(w, 20_000);
        Assert.Equal(0, CountArrows(w));
        Assert.Empty(rec.Calls);
    }

    /// <summary>The real tile data must flag the arrow tiles f_msgupdate, or BlockUpdate never sees them.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void ArrowTilesCarryTheMsgUpdateFlagInRealData(int episode)
    {
        var info = AssetSet.Mount(AssetSet.FindAssetsDir(), episode).Info;
        Assert.NotEqual(0, info.Entries[Tiles.Arrow1].Flags & GameFlags.MsgUpdate);
        Assert.NotEqual(0, info.Entries[Tiles.Arrow2].Flags & GameFlags.MsgUpdate);
    }

    /// <summary>Episode 1 BOARD_07 holds two right-firing arrow tiles and one left-firing tile.</summary>
    [Fact]
    public void RealBoardWithArrowTilesFiresArrows()
    {
        var board = AssetSet.Mount(AssetSet.FindAssetsDir(), 1).LoadBoard("BOARD_07");
        (int X, int Y)? cell = null;
        for (int y = 0; y < Board.H && cell is null; y++)
            for (int x = 0; x < Board.W; x++)
                if (board.CellIndex(x, y) == Tiles.Arrow1) { cell = (x, y); break; }
        Assert.NotNull(cell);
        var (cx, cy) = cell.Value;

        var w = TestWorld.Load(1, "BOARD_07");
        var rec = new RecordingSoundHost();
        w.Sound = rec;
        var vp = new Viewport(0, 2, VgaScreen.Width, 158) { OriginX = Math.Max(0, cx * 16 - 100), OriginY = Math.Max(0, cy * 16 - 60) };
        int seen = 0;
        for (int i = 0; i < 3000; i++)
        {
            w.Gamecount++;
            w.UpdateObjects(vp);
            foreach (var o in w.Objects)
                if (o.Kind == ObjectKind.Arrow && o.Counter == 0 && o.X == cx * 16 + 12 && o.Y == cy * 16 + 6 && o.Xd == 4) seen++;
        }
        Assert.True(seen >= 10, $"only {seen} arrows fired from the real tile");
        Assert.Contains((2, Snd.EnemyFire), rec.Calls);
    }
}

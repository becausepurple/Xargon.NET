using Xunit;
using XargonNET.Audio;
using XargonNET.Objects;

namespace XargonNET.Tests;

/// <summary>msg_torpedo (X_OBJ.C): the swim-form hero's torpedoes accelerate, steer with Up/Down, die on
/// walls/off-screen and kill killable victims, with the original's exact effect objects and sounds.</summary>
public class TorpedoTests
{
    /// <summary>Every distinct Snd id asserted below (Task 10 checks each exists in every episode's bank).</summary>
    public static readonly int[] UsedSoundIds = [Snd.HitWall, Snd.FishDie, Snd.Torpedo];

    private static int _floorTile = -1;

    /// <summary>A tile id the real info table marks solid with no touch/update behaviour.</summary>
    private static int Floor()
    {
        if (_floorTile >= 0) return _floorTile;
        var info = XargonNET.Assets.AssetSet.Mount(XargonNET.Assets.AssetSet.FindAssetsDir(), 1).Info;
        for (int c = 1; c < 400; c++)
        {
            int f = info.Entries[c].Flags;
            if ((f & (GameFlags.PlayerThru | GameFlags.MsgTouch | GameFlags.MsgUpdate | GameFlags.MsgDraw)) == 0)
                return _floorTile = c;
        }
        throw new InvalidOperationException("no solid tile in the info table");
    }

    /// <summary>Cells (4..14, 2..8) empty with solid walls on columns 3 and 15.</summary>
    private static (ObjectManager w, RecordingSoundHost rec) World()
    {
        var w = TestWorld.Load(1, "BOARD_01");
        w.Pl.NumInv = 0;
        w.InputDy = 0;
        for (int y = 2; y < 9; y++)
            for (int x = 4; x < 15; x++) w.SetBoard(x, y, 0);
        for (int y = 2; y < 9; y++) { w.SetBoard(3, y, Floor()); w.SetBoard(15, y, Floor()); }
        var h = w.Obj(0); h.X = 200; h.Y = 60;
        TestWorld.Step(w, 1); // establishes the viewport used by OnScreen
        var rec = new RecordingSoundHost();
        w.Sound = rec;
        return (w, rec);
    }

    private static int Add(ObjectManager w, int kind, int x, int y, int xd = 0, int yd = 0) => w.AddObj(kind, x, y, xd, yd);

    private static List<(int X, int Y, int Xd, int Yd)> Spawned(ObjectManager w, int kind)
    {
        var l = new List<(int X, int Y, int Xd, int Yd)>();
        foreach (var o in w.Objects) if (o.Kind == kind) l.Add((o.X, o.Y, o.Xd, o.Yd));
        return l;
    }

    private static int OrdinaryKillableKind()
    {
        for (int k = 2; k < KindDefs.Count; k++)
            if ((KindDefs.Get(k).Flags & GameFlags.Killable) != 0) return k;
        throw new InvalidOperationException("no killable kind");
    }

    [Fact]
    public void UpdateAcceleratesAndMoves()
    {
        var (w, rec) = World();
        int t = Add(w, ObjectKind.Torpedo, 100, 100, 6);
        Assert.Equal(1, w.Dispatch(t, Msg.Update, 0));
        var o = w.Obj(t);
        Assert.Equal(106, o.X);
        Assert.Equal(7, o.Xd);
        Assert.Equal(ObjectKind.Torpedo, o.Kind);
        Assert.Empty(rec.Calls);
    }

    [Fact]
    public void LeftMovingTorpedoAcceleratesLeft()
    {
        var (w, _) = World();
        int t = Add(w, ObjectKind.Torpedo, 100, 100, -6);
        Assert.Equal(1, w.Dispatch(t, Msg.Update, 0));
        Assert.Equal(94, w.Obj(t).X);
        Assert.Equal(-7, w.Obj(t).Xd);
        Assert.Equal(ObjectKind.Torpedo, w.Obj(t).Kind);
    }

    [Theory]
    [InlineData(1, 102)]
    [InlineData(-1, 98)]
    [InlineData(0, 100)]
    public void SteersWithInputDy(int dy, int expectedY)
    {
        var (w, _) = World();
        w.InputDy = dy;
        int t = Add(w, ObjectKind.Torpedo, 100, 100, 6);
        w.Dispatch(t, Msg.Update, 0);
        Assert.Equal(expectedY, w.Obj(t).Y);
    }

    [Theory]
    [InlineData(6, 8)]
    [InlineData(-6, -12)]
    public void WallHitSpawnsHitWallPlaysSoundAndDies(int xd, int offset)
    {
        var (w, rec) = World();
        int t = Add(w, ObjectKind.Torpedo, xd > 0 ? 200 : 80, 100, xd);
        for (int i = 0; i < 40 && w.Obj(t).Kind == ObjectKind.Torpedo; i++) w.Dispatch(t, Msg.Update, 0);
        var o = w.Obj(t);
        Assert.Equal(ObjectKind.Killme, o.Kind);
        var hits = Spawned(w, ObjectKind.HitWall);
        Assert.Single(hits);
        Assert.Equal((o.X + offset, o.Y - 4, 0, 0), hits[0]);
        Assert.Equal([(2, Snd.HitWall)], rec.Calls);
    }

    [Fact]
    public void OffscreenTorpedoIsKilled()
    {
        var (w, rec) = World();
        int t = Add(w, ObjectKind.Torpedo, 5000, 100, 6);
        Assert.Equal(1, w.Dispatch(t, Msg.Update, 0));
        Assert.Equal(ObjectKind.Killme, w.Obj(t).Kind);
        Assert.Empty(rec.Calls);
        Assert.Empty(Spawned(w, ObjectKind.HitWall));
    }

    [Fact]
    public void TouchKillableVictimKillsBothWithEffects()
    {
        var (w, rec) = World();
        int t = Add(w, ObjectKind.Torpedo, 100, 100, 6);
        int v = Add(w, OrdinaryKillableKind(), 100, 100);
        Assert.Equal(1, w.Dispatch(t, Msg.Touch, v));
        Assert.Equal(ObjectKind.Killme, w.Obj(t).Kind);
        Assert.Equal(ObjectKind.Killme, w.Obj(v).Kind);
        Assert.Equal([(102, 100, 0, 1), (108, 102, 0, 1)], Spawned(w, ObjectKind.Flash));
        Assert.Equal([(100, 101, 0, 0), (104, 102, 0, 0), (106, 104, 0, 0)], Spawned(w, ObjectKind.Bubble));
        Assert.Equal([(4, Snd.FishDie)], rec.Calls);
    }

    [Fact]
    public void TouchNonKillableDoesNothing()
    {
        var (w, rec) = World();
        int t = Add(w, ObjectKind.Torpedo, 100, 100, 6);
        int heart = Add(w, ObjectKind.Heart, 100, 100);
        Assert.Equal(0, w.Dispatch(t, Msg.Touch, heart));
        Assert.Equal(ObjectKind.Torpedo, w.Obj(t).Kind);
        Assert.Equal(ObjectKind.Heart, w.Obj(heart).Kind);
        Assert.Empty(rec.Calls);
        Assert.Empty(Spawned(w, ObjectKind.Flash));
        Assert.Empty(Spawned(w, ObjectKind.Bubble));
    }

    [Fact]
    public void HeroSwimFireThenTorpedoesFlyAndFireReopens()
    {
        var w = TestWorld.Load(1, "BOARD_01");
        w.Pl.NumInv = 0;
        for (int y = 1; y < 14; y++)
            for (int x = 2; x < 24; x++) w.SetBoard(x, y, 0);
        var rec = new RecordingSoundHost();
        w.Sound = rec;
        var h = w.Obj(0);
        h.Kind = (byte)ObjectKind.HeroSwim;
        ObjectManager.SetObjSize(h);
        h.X = 160; h.Y = 96; h.Xd = 0; h.Yd = 0; h.State = 0; h.SubState = 0; h.StateCount = 0;
        var p = new Player(w, TestWorld.Vp);
        TestWorld.Step(w, 1); // viewport for OnScreen

        p.Update(new Controls { Fire1 = 1 });
        Assert.Equal(2, w.CountKind(ObjectKind.Torpedo));
        var first = Spawned(w, ObjectKind.Torpedo);
        Assert.Contains(first, t => t.Xd == 6);
        Assert.Contains(first, t => t.Xd == -6);

        TestWorld.Step(w, 3);
        var moved = Spawned(w, ObjectKind.Torpedo);
        Assert.Equal(2, moved.Count);
        Assert.True(moved.Max(t => t.X) > first.Max(t => t.X));
        Assert.True(moved.Min(t => t.X) < first.Min(t => t.X));

        int frames = 0;
        while (w.CountKind(ObjectKind.Torpedo) > 0 && frames++ < 200) TestWorld.Step(w, 1);
        Assert.Equal(0, w.CountKind(ObjectKind.Torpedo));

        rec.Calls.Clear();
        p.Update(new Controls { Fire1 = 1 });
        Assert.Equal(2, w.CountKind(ObjectKind.Torpedo));
        Assert.Equal([(2, Snd.Torpedo)], rec.Calls);
    }
}

using Xunit;
using XargonNET.Audio;
using XargonNET.Objects;

namespace XargonNET.Tests;

/// <summary>
/// Task 5: the original's snd_play calls in msg_player / msg_heroswim / msg_herobee (X_PLAYER.C) and
/// p_ouch / trybreakwall (X_OBJMAN.C), asserted by exact (priority, sound) and by call count so a
/// one-shot event can never degrade into once-per-frame.
/// </summary>
public class SoundWiringPlayerTests
{
    /// <summary>Every distinct Snd id asserted below (Task 10 checks each exists in every episode's bank).</summary>
    public static readonly int[] UsedSoundIds =
    [
        Snd.Jump, Snd.Land, Snd.Shoot, Snd.FireBrth, Snd.RockBounce, Snd.Error, Snd.Torpedo,
        Snd.HopperLand, Snd.Ouch, Snd.HeroDie, Snd.StalagCrash,
    ];

    private const int StStand = 0, StJumping = 2, StClimbing = 3;

    private static (ObjectManager w, Player p, RecordingSoundHost rec) Hero()
    {
        var w = TestWorld.Load(1, "BOARD_01");
        w.Pl.NumInv = 0;
        var h = w.Obj(0);
        h.State = StStand; h.StateCount = 60; h.Xd = 0; h.Yd = 0; h.Info1 = 1;
        var rec = new RecordingSoundHost();
        w.Sound = rec;
        return (w, new Player(w, TestWorld.Vp), rec);
    }

    private static (ObjectManager w, RecordingSoundHost rec) Air()
    {
        var w = TestWorld.Load(1, "BOARD_01");
        w.Pl.NumInv = 0;
        for (int y = 1; y < 14; y++)
            for (int x = 2; x < 24; x++) w.SetBoard(x, y, 0);
        var rec = new RecordingSoundHost();
        w.Sound = rec;
        return (w, rec);
    }

    private static Player Place(ObjectManager w, int kind, int x, int y)
    {
        var h = w.Obj(0);
        h.Kind = (byte)kind;
        ObjectManager.SetObjSize(h);
        h.X = x; h.Y = y; h.Xd = 0; h.Yd = 0; h.State = 0; h.SubState = 0; h.StateCount = 0;
        return new Player(w, TestWorld.Vp);
    }

    /// <summary>One frame with a physically held fire button, edge-triggered the way Controls.Poll does.</summary>
    private static void HeldFire1(Player p, Controls c)
    {
        c.Fire1 = 1; c.Fire1 ^= c.Fire1Off;
        p.Update(c);
    }

    // ---- msg_player: jump (126) and land (233) ---------------------------------------------

    [Fact]
    public void JumpPlaysJumpOnceThenLandOnceAcrossManyAirborneFrames()
    {
        var (w, p, rec) = Hero();
        p.Update(new Controls { Fire2 = 1 });
        Assert.Equal([(2, Snd.Jump)], rec.Calls);

        int airFrames = 0;
        while (w.Obj(0).State == StJumping && airFrames < 100) { p.Update(new Controls()); airFrames++; }
        Assert.True(airFrames > 5, "the jump spans many frames");
        Assert.Equal(StStand, w.Obj(0).State);
        Assert.Equal([(2, Snd.Jump), (2, Snd.Land)], rec.Calls);
    }

    [Fact]
    public void HeldJumpButtonPlaysJumpOncePerPressNotPerFrame()
    {
        var (w, p, rec) = Hero();
        var c = new Controls();
        for (int i = 0; i < 6; i++)
        {
            c.Fire2 = 1; c.Fire2 ^= c.Fire2Off; // held key, edge-triggered like Poll
            p.Update(c);
        }
        Assert.Single(rec.Calls, x => x == (2, Snd.Jump));
    }

    [Fact]
    public void WalkingWithoutJumpingIsSilent()
    {
        var (_, p, rec) = Hero();
        for (int i = 0; i < 10; i++) p.Update(new Controls { Dx1 = 1 });
        Assert.Empty(rec.Calls);
    }

    [Fact]
    public void JumpOffAVinePlaysJumpOnlyWithJumpButton()
    {
        var (w, rec) = Air();
        var p = Place(w, ObjectKind.Player, 160, 96);
        w.Obj(0).State = StClimbing; w.Obj(0).SubState = 3; w.Obj(0).Info1 = 1;
        p.Update(new Controls { Dx1 = 1 });                 // step off the vine, no jump button
        Assert.Empty(rec.Calls);

        w.Obj(0).State = StClimbing; w.Obj(0).SubState = 3; w.Obj(0).X = 160;
        p.Update(new Controls { Dx1 = 1, Fire2 = 1 });      // x_player.c:258
        Assert.Equal([(2, Snd.Jump)], rec.Calls);
    }

    // ---- msg_player: weapons (321/323/331/333/342/344) ---------------------------------------

    [Fact]
    public void LaserShotPlaysShootOncePerPressWhileFireIsHeld()
    {
        var (w, p, rec) = Hero();
        w.AddInv(Inv.Laser); w.AddInv(Inv.Laser); w.AddInv(Inv.Laser);
        var c = new Controls();
        for (int i = 0; i < 8; i++) HeldFire1(p, c);
        Assert.Equal([(2, Snd.Shoot)], rec.Calls);
        Assert.Equal(1, w.CountKind(ObjectKind.Laser));

        c.Fire1 = 0; c.Fire1Off = 0;                         // release, then press again
        p.Update(c);
        HeldFire1(p, c);
        Assert.Equal(2, rec.Calls.Count(x => x == (2, Snd.Shoot)));
    }

    [Fact]
    public void LaserAtItsOnScreenCapPlaysErrorAtPriority1()
    {
        var (w, p, rec) = Hero();
        w.AddInv(Inv.Laser);
        p.Update(new Controls { Fire1 = 1 });
        rec.Calls.Clear();
        p.Update(new Controls { Fire1 = 1 });                // one laser already in flight, cap is 1
        Assert.Equal([(1, Snd.Error)], rec.Calls);
    }

    [Fact]
    public void FiringWithNoLaserInventoryPlaysError()
    {
        var (_, p, rec) = Hero();
        p.Update(new Controls { Fire1 = 1 });
        Assert.Equal([(1, Snd.Error)], rec.Calls);
    }

    [Fact]
    public void FireballPlaysFireBrthThenErrorWhileOneIsAlive()
    {
        var (w, p, rec) = Hero();
        w.AddInv(Inv.Fire); w.AddInv(Inv.Fire);
        p.Update(new Controls { Fire1 = 1 });
        Assert.Equal([(2, Snd.FireBrth)], rec.Calls);
        p.Update(new Controls { Fire1 = 1 });
        Assert.Equal([(2, Snd.FireBrth), (1, Snd.Error)], rec.Calls);
    }

    [Fact]
    public void RockPlaysRockBounceThenErrorAtItsCap()
    {
        var (w, p, rec) = Hero();
        w.AddInv(Inv.Rock);
        p.Update(new Controls { Fire1 = 1 });
        Assert.Equal([(2, Snd.RockBounce)], rec.Calls);
        p.Update(new Controls { Fire1 = 1 });
        Assert.Equal([(2, Snd.RockBounce), (1, Snd.Error)], rec.Calls);
    }

    // ---- msg_heroswim (496/498) --------------------------------------------------------------

    [Fact]
    public void SwimTorpedoPlaysTorpedoOnceThenErrorWhileOneIsAlive()
    {
        var (w, rec) = Air();
        var p = Place(w, ObjectKind.HeroSwim, 160, 96);
        p.Update(new Controls { Fire1 = 1 });
        Assert.Equal([(2, Snd.Torpedo)], rec.Calls);        // one call for the pair of torpedoes
        Assert.Equal(2, w.CountKind(ObjectKind.Torpedo));
        p.Update(new Controls { Fire1 = 1 });
        Assert.Equal([(2, Snd.Torpedo), (1, Snd.Error)], rec.Calls);
    }

    // ---- msg_herobee (539/551) ---------------------------------------------------------------

    [Fact]
    public void BeeFlapPlaysHopperLandAtPriority1()
    {
        var (w, rec) = Air();
        var p = Place(w, ObjectKind.HeroBee, 160, 96);
        p.Update(new Controls { Fire2 = 1 });
        Assert.Equal([(1, Snd.HopperLand)], rec.Calls);
    }

    [Fact]
    public void BeeLaserPlaysShootOnceAndIsSilentWhileOneIsAlive()
    {
        var (w, rec) = Air();
        var p = Place(w, ObjectKind.HeroBee, 160, 96);
        w.Obj(0).SubState = 1;
        p.Update(new Controls { Fire1 = 1 });
        Assert.Equal([(2, Snd.Shoot)], rec.Calls);
        p.Update(new Controls { Fire1 = 1 });                // the C has no error branch here
        Assert.Equal([(2, Snd.Shoot)], rec.Calls);
    }

    // ---- p_ouch (158/168) --------------------------------------------------------------------

    [Fact]
    public void NonLethalOuchPlaysOuchAtPriority5()
    {
        var (w, _, rec) = Hero();
        w.POuch(1, 0);
        Assert.Equal([(5, Snd.Ouch)], rec.Calls);
    }

    [Fact]
    public void LethalOuchPlaysHeroDieNotOuch()
    {
        var (w, _, rec) = Hero();
        w.Pl.Health = 1;
        w.POuch(1, 0);
        Assert.Equal([(5, Snd.HeroDie)], rec.Calls);
    }

    [Fact]
    public void OuchThatDoesNoDamageIsSilent()
    {
        var (w, _, rec) = Hero();
        w.Obj(0).Kind = (byte)ObjectKind.Tiny;              // early return, x_objman.c:151
        w.POuch(1, 0);
        Assert.Empty(rec.Calls);
    }

    // ---- trybreakwall (841/848) --------------------------------------------------------------

    private static (ObjectManager w, RecordingSoundHost rec) Arena(int cell)
    {
        var w = TestWorld.Load(1, "BOARD_01");
        for (int y = 3; y < 8; y++)
            for (int x = 4; x < 11; x++) w.SetBoard(x, y, 0);
        w.SetBoard(7, 6, cell);
        var rec = new RecordingSoundHost();
        w.Sound = rec;
        return (w, rec);
    }

    [Fact]
    public void BreakingWallPlaysStalagCrashAtPriority3()
    {
        var (w, rec) = Arena(Tiles.BreakWall);
        w.AddObj(ObjectKind.Fireball, 100, 100, 4, 0);
        TestWorld.Step(w, 1);
        Assert.Equal(0, w.BoardCell(7, 6));
        Assert.Equal([(3, Snd.StalagCrash)], rec.Calls);
    }

    [Fact]
    public void BreakingSeveralWallCellsAtOnceCrashesOnlyOnce()
    {
        var (w, rec) = Arena(Tiles.BreakWall);
        w.SetBoard(7, 7, Tiles.BreakWall); // second cell in the same fireball box
        w.AddObj(ObjectKind.Fireball, 100, 100, 4, 0);
        TestWorld.Step(w, 1);
        Assert.Equal(0, w.BoardCell(7, 7));
        Assert.Equal([(3, Snd.StalagCrash)], rec.Calls);    // f++==0 guard
    }

    [Fact]
    public void OpeningAnEyePlaysStalagCrashAtPriority3()
    {
        var (w, rec) = Arena(Tiles.EyeOp);
        w.AddObj(ObjectKind.Fireball, 100, 100, 4, 0);
        TestWorld.Step(w, 1);
        Assert.Equal(Tiles.NoEye, w.BoardCell(7, 6));
        Assert.Equal([(3, Snd.StalagCrash)], rec.Calls);
    }
}

using Xunit;
using XargonNET.Audio;
using XargonNET.Objects;

namespace XargonNET.Tests;

/// <summary>
/// Task 7: the original's snd_play calls in the weapon, hazard and scenery handlers of X_OBJ.C
/// (msg_rock/laser/fireball/mine/spear/masher/spikes/stalag/boulder/ball/centexpl/spring/platform/elev/
/// turret/front/eagle) and msg_block's waterfall (X_OBJ3.C), asserted by exact (priority, sound) and by
/// call count so a one-shot event can never degrade into once-per-frame.
/// </summary>
public class SoundWiringHazardTests
{
    /// <summary>Every distinct Snd id asserted below (Task 10 checks each exists in every episode's bank).</summary>
    public static readonly int[] UsedSoundIds =
    [
        Snd.RockBounce, Snd.HopperDie, Snd.EnemyKill3, Snd.EnemyKill1, Snd.EnemyKill2, Snd.HitWall,
        Snd.Spikes, Snd.Masher, Snd.StalagCrash, Snd.BouldLand, Snd.BallBounce, Snd.HopperLand, Snd.Emeralds,
        Snd.Spring, Snd.Land, Snd.Jump, Snd.SwitchOn, Snd.SwitchOff, Snd.EnemyFire, Snd.HitEnemy4,
        Snd.GetIcon, Snd.TouchWater,
    ];


    /// <summary>Level 1 with cells (4..14, 2..8) empty, a solid floor on row 9 and a solid wall on column 15.</summary>
    private static (ObjectManager w, RecordingSoundHost rec) World()
    {
        var w = TestWorld.Load(1, "BOARD_01");
        w.Pl.NumInv = 0;
        w.InputDy = 0;
        for (int y = 2; y < 9; y++)
            for (int x = 4; x < 15; x++) w.SetBoard(x, y, 0);
        for (int x = 0; x < 40; x++) w.SetBoard(x, 9, Floor(w));
        for (int y = 2; y < 9; y++) w.SetBoard(15, y, Floor(w));
        var h = w.Obj(0); h.X = 200; h.Y = 60;
        TestWorld.Step(w, 1); // establishes the viewport used by OnScreen
        var rec = new RecordingSoundHost();
        w.Sound = rec;
        return (w, rec);
    }

    private static int _floorTile = -1;

    /// <summary>A tile id the real info table marks solid (not player-thru) with no touch/update behaviour.</summary>
    private static int Floor(ObjectManager w)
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

    private static int Add(ObjectManager w, int kind, int x, int y, int xd = 0, int yd = 0) => w.AddObj(kind, x, y, xd, yd);

    private static void Update(ObjectManager w, int n, int frames)
    {
        for (int i = 0; i < frames; i++) w.Dispatch(n, Msg.Update, 0);
    }

    /// <summary>Updates object n until the recorder has at least one call (max frames); returns frames run.</summary>
    private static int UpdateUntilSound(ObjectManager w, RecordingSoundHost rec, int n, int max = 60)
    {
        for (int i = 1; i <= max; i++)
        {
            w.Dispatch(n, Msg.Update, 0);
            if (rec.Calls.Count > 0) return i;
        }
        throw new InvalidOperationException("no sound within " + max + " frames");
    }

    /// <summary>A f_killable kind that is not bat/hopper/bee/skull (the weapon "default" case).</summary>
    private static int OrdinaryKillableKind()
    {
        for (int k = 2; k < KindDefs.Count; k++)
        {
            if (k is ObjectKind.Bat or ObjectKind.Hopper or ObjectKind.Bee or ObjectKind.Skull) continue;
            if ((KindDefs.Get(k).Flags & GameFlags.Killable) != 0) return k;
        }
        throw new InvalidOperationException("no ordinary killable kind");
    }

    // ---- msg_rock / msg_laser / msg_fireball touch: the victim-dependent kill sounds --------------

    public static TheoryData<int, int> VictimSounds() => new()
    {
        { ObjectKind.Bat, Snd.HopperDie },
        { ObjectKind.Hopper, Snd.HopperDie },
        { ObjectKind.Bee, Snd.HopperDie },
        { ObjectKind.Skull, Snd.EnemyKill3 },
        { OrdinaryKillableKind(), Snd.EnemyKill1 },
    };

    [Theory]
    [MemberData(nameof(VictimSounds))]
    public void RockHittingAKillableVictimPlaysItsKillSoundAtPriority4Once(int victimKind, int sound)
    {
        var (w, rec) = World();
        int r = Add(w, ObjectKind.Rock, 100, 100);
        int v = Add(w, victimKind, 100, 100);
        Assert.Equal(1, w.Dispatch(r, Msg.Touch, v));
        Assert.Equal([(4, sound)], rec.Calls);
    }

    [Theory]
    [MemberData(nameof(VictimSounds))]
    public void LaserHittingAKillableVictimPlaysItsKillSoundAtPriority4Once(int victimKind, int sound)
    {
        var (w, rec) = World();
        int l = Add(w, ObjectKind.Laser, 100, 100, 8);
        int v = Add(w, victimKind, 100, 100);
        Assert.Equal(1, w.Dispatch(l, Msg.Touch, v));
        Assert.Equal([(4, sound)], rec.Calls);
    }

    [Theory]
    [MemberData(nameof(VictimSounds))]
    public void FireballHittingAKillableVictimPlaysItsKillSoundAtPriority4Once(int victimKind, int sound)
    {
        var (w, rec) = World();
        int f = Add(w, ObjectKind.Fireball, 100, 100, 4);
        int v = Add(w, victimKind, 100, 100);
        Assert.Equal(1, w.Dispatch(f, Msg.Touch, v));
        Assert.Equal([(4, sound)], rec.Calls);
    }

    [Fact]
    public void FireballHittingAFireballKindPlaysEnemyKill1()
    {
        var (w, rec) = World();
        int f = Add(w, ObjectKind.Fireball, 100, 100, 4);
        int g = Add(w, ObjectKind.Grunt, 100, 100); // grunt carries f_fireball, not f_killable
        w.Dispatch(f, Msg.Touch, g);
        Assert.Equal([(4, Snd.EnemyKill1)], rec.Calls);
    }

    [Fact]
    public void WeaponsTouchingNonKillablesAreSilent()
    {
        var (w, rec) = World();
        int heart = Add(w, ObjectKind.Heart, 100, 100);
        foreach (int kind in new[] { ObjectKind.Rock, ObjectKind.Laser, ObjectKind.Fireball })
            w.Dispatch(Add(w, kind, 100, 100, 4), Msg.Touch, heart);
        Assert.Empty(rec.Calls);
    }

    [Fact]
    public void RockTouchingTheSeasonedPlayerKillsItselfSilently()
    {
        var (w, rec) = World();
        int r = Add(w, ObjectKind.Rock, 100, 100);
        w.Obj(r).SubState = 8;
        Assert.Equal(1, w.Dispatch(r, Msg.Touch, 0));
        Assert.Empty(rec.Calls);
    }

    // ---- bounces and wall hits --------------------------------------------------------------

    [Fact]
    public void RockBouncePlaysRockBounceOnceAtPriority1()
    {
        var (w, rec) = World();
        int r = Add(w, ObjectKind.Rock, 100, 100);
        UpdateUntilSound(w, rec, r);
        Assert.Equal([(1, Snd.RockBounce)], rec.Calls);
        Assert.True(w.Obj(r).Yd < 0); // bounced up
        rec.Calls.Clear();
        Update(w, r, 3); // flying upward again: no sound on frames without an impact
        Assert.Empty(rec.Calls);
    }

    [Fact]
    public void LaserHittingAWallPlaysHitWallOnceAtPriority2()
    {
        var (w, rec) = World();
        int l = Add(w, ObjectKind.Laser, 150, 100, 8);
        Update(w, l, 3); // free flight is silent
        Assert.Empty(rec.Calls);
        int frames = UpdateUntilSound(w, rec, l);
        Assert.Equal([(2, Snd.HitWall)], rec.Calls);
        Assert.Equal(ObjectKind.Killme, w.Obj(l).Kind);
        Assert.True(frames < 40);
    }

    [Fact]
    public void FireballHittingAWallPlaysHitWallOnceAtPriority2()
    {
        var (w, rec) = World();
        int f = Add(w, ObjectKind.Fireball, 150, 100, 4);
        Update(w, f, 2);
        Assert.Empty(rec.Calls);
        UpdateUntilSound(w, rec, f);
        Assert.Equal([(2, Snd.HitWall)], rec.Calls);
        Assert.Equal(ObjectKind.Killme, w.Obj(f).Kind);
    }

    [Fact]
    public void FireballBreakingAWallPlaysOnlyTheBreakSoundNotHitWall()
    {
        var (w, rec) = World();
        w.SetBoard(7, 6, 148);
        w.Dispatch(Add(w, ObjectKind.Fireball, 100, 100, 4), Msg.Update, 0);
        Assert.Equal(0, w.BoardCell(7, 6));
        Assert.Equal([(3, Snd.StalagCrash)], rec.Calls); // trybreakwall's own sound (x_objman.c), no hitwall
    }

    // ---- msg_mine ---------------------------------------------------------------------------

    [Fact]
    public void MineTouchedByThePlayerPlaysEnemyKill1()
    {
        var (w, rec) = World();
        int m = Add(w, ObjectKind.Mine, 100, 100);
        Assert.Equal(1, w.Dispatch(m, Msg.Touch, 0));
        Assert.Contains((4, Snd.EnemyKill1), rec.Calls);
        Assert.Single(rec.Calls, c => c.Sound == Snd.EnemyKill1);
        Assert.Equal((4, Snd.EnemyKill1), rec.Calls[^1]);
    }

    [Fact]
    public void MineShotByAWeaponPlaysEnemyKill1Once()
    {
        var (w, rec) = World();
        int m = Add(w, ObjectKind.Mine, 100, 100);
        int l = Add(w, ObjectKind.Laser, 100, 100, 8);
        Assert.Equal(1, w.Dispatch(m, Msg.Touch, l));
        Assert.Equal([(4, Snd.EnemyKill1)], rec.Calls);
    }

    [Fact]
    public void MineTouchedByANonWeaponIsSilent()
    {
        var (w, rec) = World();
        int m = Add(w, ObjectKind.Mine, 100, 100);
        Assert.Equal(0, w.Dispatch(m, Msg.Touch, Add(w, ObjectKind.Heart, 100, 100)));
        Assert.Empty(rec.Calls);
    }

    // ---- msg_spear / msg_masher / msg_spikes: once per cycle ---------------------------------

    [Fact]
    public void SpearPlaysSpikesOnceAtStatecount22PerCycle()
    {
        var (w, rec) = World();
        int s = Add(w, ObjectKind.Spear, 100, 100);
        Update(w, s, 22); // statecount 0..21
        Assert.Empty(rec.Calls);
        Update(w, s, 1); // statecount 22
        Assert.Equal([(1, Snd.Spikes)], rec.Calls);
        Update(w, s, 2); // 23, 24 (wraps)
        Assert.Single(rec.Calls);
        Update(w, s, 23); // the second cycle again reaches 22 exactly once
        Assert.Equal([(1, Snd.Spikes), (1, Snd.Spikes)], rec.Calls);
    }

    [Fact]
    public void MasherPlaysMasherOnceAtState22PerCycle()
    {
        var (w, rec) = World();
        int m = Add(w, ObjectKind.Masher, 100, 100);
        w.Obj(m).State = 1;
        Update(w, m, 21); // states 1..21
        Assert.Empty(rec.Calls);
        Update(w, m, 1); // state 22
        Assert.Equal([(1, Snd.Masher)], rec.Calls);
        Update(w, m, 2); // 23, 24 (reset to 1)
        Assert.Single(rec.Calls);
        Update(w, m, 22); // 1 .. 22 again
        Assert.Equal([(1, Snd.Masher), (1, Snd.Masher)], rec.Calls);
    }

    [Fact]
    public void SpikesPlaySpikesOncePerExtensionAtSubstate3()
    {
        var (w, rec) = World();
        int s = Add(w, ObjectKind.Spikes, 100, 100);
        w.Obj(s).Counter = 2; // wait two frames between cycles
        Update(w, s, 4); // wait (1) + extend substate 0,1,2
        Assert.Empty(rec.Calls);
        Update(w, s, 1); // substate 3
        Assert.Equal([(1, Snd.Spikes)], rec.Calls);
        Update(w, s, 4); // substate 4..7: fully retracted, no new sound
        Assert.Single(rec.Calls);
        Update(w, s, 9); // the next cycle reaches substate 3 once more
        Assert.Equal([(1, Snd.Spikes), (1, Snd.Spikes)], rec.Calls);
    }

    // ---- msg_stalag --------------------------------------------------------------------------

    [Fact]
    public void FallingStalagmiteCrashPlaysStalagCrashOnceAtPriority3()
    {
        var (w, rec) = World();
        int s = Add(w, ObjectKind.Stalag, 100, 100, 0, 2);
        Update(w, s, 4); // falling, not yet down
        Assert.Empty(rec.Calls);
        UpdateUntilSound(w, rec, s);
        Assert.Equal([(3, Snd.StalagCrash)], rec.Calls);
        Assert.Equal(ObjectKind.Killme, w.Obj(s).Kind);
    }

    [Fact]
    public void StalagmiteTriggerPlaysRockBounceOnlyWhenItStartsFalling()
    {
        var (w, rec) = World();
        int s = Add(w, ObjectKind.Stalag, 100, 40);
        int pad = Add(w, ObjectKind.Heart, 100, 40);
        Assert.Equal(1, w.Dispatch(s, Msg.Trigger, pad));
        Assert.Equal([(2, Snd.RockBounce)], rec.Calls);
        Assert.Equal(0, w.Dispatch(s, Msg.Trigger, Add(w, ObjectKind.Heart, 100, 40))); // already falling
        Assert.Single(rec.Calls);
    }

    [Fact]
    public void StalagmiteTriggerWithADelayIsSilent()
    {
        var (w, rec) = World();
        int s = Add(w, ObjectKind.Stalag, 100, 40, 1, 0);
        Assert.Equal(0, w.Dispatch(s, Msg.Trigger, Add(w, ObjectKind.Heart, 100, 40)));
        Assert.Empty(rec.Calls);
    }

    // ---- msg_boulder -------------------------------------------------------------------------

    [Fact]
    public void BoulderLandingPlaysBouldLandOnceAndRollingIsSilent()
    {
        var (w, rec) = World();
        int b = Add(w, ObjectKind.Boulder, 100, 90);
        w.Obj(0).X = 130; // rolls toward the hero, which is a few frames away
        Update(w, b, 30);
        Assert.Equal([(2, Snd.BouldLand)], rec.Calls);
        Assert.Equal(0, w.Obj(b).Yd);
    }

    [Fact]
    public void BoulderHitByAWeaponPlaysHitWallAtPriority2()
    {
        var (w, rec) = World();
        int b = Add(w, ObjectKind.Boulder, 100, 100);
        int l = Add(w, ObjectKind.Laser, 100, 100, 8);
        Assert.Equal(1, w.Dispatch(b, Msg.Touch, l));
        Assert.Equal([(2, Snd.HitWall)], rec.Calls);
        Assert.Equal(1, w.Obj(b).State);
    }

    [Fact]
    public void SmashedBoulderCrushesWithEnemyKill3OnceAndIsGone()
    {
        var (w, rec) = World();
        int b = Add(w, ObjectKind.Boulder, 100, 100);
        w.Obj(b).State = 3;
        Update(w, b, 1);
        Assert.Equal([(4, Snd.EnemyKill3)], rec.Calls);
        Assert.Equal(ObjectKind.Killme, w.Obj(b).Kind);
    }

    // ---- msg_ball ----------------------------------------------------------------------------

    [Fact]
    public void BallBouncePlaysBallBounceAtPriority1()
    {
        var (w, rec) = World();
        int b = Add(w, ObjectKind.Ball, 100, 100);
        UpdateUntilSound(w, rec, b);
        Assert.Equal([(1, Snd.BallBounce)], rec.Calls);
        Assert.True(w.Obj(b).Yd < 0);
    }

    [Fact]
    public void DeadBallStateOneBounceIsSilentBecauseItsVelocityIsZero()
    {
        var (w, rec) = World();
        int b = Add(w, ObjectKind.Ball, 100, 100);
        w.Obj(b).State = 1;
        Update(w, b, 40);
        Assert.Empty(rec.Calls);
    }

    [Fact]
    public void PoppingBallTouchedByThePlayerPlaysEnemyKill1()
    {
        var (w, rec) = World();
        int b = Add(w, ObjectKind.Ball, 100, 100);
        w.Obj(b).State = 1;
        Assert.Equal(1, w.Dispatch(b, Msg.Touch, 0));
        Assert.Equal((4, Snd.EnemyKill1), rec.Calls[^1]);
        Assert.Single(rec.Calls, c => c.Sound == Snd.EnemyKill1);
    }

    [Fact]
    public void OrdinaryBallTouchedByThePlayerDoesNotPlayEnemyKill1()
    {
        var (w, rec) = World();
        int b = Add(w, ObjectKind.Ball, 100, 100);
        w.Dispatch(b, Msg.Touch, 0);
        Assert.DoesNotContain(rec.Calls, c => c.Sound == Snd.EnemyKill1);
    }

    // ---- msg_centexpl / msg_spring -----------------------------------------------------------

    [Fact]
    public void CentipedeFragmentBouncePlaysHopperLandAtPriority1()
    {
        var (w, rec) = World();
        int c = Add(w, ObjectKind.CentExpl, 100, 100);
        UpdateUntilSound(w, rec, c);
        Assert.Equal([(1, Snd.HopperLand)], rec.Calls);
    }

    [Fact]
    public void CentipedeFragmentTouchedByThePlayerPlaysEmeraldsAtPriority3()
    {
        var (w, rec) = World();
        int c = Add(w, ObjectKind.CentExpl, 100, 100);
        Assert.Equal(1, w.Dispatch(c, Msg.Touch, 0));
        Assert.Equal([(3, Snd.Emeralds)], rec.Calls);
    }

    [Fact]
    public void CentipedeFragmentTouchedByAnythingElseIsSilent()
    {
        var (w, rec) = World();
        int c = Add(w, ObjectKind.CentExpl, 100, 100);
        Assert.Equal(0, w.Dispatch(c, Msg.Touch, Add(w, ObjectKind.Heart, 100, 100)));
        Assert.Empty(rec.Calls);
    }

    [Fact]
    public void SpringBouncePlaysSpringOnceAtPriority1()
    {
        var (w, rec) = World();
        int s = Add(w, ObjectKind.Spring, 100, 100);
        var pl = w.Obj(0);
        pl.X = 100; pl.Y = 100 - pl.Yl + 8; pl.Yd = 3;
        Assert.Equal(1, w.Dispatch(s, Msg.Touch, 0));
        Assert.Equal([(1, Snd.Spring)], rec.Calls);
        pl.Yd = 3; // the zaphold guard stops an immediate second bounce
        Assert.Equal(0, w.Dispatch(s, Msg.Touch, 0));
        Assert.Single(rec.Calls);
    }

    [Fact]
    public void SpringTouchedWhileRisingIsSilent()
    {
        var (w, rec) = World();
        int s = Add(w, ObjectKind.Spring, 100, 100);
        var pl = w.Obj(0);
        pl.X = 100; pl.Y = 100 - pl.Yl + 8; pl.Yd = -3;
        Assert.Equal(0, w.Dispatch(s, Msg.Touch, 0));
        Assert.Empty(rec.Calls);
    }

    // ---- msg_platform / msg_elev -------------------------------------------------------------

    [Fact]
    public void MountingAPlatformPlaysLandOnceAtPriority2()
    {
        var (w, rec) = World();
        w.Hints.Platform = false;
        int p = Add(w, ObjectKind.Platform, 100, 100);
        var pl = w.Obj(0);
        pl.X = 100; pl.Y = 100 - pl.Yl; pl.Yd = 0;
        Assert.Equal(1, w.Dispatch(p, Msg.Touch, 0));
        Assert.Equal([(2, Snd.Land)], rec.Calls);
        Assert.Equal(0, w.Dispatch(p, Msg.Touch, 0)); // already riding: no repeat while standing under the player
        Assert.Single(rec.Calls);
    }

    [Fact]
    public void PlatformTouchedByNonPlayerOrFromBelowIsSilent()
    {
        var (w, rec) = World();
        int p = Add(w, ObjectKind.Platform, 100, 100);
        Assert.Equal(0, w.Dispatch(p, Msg.Touch, Add(w, ObjectKind.Heart, 100, 100)));
        var pl = w.Obj(0);
        pl.X = 100; pl.Y = 110; pl.Yd = 0; // feet well below the platform top
        Assert.Equal(0, w.Dispatch(p, Msg.Touch, 0));
        Assert.Empty(rec.Calls);
    }

    [Fact]
    public void JumpingOffAPlatformPlaysJumpAtPriority2()
    {
        var (w, rec) = World();
        int p = Add(w, ObjectKind.Platform, 100, 100);
        w.Obj(p).State = 1; // halted: it only carries
        w.Obj(p).SubState = 7; // st_platform: the player is riding
        w.CurControls = new Controls { Fire2 = 1 };
        w.InputDy = 0;
        w.Dispatch(p, Msg.Update, 0);
        Assert.Equal([(2, Snd.Jump)], rec.Calls);
        Assert.Equal(0, w.Obj(p).SubState); // released: a second frame cannot jump again
        w.CurControls.Fire2 = 1;
        w.Dispatch(p, Msg.Update, 0);
        Assert.Single(rec.Calls);
    }

    [Fact]
    public void DroppingThroughAPlatformIsSilent()
    {
        var (w, rec) = World();
        int p = Add(w, ObjectKind.Platform, 100, 100);
        w.Obj(p).State = 1;
        w.Obj(p).SubState = 7;
        w.CurControls = new Controls { Fire2 = 1 };
        w.InputDy = 1;
        w.Dispatch(p, Msg.Update, 0);
        Assert.Empty(rec.Calls);
    }

    [Fact]
    public void ElevatorPlaysSwitchOffGoingUpAndSwitchOnGoingDownOncePerDirectionChange()
    {
        var (w, rec) = World();
        int e = Add(w, ObjectKind.Elev, 96, 96);
        w.Hints.Elev = false;
        w.InputDy = -1;
        w.Dispatch(e, Msg.Touch, 0);
        Assert.Equal([(2, Snd.SwitchOff)], rec.Calls);
        w.Dispatch(e, Msg.Touch, 0); // still pressing up: no repeat
        Assert.Single(rec.Calls);
        w.InputDy = 1;
        w.Dispatch(e, Msg.Touch, 0);
        Assert.Equal([(2, Snd.SwitchOff), (2, Snd.SwitchOn)], rec.Calls);
        w.Dispatch(e, Msg.Touch, 0);
        Assert.Equal(2, rec.Calls.Count);
    }

    [Fact]
    public void ElevatorWithNoDirectionOrANonPlayerIsSilent()
    {
        var (w, rec) = World();
        int e = Add(w, ObjectKind.Elev, 96, 96);
        w.Hints.Elev = false;
        w.InputDy = 0;
        w.Dispatch(e, Msg.Touch, 0);
        w.InputDy = 1;
        w.Dispatch(e, Msg.Touch, Add(w, ObjectKind.Heart, 96, 96));
        Assert.Empty(rec.Calls);
    }

    // ---- msg_turret --------------------------------------------------------------------------

    [Fact]
    public void TurretFiresEnemyFireOncePer37FramesNotEveryFrame()
    {
        var (w, rec) = World();
        int t = Add(w, ObjectKind.Turret, 100, 100);
        Update(w, t, 36);
        Assert.Empty(rec.Calls);
        Update(w, t, 1);
        Assert.Equal([(2, Snd.EnemyFire)], rec.Calls);
        Update(w, t, 35); // the next shot is 36 frames after this one
        Assert.Single(rec.Calls);
        Update(w, t, 1);
        Assert.Equal([(2, Snd.EnemyFire), (2, Snd.EnemyFire)], rec.Calls);
    }

    [Fact]
    public void SwitchedOffTurretNeverFires()
    {
        var (w, rec) = World();
        int t = Add(w, ObjectKind.Turret, 100, 100);
        w.Obj(t).State = 1;
        Update(w, t, 80);
        Assert.Empty(rec.Calls);
    }

    [Fact]
    public void TurretHitByAnyWeaponPlaysHitWallEvenForAFireball()
    {
        var (w, rec) = World();
        int t = Add(w, ObjectKind.Turret, 100, 100);
        Assert.Equal(1, w.Dispatch(t, Msg.Touch, Add(w, ObjectKind.Laser, 100, 100, 8)));
        Assert.Equal([(2, Snd.HitWall)], rec.Calls);
        Assert.Equal(1, w.Dispatch(t, Msg.Touch, Add(w, ObjectKind.Fireball, 100, 100, 4)));
        Assert.Equal([(2, Snd.HitWall), (2, Snd.HitWall)], rec.Calls);
    }

    // ---- msg_front: the reactor ---------------------------------------------------------------

    private static (ObjectManager w, RecordingSoundHost rec, int r) Reactor(int state, int counter, int episode = 1)
    {
        var w = TestWorld.Load(episode, "BOARD_01");
        var rec = new RecordingSoundHost();
        w.Sound = rec;
        int r = w.AddObj(ObjectKind.Front, 100, 60, 0, 0);
        var o = w.Obj(r);
        o.State = state; o.Info1 = 40; o.Counter = counter;
        return (w, rec, r);
    }

    [Theory]
    [InlineData(13, 0)]
    [InlineData(14, 0)]
    [InlineData(13, 1)]
    public void ReactorSequencePlaysEnemyKill1At0Enemykill2At58AndEnemyKill1AtTheEnd(int state, int counter)
    {
        var (w, rec, r) = Reactor(state, counter);
        Update(w, r, 1); // statecount 0
        Assert.Equal([(5, Snd.EnemyKill1)], rec.Calls);
        Update(w, r, 57); // statecount 1..57: silent
        Assert.Single(rec.Calls);
        Update(w, r, 1); // statecount 58
        Assert.Equal([(5, Snd.EnemyKill1), (4, Snd.EnemyKill2)], rec.Calls);
        Update(w, r, 1); // statecount 59: the 60th update is the ending
        Assert.Equal([(5, Snd.EnemyKill1), (4, Snd.EnemyKill2), (5, Snd.EnemyKill1)], rec.Calls);
    }

    [Fact]
    public void VolumeThreeReactorSkipsEnemyKill2()
    {
        var (w, rec, r) = Reactor(13, 2, 3);
        int t = w.AddObj(ObjectKind.Turret, 300, 60, 0, 0);
        w.Obj(t).Counter = 2;
        Update(w, r, 60);
        Assert.Equal([(5, Snd.EnemyKill1), (5, Snd.EnemyKill1)], rec.Calls);
    }

    [Fact]
    public void WeaponHittingTheReactorPlaysHitEnemy4AtPriority4EachHit()
    {
        var (w, rec, r) = Reactor(13, 0);
        w.Obj(r).Info1 = 0;
        Assert.Equal(1, w.Dispatch(r, Msg.Touch, Add(w, ObjectKind.Laser, 110, 70, 8)));
        Assert.Equal([(4, Snd.HitEnemy4)], rec.Calls);
        Assert.Equal(1, w.Dispatch(r, Msg.Touch, Add(w, ObjectKind.Laser, 110, 70, 8)));
        Assert.Equal([(4, Snd.HitEnemy4), (4, Snd.HitEnemy4)], rec.Calls);
    }

    [Fact]
    public void ReactorAlreadyDestroyedIgnoresWeaponHits()
    {
        var (w, rec, r) = Reactor(13, 0);
        Assert.Equal(0, w.Dispatch(r, Msg.Touch, Add(w, ObjectKind.Laser, 110, 70, 8)));
        Assert.Empty(rec.Calls);
    }

    // ---- msg_eagle ---------------------------------------------------------------------------

    [Fact]
    public void EagleTriggerPlaysGetIconOnceAtPriority4()
    {
        var (w, rec) = World();
        int e = Add(w, ObjectKind.Eagle, 100, 100);
        Assert.Equal(1, w.Dispatch(e, Msg.Trigger, 0));
        Assert.Equal([(4, Snd.GetIcon)], rec.Calls);
        Update(w, e, 5); // the eagle's own updates are silent
        Assert.Single(rec.Calls);
    }

    // ---- msg_effects: the lightning's thunder is commented out in the original ----------------

    [Fact]
    public void LightningSkyNeverPlaysAnySound()
    {
        var (w, rec) = World();
        int fx = Add(w, ObjectKind.Effects, 0, 0);
        w.Obj(fx).State = 1;
        Update(w, fx, 400);
        Assert.Empty(rec.Calls);
    }

    // ---- msg_block (x_obj3.c): waterfall -----------------------------------------------------

    [Fact]
    public void WaterfallContactPlaysTouchWaterAtMostOncePerTenFrames()
    {
        var (w, rec) = World();
        var h = w.Obj(0);
        h.State = 0; h.X = 160; h.Y = 60;
        int ex = (h.X + h.Xl + 15) / 16, ey = (h.Y + h.Yl + 15) / 16;
        for (int y = h.Y / 16; y < ey; y++)
            for (int x = h.X / 16; x < ex; x++) w.SetBoard(x, y, Tiles.WaterFl1);
        w.Gamecount = 100;
        w.TouchBkgnd(0);
        Assert.Equal([(2, Snd.TouchWater)], rec.Calls);
        for (int gc = 101; gc <= 110; gc++) { w.Gamecount = gc; w.TouchBkgnd(0); }
        Assert.Single(rec.Calls); // each contact refreshes lastwater, so a continuous touch stays silent
        w.Gamecount = 125; // contact resumes after a gap longer than 10 frames
        w.TouchBkgnd(0);
        Assert.Equal([(2, Snd.TouchWater), (2, Snd.TouchWater)], rec.Calls);
    }
}

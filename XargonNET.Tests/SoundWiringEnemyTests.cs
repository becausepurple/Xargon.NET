using Xunit;
using XargonNET.Audio;
using XargonNET.Objects;

namespace XargonNET.Tests;

/// <summary>
/// Task 8: the original's snd_play calls in the enemy and boss handlers of X_OBJ2.C (msg_grunt, biter,
/// centipede, alien, leech, troll, blob, lizard, xargbot, krusty, ghoul, badfish, hopper, creeper, bee,
/// spider, skull, robot, xargon), asserted by exact (priority, sound) and by call count so a one-shot
/// event (a hit, a death, a shot, the boss's death sequence) never degrades into once-per-frame.
/// </summary>
public class SoundWiringEnemyTests
{
    /// <summary>Every distinct Snd id asserted below (Task 10 checks each exists in every episode's bank).</summary>
    public static readonly int[] UsedSoundIds =
    [
        Snd.HitEnemy1, Snd.HitEnemy2, Snd.HitEnemy3, Snd.HitEnemy4,
        Snd.EnemyKill1, Snd.EnemyKill2, Snd.EnemyKill3,
        Snd.Grunt, Snd.Biter, Snd.Blob, Snd.EnemyFire, Snd.XargFire, Snd.FishDie, Snd.HopperLand,
        Snd.Bee, Snd.Spider, Snd.HitWall,
    ];

    private const int FloorY = 9 * 16;

    private static int _floorTile = -1;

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

    /// <summary>Level 1 with cells (4..14, 2..8) empty, a solid floor on row 9 and a solid wall on column 15;
    /// the hero hovers up and to the right so seekplayer points right.</summary>
    private static (ObjectManager w, RecordingSoundHost rec) World()
    {
        var w = TestWorld.Load(1, "BOARD_01");
        w.Pl.NumInv = 0;
        w.InputDy = 0;
        for (int y = 2; y < 9; y++)
            for (int x = 4; x < 15; x++) w.SetBoard(x, y, 0);
        for (int x = 0; x < 40; x++) w.SetBoard(x, 9, Floor());
        for (int y = 2; y < 9; y++) w.SetBoard(15, y, Floor());
        var h = w.Obj(0); h.X = 200; h.Y = 60;
        TestWorld.Step(w, 1);
        var rec = new RecordingSoundHost();
        w.Sound = rec;
        return (w, rec);
    }

    /// <summary>An enemy standing on the floor.</summary>
    private static int Enemy(ObjectManager w, int kind, int x = 100) =>
        w.AddObj(kind, x, FloorY - KindDefs.Get(kind).Yl, 0, 0);

    private static int Weapon(ObjectManager w, int kind = ObjectKind.Rock) => w.AddObj(kind, 100, 100, 0, 0);

    private static void Update(ObjectManager w, int n, int frames)
    {
        for (int i = 0; i < frames; i++) w.Dispatch(n, Msg.Update, 0);
    }

    private static int Count(RecordingSoundHost rec, int priority, int sound) =>
        rec.Calls.Count(c => c == (priority, sound));

    private static int Kinds(ObjectManager w, int kind)
    {
        int c = 0;
        for (int i = 0; i < w.Objects.Count; i++) if (w.Obj(i).Kind == kind) c++;
        return c;
    }

    // ---- a weapon hit that does not kill: the enemy's own hit sound, once -------------------------

    public static TheoryData<int, int> HitSounds() => new()
    {
        { ObjectKind.Grunt, Snd.HitEnemy4 },
        { ObjectKind.Alien, Snd.HitEnemy1 },
        { ObjectKind.Troll, Snd.HitEnemy4 },
        { ObjectKind.Krusty, Snd.HitEnemy3 },
        { ObjectKind.Ghoul, Snd.HitEnemy4 },
        { ObjectKind.BadFish, Snd.HitEnemy3 },
        { ObjectKind.Creeper, Snd.HitEnemy1 },
        { ObjectKind.Spider, Snd.HitEnemy1 },
        { ObjectKind.Robot, Snd.HitEnemy4 },
        { ObjectKind.Leech, Snd.HitEnemy2 },
        { ObjectKind.Centipede, Snd.HitEnemy3 },
    };

    [Theory]
    [MemberData(nameof(HitSounds))]
    public void WeaponHitPlaysTheKindsHitSoundAtPriority4Once(int kind, int sound)
    {
        var (w, rec) = World();
        int e = Enemy(w, kind);
        if (kind == ObjectKind.Centipede) w.Obj(e).Xl = 60; // long enough to survive the hit
        // msg_robot falls out of the weapon branch to `return 0`; every other kind returns 1.
        Assert.Equal(kind == ObjectKind.Robot ? 0 : 1, w.Dispatch(e, Msg.Touch, Weapon(w)));
        Assert.Equal([(4, sound)], rec.Calls);
    }

    [Fact]
    public void FireballKillsAGruntThroughTheTouchDispatcherWithOnlyEnemyKill1()
    {
        // killobj makes the grunt Killme inside the fireball's handler before the grunt's own touch can run
        // (the dispatcher skips it), so only the fireball's (4, EnemyKill1) plays: never the grunt's hit sound.
        var (w, rec) = World();
        Enemy(w, ObjectKind.Grunt);
        w.AddObj(ObjectKind.Fireball, 100, FloorY - 38, 0, 0);
        TestWorld.Step(w, 1);
        Assert.Equal([(4, Snd.EnemyKill1)], rec.Calls);
    }

    [Theory]
    [MemberData(nameof(HitSounds))]
    public void TouchingTheHeroOrANonWeaponIsSilent(int kind, int sound)
    {
        _ = sound;
        var (w, rec) = World();
        int e = Enemy(w, kind);
        w.Dispatch(e, Msg.Touch, 0);
        w.Dispatch(e, Msg.Touch, w.AddObj(ObjectKind.Heart, 100, 100, 0, 0));
        Assert.Empty(rec.Calls);
    }

    [Theory]
    [MemberData(nameof(HitSounds))]
    public void TheWeaponsOwnTouchIsSilentOnTheseEnemies(int kind, int sound)
    {
        // The rock and laser handlers play a kill sound only for f_killable victims; these enemies play
        // their own hit sound instead, so a hit can never sound twice. (A fireball is different: msg_fireball kills
        // its f_fireball victims first with snd_enemykill1, so these enemies' own touch never runs; see the
        // integrated fireball test.)
        _ = sound;
        var (w, rec) = World();
        int e = Enemy(w, kind);
        foreach (int wk in new[] { ObjectKind.Rock, ObjectKind.Laser })
            w.Dispatch(w.AddObj(wk, 100, 100, 4, 0), Msg.Touch, e);
        Assert.Empty(rec.Calls);
    }

    [Fact]
    public void XargbotGlancingHitOnStateTwoPlaysHitEnemy4ThenTheNextHitKills()
    {
        var (w, rec) = World();
        int e = Enemy(w, ObjectKind.Xargbot);
        w.Obj(e).State = 2;
        w.Dispatch(e, Msg.Touch, Weapon(w));
        Assert.Equal([(4, Snd.HitEnemy4)], rec.Calls);
        rec.Calls.Clear();
        w.Dispatch(e, Msg.Touch, Weapon(w)); // statecount is now 1: the kill branch
        Assert.Equal([(4, Snd.EnemyKill1)], rec.Calls);
        Assert.Equal(1, w.Obj(e).Info1);
        rec.Calls.Clear();
        w.Dispatch(e, Msg.Touch, Weapon(w)); // tumbling: touch is ignored
        Assert.Empty(rec.Calls);
    }

    [Fact]
    public void XargbotOrdinaryHitKillsWithEnemyKill1Once()
    {
        var (w, rec) = World();
        int e = Enemy(w, ObjectKind.Xargbot);
        w.Dispatch(e, Msg.Touch, Weapon(w));
        Assert.Equal([(4, Snd.EnemyKill1)], rec.Calls);
        Assert.Equal(1, w.Obj(e).Info1);
    }

    [Fact]
    public void CentipedeFinalHitPlaysEnemyKill3NotTheHitSound()
    {
        var (w, rec) = World();
        int e = Enemy(w, ObjectKind.Centipede);
        w.Obj(e).Xl = 40; // 40 - 8 = 32 < 37
        w.Dispatch(e, Msg.Touch, Weapon(w));
        Assert.Equal([(4, Snd.EnemyKill3)], rec.Calls);
    }

    [Fact]
    public void CentipedeShrinksWithHitSoundsThenDiesWithOneKillSound()
    {
        var (w, rec) = World();
        int e = Enemy(w, ObjectKind.Centipede);
        w.Obj(e).Xl = 60; // 60 -> 52 -> 44 -> 36
        w.Dispatch(e, Msg.Touch, Weapon(w));
        w.Dispatch(e, Msg.Touch, Weapon(w));
        Assert.Equal([(4, Snd.HitEnemy3), (4, Snd.HitEnemy3)], rec.Calls);
        w.Dispatch(e, Msg.Touch, Weapon(w));
        Assert.Equal([(4, Snd.HitEnemy3), (4, Snd.HitEnemy3), (4, Snd.EnemyKill3)], rec.Calls);
    }

    [Fact]
    public void LeechFourthHitPlaysEnemyKill2Instead()
    {
        var (w, rec) = World();
        int e = Enemy(w, ObjectKind.Leech);
        for (int i = 0; i < 3; i++) w.Dispatch(e, Msg.Touch, Weapon(w));
        Assert.Equal([(4, Snd.HitEnemy2), (4, Snd.HitEnemy2), (4, Snd.HitEnemy2)], rec.Calls);
        rec.Calls.Clear();
        w.Dispatch(e, Msg.Touch, Weapon(w));
        Assert.Equal([(4, Snd.EnemyKill2)], rec.Calls);
    }

    // ---- deaths inside the enemy's own update ----------------------------------------------------

    [Theory]
    [InlineData(ObjectKind.Grunt, 4, 10)]
    [InlineData(ObjectKind.Alien, 3, 20)]
    [InlineData(ObjectKind.Creeper, 3, 20)]
    public void DyingAnimationPlaysEnemyKill3OnceAtItsFirstTick(int kind, int deadState, int frames)
    {
        var (w, rec) = World();
        int e = Enemy(w, kind);
        w.Obj(e).State = deadState;
        w.Dispatch(e, Msg.Update, 0);
        Assert.Equal([(4, Snd.EnemyKill3)], rec.Calls);
        Update(w, e, frames + 2); // the rest of the animation and past the end: nothing more
        Assert.Equal([(4, Snd.EnemyKill3)], rec.Calls);
        Assert.Equal(ObjectKind.Killme, w.Obj(e).Kind);
    }

    [Fact]
    public void BadfishSinkingPlaysFishDieOnceAtPriority4()
    {
        var (w, rec) = World();
        int e = Enemy(w, ObjectKind.BadFish);
        w.Obj(e).State = 2;
        Update(w, e, 25);
        Assert.Equal([(4, Snd.FishDie)], rec.Calls);
        Assert.Equal(ObjectKind.Killme, w.Obj(e).Kind);
    }

    [Theory]
    [InlineData(ObjectKind.Troll, 4, Snd.EnemyKill3)]
    [InlineData(ObjectKind.Robot, 3, Snd.EnemyKill1)]
    [InlineData(ObjectKind.Spider, 2, Snd.EnemyKill2)]
    public void KillOnTheUpdateAfterTheLastHitPlaysItsKillSoundOnce(int kind, int deadState, int sound)
    {
        var (w, rec) = World();
        int e = Enemy(w, kind);
        w.Obj(e).State = deadState;
        w.Dispatch(e, Msg.Update, 0);
        Assert.Equal(1, Count(rec, 4, sound)); // (random shots/growls in the same tick are other sounds)
        Assert.Equal(ObjectKind.Killme, w.Obj(e).Kind);
    }

    [Fact]
    public void GhoulDispelledPlaysEnemyKill1()
    {
        var (w, rec) = World();
        int e = Enemy(w, ObjectKind.Ghoul);
        w.Obj(e).Info1 = 8;
        w.Dispatch(e, Msg.Update, 0);
        Assert.Equal([(4, Snd.EnemyKill1)], rec.Calls);
        Assert.Equal(ObjectKind.Killme, w.Obj(e).Kind);
    }

    [Fact]
    public void KrustyCrumblingPlaysEnemyKill2OnceThenIsGone()
    {
        var (w, rec) = World();
        int e = Enemy(w, ObjectKind.Krusty);
        w.Obj(e).State = 3;
        w.Dispatch(e, Msg.Update, 0);
        Assert.Equal([(4, Snd.EnemyKill2)], rec.Calls);
        Assert.Equal(ObjectKind.Killme, w.Obj(e).Kind);
    }

    [Fact]
    public void KrustyHitsAreAudibleAtEachHit()
    {
        var (w, rec) = World();
        int e = Enemy(w, ObjectKind.Krusty);
        for (int i = 0; i < 3; i++) w.Dispatch(e, Msg.Touch, Weapon(w));
        Assert.Equal(3, w.Obj(e).State);
        Assert.Equal([(4, Snd.HitEnemy3), (4, Snd.HitEnemy3), (4, Snd.HitEnemy3)], rec.Calls);
    }

    [Fact]
    public void CreeperThirdHitPlaysTheHitSoundNotAKillSound()
    {
        var (w, rec) = World();
        int e = Enemy(w, ObjectKind.Creeper);
        for (int i = 0; i < 3; i++) w.Dispatch(e, Msg.Touch, Weapon(w));
        Assert.Equal(3, w.Obj(e).State);
        Assert.Equal([(4, Snd.HitEnemy1), (4, Snd.HitEnemy1), (4, Snd.HitEnemy1)], rec.Calls);
    }

    // ---- events that fire at random: exactly one sound per event, never per frame ----------------

    /// <summary>Runs n's update for the given frames; every frame in which an object of
    /// <paramref name="spawnKind"/> appeared must have recorded exactly [<paramref name="expect"/>], every other
    /// frame nothing. Returns the number of events.</summary>
    private static int RunEvents(ObjectManager w, RecordingSoundHost rec, int n, int frames, int spawnKind,
        (int, int) expect, Action<int>? perFrame = null)
    {
        int events = 0;
        for (int f = 0; f < frames; f++)
        {
            perFrame?.Invoke(f);
            int before = Kinds(w, spawnKind);
            rec.Calls.Clear();
            w.Dispatch(n, Msg.Update, 0);
            int spawned = Kinds(w, spawnKind) - before;
            if (spawned == 0) Assert.Empty(rec.Calls);
            else
            {
                Assert.Equal(1, spawned);
                Assert.Equal([expect], rec.Calls);
                events++;
            }
        }
        return events;
    }

    [Theory]
    [InlineData(ObjectKind.Troll, 2, Snd.EnemyFire)]
    [InlineData(ObjectKind.Lizard, 2, Snd.EnemyFire)]
    [InlineData(ObjectKind.Robot, 2, Snd.EnemyFire)]
    [InlineData(ObjectKind.Xargbot, 2, Snd.XargFire)]
    public void EachBulletFiredPlaysOneShotSoundAtPriority2(int kind, int prio, int sound)
    {
        var (w, rec) = World();
        int e = Enemy(w, kind);
        if (kind == ObjectKind.Xargbot) w.Obj(e).Y = 60;
        // The hero shuttles so seekplayer keeps giving the flyer a horizontal heading.
        int shots = RunEvents(w, rec, e, 3000, ObjectKind.Bullet, (prio, sound),
            f => w.Obj(0).X = 120 + (f / 40 % 2) * 100);
        Assert.InRange(shots, 5, 1500);
    }

    [Fact]
    public void GhoulFiresSilently()
    {
        // msg_ghoul spawns its bullet without a snd_play.
        var (w, rec) = World();
        int e = Enemy(w, ObjectKind.Ghoul);
        w.Obj(e).Y = 120; w.Obj(0).X = 130; w.Obj(0).Y = 120; // inside the 96-pixel firing range
        Update(w, e, 200);
        Assert.True(Kinds(w, ObjectKind.Bullet) > 0);
        Assert.Empty(rec.Calls);
    }

    [Fact]
    public void GruntGrowlsAtPriority2OnlyOccasionally()
    {
        var (w, rec) = World();
        int e = Enemy(w, ObjectKind.Grunt);
        Update(w, e, 2000);
        Assert.NotEmpty(rec.Calls);
        Assert.All(rec.Calls, c => Assert.Equal((2, Snd.Grunt), c));
        Assert.InRange(rec.Calls.Count, 20, 200); // ~1 in 20 of the 1000 acting frames
    }

    [Fact]
    public void BeeBuzzesAtPriority1WithEachRetarget()
    {
        var (w, rec) = World();
        int e = w.AddObj(ObjectKind.Bee, 100, 80, 4, 0);
        Update(w, e, 2000);
        Assert.NotEmpty(rec.Calls);
        Assert.All(rec.Calls, c => Assert.Equal((1, Snd.Bee), c));
        Assert.InRange(rec.Calls.Count, 20, 100); // ~1 in 40
    }

    [Fact]
    public void SpiderGrowlsAtPriority2OnlyOccasionally()
    {
        var (w, rec) = World();
        int e = Enemy(w, ObjectKind.Spider);
        Update(w, e, 2000);
        Assert.NotEmpty(rec.Calls);
        Assert.All(rec.Calls, c => Assert.Equal((2, Snd.Spider), c));
        Assert.InRange(rec.Calls.Count, 20, 100);
    }

    [Fact]
    public void BlobPlaysItsSoundOnceAtEachLunge()
    {
        foreach (int xd in new[] { -1, 1 })
        {
            var (w, rec) = World();
            int e = Enemy(w, ObjectKind.Blob, 150);
            var p = w.Obj(e);
            p.Xd = xd;
            int lunges = 0;
            for (int f = 0; f < 4000; f++)
            {
                int before = p.State;
                rec.Calls.Clear();
                w.Dispatch(e, Msg.Update, 0);
                if (before == 0 && p.State != 0) { Assert.Equal([(2, Snd.Blob)], rec.Calls); lunges++; }
                else Assert.Empty(rec.Calls);
            }
            Assert.True(lunges >= 3, "lunges " + lunges);
        }
    }

    [Fact]
    public void BiterSnapsOncePerCycleAtPriority1()
    {
        var (w, rec) = World();
        int e = Enemy(w, ObjectKind.Biter);
        for (int f = 0; f < 37; f++)
        {
            int stateBefore = w.Obj(e).State;
            rec.Calls.Clear();
            w.Dispatch(e, Msg.Update, 0);
            if (stateBefore == 27) Assert.Equal([(1, Snd.Biter)], rec.Calls);
            else Assert.Empty(rec.Calls);
        }
        Assert.Equal(1, w.Obj(e).State); // a full cycle: 36 wraps to 0 and then increments
        rec.Calls.Clear();
        Update(w, e, 37);
        Assert.Equal([(1, Snd.Biter)], rec.Calls); // and once more in the next cycle
    }

    [Fact]
    public void HopperLandingPlaysHopperLandOnceAtPriority1()
    {
        var (w, rec) = World();
        int e = Enemy(w, ObjectKind.Hopper);
        var p = w.Obj(e);
        p.State = 1; p.Y -= 30; p.Yd = 0; p.Xd = 0;
        for (int f = 0; f < 40 && p.State == 1; f++)
        {
            Assert.Empty(rec.Calls); // airborne: silent
            w.Dispatch(e, Msg.Update, 0);
        }
        Assert.Equal(0, p.State);
        Assert.Equal([(1, Snd.HopperLand)], rec.Calls);
        Update(w, e, 10); // crouching: no sound until it jumps and lands again
        Assert.Equal([(1, Snd.HopperLand)], rec.Calls);
    }

    [Fact]
    public void SkullHittingAWallPlaysHitWallOnceAtPriority2()
    {
        var (w, rec) = World();
        int s = w.AddObj(ObjectKind.Skull, 215, 100, 8, 0);
        int frames = 0;
        while (rec.Calls.Count == 0 && frames++ < 100) w.Dispatch(s, Msg.Update, 0);
        Assert.Equal([(2, Snd.HitWall)], rec.Calls);
        Assert.Equal(ObjectKind.Killme, w.Obj(s).Kind);
    }

    [Fact]
    public void SkullFlyingFreelyIsSilent()
    {
        var (w, rec) = World();
        int s = w.AddObj(ObjectKind.Skull, 215, 100, -2, 0);
        Update(w, s, 3);
        Assert.Empty(rec.Calls);
    }

    // ---- msg_xargon ------------------------------------------------------------------------------

    private static (ObjectManager w, int b, RecordingSoundHost rec) Boss(int substate = 0)
    {
        var w = TestWorld.Load(3, "BOARD_01");
        int b = w.AddObj(ObjectKind.Xargon, 100, 40, 0, 0);
        w.Obj(b).SubState = substate;
        var rec = new RecordingSoundHost();
        w.Sound = rec;
        return (w, b, rec);
    }

    [Fact]
    public void BossSpawningASkullPlaysEnemyFireAtPriority2ExactlyOncePerSkull()
    {
        var (w, b, rec) = Boss();
        int skulls = 0;
        for (int f = 0; f < 2000; f++)
        {
            int before = Kinds(w, ObjectKind.Skull);
            rec.Calls.Clear();
            w.Dispatch(b, Msg.Update, 0);
            if (Kinds(w, ObjectKind.Skull) > before) { Assert.Equal([(2, Snd.EnemyFire)], rec.Calls); skulls++; }
            else Assert.Empty(rec.Calls);
        }
        Assert.True(skulls >= 30);
    }

    [Fact]
    public void BossWeaponHitsEachPlayHitEnemy4AtPriority4()
    {
        var (w, b, rec) = Boss();
        for (int hit = 1; hit <= 3; hit++)
        {
            w.Dispatch(b, Msg.Touch, w.AddObj(hit == 2 ? ObjectKind.Fireball : ObjectKind.Rock, 100, 40, 0, 0));
            Assert.Equal(hit, rec.Calls.Count);
            Assert.Equal((4, Snd.HitEnemy4), rec.Calls[^1]);
        }
        Assert.Equal(3, w.Obj(b).SubState);
    }

    [Fact]
    public void BossTouchingTheHeroOrADestroyedBossIsSilent()
    {
        var (w, b, rec) = Boss();
        w.Dispatch(b, Msg.Touch, 0);
        Assert.Empty(rec.Calls);
        w.Obj(b).SubState = 50;
        w.Dispatch(b, Msg.Touch, w.AddObj(ObjectKind.Rock, 100, 40, 0, 0));
        Assert.Empty(rec.Calls);
    }

    [Fact]
    public void BossDeathSequencePlaysThreeExactSoundsAtTheirFrames()
    {
        var (w, b, rec) = Boss(50);
        w.Dispatch(b, Msg.Update, 0); // StateCount 0 -> 1: the opening kill sound
        Assert.Equal([(5, Snd.EnemyKill1)], rec.Calls);
        for (int i = 0; i < 56; i++) w.Dispatch(b, Msg.Update, 0); // StateCount 1 -> 57: silent
        Assert.Equal(57, w.Obj(b).StateCount);
        Assert.Equal([(5, Snd.EnemyKill1)], rec.Calls);
        w.Dispatch(b, Msg.Update, 0); // 57 -> 58
        Assert.Equal([(5, Snd.EnemyKill1)], rec.Calls);
        w.Dispatch(b, Msg.Update, 0); // StateCount==58 at entry: the announcement sound
        Assert.Equal([(5, Snd.EnemyKill1), (4, Snd.EnemyKill2)], rec.Calls);
        Assert.Null(w.TakeEscWait());
        w.Dispatch(b, Msg.Update, 0); // 59 -> 60: the final sound and the Esc wait together
        Assert.Equal([(5, Snd.EnemyKill1), (4, Snd.EnemyKill2), (5, Snd.EnemyKill1)], rec.Calls);
        Assert.NotNull(w.TakeEscWait());
    }
}

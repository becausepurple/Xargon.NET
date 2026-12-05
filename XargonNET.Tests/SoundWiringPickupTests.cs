using Xunit;
using XargonNET.Audio;
using XargonNET.Objects;

namespace XargonNET.Tests;

/// <summary>
/// Task 6: the original's snd_play calls in the pickup, switch, door and map-trigger handlers of X_OBJ.C
/// (msg_token/heart/emerald/icons/epic/key/gems/box/bonus/switch/button/timerpad/transpad/checkpt/door/
/// bridger/addstep), asserted by exact (priority, sound) and by call count so a one-shot event can never
/// degrade into once-per-frame.
/// </summary>
public class SoundWiringPickupTests
{
    /// <summary>Every distinct Snd id asserted below (Task 10 checks each exists in every episode's bank).</summary>
    public static readonly int[] UsedSoundIds =
    [
        Snd.GetToken, Snd.GetFruit, Snd.Bonus, Snd.Bonus2, Snd.GetHeart, Snd.GetKey, Snd.Emeralds,
        Snd.GetIcon, Snd.StalagCrash, Snd.Splash, Snd.Bee, Snd.BouldLand, Snd.EnemyKill1,
        Snd.SwitchOn, Snd.SwitchOff, Snd.Gate, Snd.OpenDoor, Snd.Level, Snd.FireBrth, Snd.XargFire, Snd.Grunt,
    ];

    private static (ObjectManager w, RecordingSoundHost rec) World()
    {
        var w = TestWorld.Load(1, "BOARD_01");
        w.Pl.NumInv = 0;
        w.InputDy = 0;
        var rec = new RecordingSoundHost();
        w.Sound = rec;
        return (w, rec);
    }

    private static int Add(ObjectManager w, int kind, int state, int x = 100, int y = 100)
    {
        int n = w.AddObj(kind, x, y, 0, 0);
        w.Obj(n).State = state;
        return n;
    }

    // ---- msg_bonus: all 17 sites ------------------------------------------------------------

    [Theory]
    [InlineData(1, 0, Snd.GetToken)]   // 1085 rapid fire
    [InlineData(2, 0, Snd.GetFruit)]   // 1092 grapes
    [InlineData(3, 0, Snd.Bonus)]      // 1094 disk
    [InlineData(6, 0, Snd.GetFruit)]   // 1101 cherries
    [InlineData(7, 0, Snd.Bonus2)]     // 1103
    [InlineData(8, 0, Snd.GetFruit)]   // 1110 strawberry
    [InlineData(9, 0, Snd.GetHeart)]   // 1116 epic 1
    [InlineData(10, 1, Snd.GetHeart)]  // 1121 epic 2
    [InlineData(11, 2, Snd.GetHeart)]  // 1126 epic 3
    [InlineData(12, 3, Snd.GetKey)]    // 1132 epic 4 with all three: special bonus
    [InlineData(12, 0, Snd.GetHeart)]  // 1136 epic 4 out of order
    [InlineData(14, 0, Snd.GetFruit)]  // 1146 orange
    [InlineData(18, 0, Snd.Bonus)]     // 1148
    [InlineData(19, 0, Snd.GetKey)]    // 1150
    [InlineData(23, 0, Snd.Bonus2)]    // 1152
    [InlineData(28, 0, Snd.GetToken)]  // 1159 five fireballs
    [InlineData(4, 0, Snd.Bonus)]      // 1160 default (any other state)
    [InlineData(99, 0, Snd.Bonus)]     // 1160 default
    public void BonusTouchPlaysItsSoundAtPriority3Once(int state, int epicCount, int sound)
    {
        var (w, rec) = World();
        for (int i = 0; i < epicCount; i++) w.AddInv(Inv.Epic);
        int n = Add(w, ObjectKind.Bonus, state);
        w.Dispatch(n, Msg.Touch, 0);
        Assert.Equal([(3, sound)], rec.Calls);
    }

    [Fact]
    public void JournalBonusIsSilent()
    {
        var (w, rec) = World();
        int n = Add(w, ObjectKind.Bonus, 13);
        w.Obj(n).Counter = 5;
        w.Dispatch(n, Msg.Touch, 0);
        Assert.Empty(rec.Calls);
    }

    [Fact]
    public void BonusTouchedByANonPlayerIsSilent()
    {
        var (w, rec) = World();
        int n = Add(w, ObjectKind.Bonus, 3);
        w.Dispatch(n, Msg.Touch, 5);
        Assert.Empty(rec.Calls);
    }

    [Fact]
    public void BonusUnderThePlayerPlaysOnceNotPerFrame()
    {
        var (w, rec) = World();
        var h = w.Obj(0); h.X = 100; h.Y = 100;
        Add(w, ObjectKind.Bonus, 3, 100, 100);
        TestWorld.Step(w, 10);
        Assert.Equal([(3, Snd.Bonus)], rec.Calls);
    }

    // ---- msg_heart / msg_emerald / msg_gems / msg_icons / msg_key / msg_epic -----------------

    [Fact]
    public void HeartPlaysGetHeartEvenAtFullHealth()
    {
        var (w, rec) = World();
        w.Pl.Health = 5;
        w.Dispatch(Add(w, ObjectKind.Heart, 0), Msg.Touch, 0);
        Assert.Equal([(3, Snd.GetHeart)], rec.Calls);
    }

    [Fact]
    public void HeartTouchedByANonPlayerIsSilent()
    {
        var (w, rec) = World();
        w.Dispatch(Add(w, ObjectKind.Heart, 0), Msg.Touch, 7);
        Assert.Empty(rec.Calls);
    }

    [Fact]
    public void EmeraldPlaysEmeraldsEvenAtTheCap()
    {
        var (w, rec) = World();
        w.Pl.Emeralds = 99;
        w.Dispatch(Add(w, ObjectKind.Emerald, 0), Msg.Touch, 0);
        Assert.Equal([(3, Snd.Emeralds)], rec.Calls);
    }

    [Fact]
    public void EmeraldUnderThePlayerPlaysOnceNotPerFrame()
    {
        var (w, rec) = World();
        var h = w.Obj(0); h.X = 100; h.Y = 100;
        Add(w, ObjectKind.Emerald, 0, 100, 100);
        TestWorld.Step(w, 10);
        Assert.Equal([(3, Snd.Emeralds)], rec.Calls);
    }

    [Fact]
    public void GemsPlayEmeralds()
    {
        var (w, rec) = World();
        w.Dispatch(Add(w, ObjectKind.Gems, 0), Msg.Touch, 0);
        Assert.Equal([(3, Snd.Emeralds)], rec.Calls);
    }

    [Fact]
    public void IconsPlayGetIconAtPriority3()
    {
        var (w, rec) = World();
        foreach (int state in new[] { 0, 1, 2 })
        {
            rec.Calls.Clear();
            w.Dispatch(Add(w, ObjectKind.Icons, state), Msg.Touch, 0);
            Assert.Equal([(3, Snd.GetIcon)], rec.Calls);
        }
    }

    [Fact]
    public void KeyPlaysGetKeyOnlyWhenPickedUp()
    {
        var (w, rec) = World();
        w.Dispatch(Add(w, ObjectKind.Key, 0), Msg.Touch, 0);
        Assert.Equal([(3, Snd.GetKey)], rec.Calls);

        rec.Calls.Clear();
        w.Dispatch(Add(w, ObjectKind.Key, 0), Msg.Touch, 0); // already holds a yellow key
        Assert.Empty(rec.Calls);

        w.Dispatch(Add(w, ObjectKind.Key, 2), Msg.Touch, 0); // a different colour is taken
        Assert.Equal([(3, Snd.GetKey)], rec.Calls);
    }

    [Fact]
    public void EpicPoolballPlaysFruitThenCrashesOnTheThirteenthHit()
    {
        var (w, rec) = World();
        int n = Add(w, ObjectKind.Epic, 0);
        w.Dispatch(n, Msg.Touch, 0);
        Assert.Equal([(3, Snd.GetFruit)], rec.Calls);

        rec.Calls.Clear();
        w.Obj(n).State = 12;
        w.Dispatch(n, Msg.Touch, 0);
        Assert.Equal([(3, Snd.StalagCrash)], rec.Calls);
    }

    [Fact]
    public void EpicTouchedByANonPlayerIsSilent()
    {
        var (w, rec) = World();
        w.Dispatch(Add(w, ObjectKind.Epic, 0), Msg.Touch, 4);
        Assert.Empty(rec.Calls);
    }

    // ---- msg_token ----------------------------------------------------------------------------

    [Fact]
    public void PlainTokenPlaysGetToken()
    {
        var (w, rec) = World();
        w.Dispatch(Add(w, ObjectKind.Token, 1), Msg.Touch, 0);
        Assert.Equal([(3, Snd.GetToken)], rec.Calls);
    }

    [Theory]
    [InlineData(6, Snd.Splash)]
    [InlineData(5, Snd.Bee)]
    [InlineData(0, Snd.StalagCrash)]
    public void TransformTokenPlaysItsSoundAtPriority5OnceUntilReset(int state, int sound)
    {
        var (w, rec) = World();
        int n = Add(w, ObjectKind.Token, state);
        w.Dispatch(n, Msg.Touch, 0);
        Assert.Equal([(5, sound)], rec.Calls);

        w.Dispatch(n, Msg.Touch, 0); // inert (substate 1): no second sound
        Assert.Equal([(5, sound)], rec.Calls);
    }

    // ---- msg_box ------------------------------------------------------------------------------

    private static void WeaponTouchBox(ObjectManager w, int boxState)
    {
        int b = Add(w, ObjectKind.Box, boxState, 160, 96);
        w.Obj(b).SubState = 1;
        int f = Add(w, ObjectKind.Fireball, 0, 160, 96);
        w.Dispatch(b, Msg.Touch, f);
    }

    [Fact]
    public void BrokenBoxPlaysStalagCrash()
    {
        var (w, rec) = World();
        WeaponTouchBox(w, 11);
        Assert.Equal([(3, Snd.StalagCrash)], rec.Calls);
    }

    [Fact]
    public void FireBoxPlaysEnemyKill1ThenStalagCrash()
    {
        var (w, rec) = World();
        WeaponTouchBox(w, 12);
        Assert.Equal([(4, Snd.EnemyKill1), (3, Snd.StalagCrash)], rec.Calls);
    }

    [Fact]
    public void PlayerTouchingABoxIsSilent()
    {
        var (w, rec) = World();
        int b = Add(w, ObjectKind.Box, 11, 160, 96);
        w.Obj(b).SubState = 1;
        w.Dispatch(b, Msg.Touch, 0);
        Assert.Empty(rec.Calls);
    }

    [Fact]
    public void FallingBoxPlaysBouldLandOnceWhenItLands()
    {
        var (w, rec) = World();
        int solid = SolidTile(w);
        for (int x = 0; x < 40; x++) { w.SetBoard(x, 6, 0); w.SetBoard(x, 7, solid); }
        int b = Add(w, ObjectKind.Box, 11, 160, 96);
        w.Obj(b).SubState = 1;
        w.Obj(b).Yd = 5;
        w.Dispatch(b, Msg.Update, 0);
        Assert.Equal([(2, Snd.BouldLand)], rec.Calls);
        for (int i = 0; i < 5; i++) w.Dispatch(b, Msg.Update, 0); // at rest: no repeat
        Assert.Equal([(2, Snd.BouldLand)], rec.Calls);
    }

    private static int SolidTile(ObjectManager w)
    {
        for (int t = 1; t < 1000; t++)
            if ((w.InfoFlags(t) & GameFlags.PlayerThru) == 0) return t;
        throw new InvalidOperationException("no solid tile");
    }

    // ---- msg_switch / msg_button / msg_bridger ----------------------------------------------

    [Fact]
    public void SwitchPlaysOnWhenPushedUpAndOffWhenPushedDownOnceEach()
    {
        var (w, rec) = World();
        int s = Add(w, ObjectKind.Switch, 1);
        w.Obj(s).Counter = 90;
        w.InputDy = -1;
        w.Dispatch(s, Msg.Touch, 0);
        Assert.Equal([(2, Snd.SwitchOn)], rec.Calls);

        w.Dispatch(s, Msg.Touch, 0); // already on: holding up does not replay
        Assert.Equal([(2, Snd.SwitchOn)], rec.Calls);

        w.InputDy = 1;
        w.Dispatch(s, Msg.Touch, 0);
        Assert.Equal([(2, Snd.SwitchOn), (2, Snd.SwitchOff)], rec.Calls);
    }

    [Fact]
    public void SwitchWithNoDirectionPressedIsSilent()
    {
        var (w, rec) = World();
        int s = Add(w, ObjectKind.Switch, 1);
        w.Dispatch(s, Msg.Touch, 0);
        Assert.Empty(rec.Calls);
    }

    [Fact]
    public void ButtonPlaysOffThenOnAndNotWhileHeld()
    {
        var (w, rec) = World();
        var h = w.Obj(0); h.X = 100; h.Y = 100;
        int b = Add(w, ObjectKind.Button, 0, 100, 100);
        w.Obj(b).Counter = 90;
        w.Dispatch(b, Msg.Touch, 0);                       // state 0 -> 1
        Assert.Equal([(2, Snd.SwitchOff)], rec.Calls);
        w.Dispatch(b, Msg.Touch, 0);                       // zaphold cooldown: no replay
        Assert.Equal([(2, Snd.SwitchOff)], rec.Calls);

        w.Obj(b).ZapHold = 0;
        w.Dispatch(b, Msg.Touch, 0);                       // cooldown over, state 1 -> 0
        Assert.Equal([(2, Snd.SwitchOff), (2, Snd.SwitchOn)], rec.Calls);
    }

    private static int Bridger(ObjectManager w, int state)
    {
        for (int x = 8; x < 20; x++) w.SetBoard(x, 6, 0);
        int n = Add(w, ObjectKind.Bridger, state, 160, 96);
        w.Obj(n).Xd = 1; w.Obj(n).Yd = 0;
        return n;
    }

    [Fact]
    public void BridgerTrigOnAndOffPlayOnlyForState1()
    {
        var (w, rec) = World();
        int n = Bridger(w, 1);
        w.Dispatch(n, Msg.TrigOn, 0);
        Assert.Equal([(2, Snd.SwitchOn)], rec.Calls);
        w.Dispatch(n, Msg.TrigOff, 0);
        Assert.Equal([(2, Snd.SwitchOn), (2, Snd.SwitchOff)], rec.Calls);

        var (w2, rec2) = World();
        int q = Bridger(w2, 0);
        w2.Dispatch(q, Msg.TrigOn, 0);
        w2.Dispatch(q, Msg.TrigOff, 0);
        w2.Dispatch(q, Msg.Trigger, 0);
        Assert.Empty(rec2.Calls);
    }

    [Fact]
    public void BridgerTriggerExtendsWithSwitchOn()
    {
        var (w, rec) = World();
        int n = Bridger(w, 1);
        w.Dispatch(n, Msg.Trigger, 0);
        Assert.Equal([(2, Snd.SwitchOn)], rec.Calls);
    }

    [Fact]
    public void BridgerTriggerRetractPlaysSwitchOffThenSwitchOnPerTheC()
    {
        var (w, rec) = World();
        int n = Bridger(w, 1);
        w.SetBoard(10, 6, Tiles.Bridge);
        w.Dispatch(n, Msg.Trigger, 0);
        // The C's braced block after `else newcell=dircell;` is unconditional, so both play.
        Assert.Equal([(2, Snd.SwitchOff), (2, Snd.SwitchOn)], rec.Calls);
        Assert.NotEqual(Tiles.Bridge, w.BoardCell(10, 6)); // and it did retract
    }

    // ---- msg_door / msg_addstep -------------------------------------------------------------

    [Fact]
    public void KeyDoorPlaysOpenDoorOnceNotWhileOpening()
    {
        var (w, rec) = World();
        int d = Add(w, ObjectKind.Door, 0);
        w.AddInv(Inv.Key(0));
        w.Dispatch(d, Msg.Trigger, 0);
        Assert.Equal([(4, Snd.OpenDoor)], rec.Calls);

        w.Dispatch(d, Msg.Trigger, 0); // already opening
        TestWorld.Step(w, 20);
        Assert.Equal([(4, Snd.OpenDoor)], rec.Calls);
    }

    [Fact]
    public void LockedDoorIsSilent()
    {
        var (w, rec) = World();
        w.Dispatch(Add(w, ObjectKind.Door, 0), Msg.Trigger, 0);
        Assert.Empty(rec.Calls);
    }

    [Fact]
    public void MapGateDoorPlaysGateOnlyWithTheMapKey()
    {
        var (w, rec) = World();
        int d = Add(w, ObjectKind.Door, 0);
        w.SetBoard(100 / 16, 100 / 16, Tiles.MpGate);
        w.Dispatch(d, Msg.Trigger, 0);
        Assert.Empty(rec.Calls);

        w.AddInv(Inv.MapKey);
        w.Dispatch(d, Msg.Trigger, 0);
        Assert.Equal([(3, Snd.Gate)], rec.Calls);
    }

    [Fact]
    public void AddstepPlaysSwitchOnAtPriority4WhenTriggered()
    {
        var (w, rec) = World();
        int a = Add(w, ObjectKind.AddStep, 0);
        w.Obj(a).Xd = 3;
        w.Dispatch(a, Msg.Trigger, 0);
        Assert.Equal([(4, Snd.SwitchOn)], rec.Calls);
        TestWorld.Step(w, 10); // building the step on the following update is silent
        Assert.Equal([(4, Snd.SwitchOn)], rec.Calls);
    }

    // ---- msg_checkpt / msg_transpad ---------------------------------------------------------

    private static int Checkpoint(ObjectManager w, int state, int counter)
    {
        int c = Add(w, ObjectKind.Checkpt, state);
        w.Obj(c).Counter = counter; w.Obj(c).Inside = "board_01";
        return c;
    }

    [Fact]
    public void CheckpointEntryPlaysLevelOnceThenIsSilentOnceTheLevelMatches()
    {
        var (w, rec) = World();
        int c = Checkpoint(w, 0, 99);
        w.Dispatch(c, Msg.Touch, 0);
        Assert.Equal([(5, Snd.Level)], rec.Calls);
        w.Dispatch(c, Msg.Touch, 0); // pl.level is now 99
        Assert.Equal([(5, Snd.Level)], rec.Calls);
    }

    [Fact]
    public void CheckpointToTheCurrentLevelNotThePlayerOrEndOfGameIsSilent()
    {
        var (w, rec) = World();
        w.Dispatch(Checkpoint(w, 0, w.Pl.Level), Msg.Touch, 0); // already on that level
        w.Dispatch(Checkpoint(w, 0, 98), Msg.Touch, 5);         // not the player
        w.Dispatch(Checkpoint(w, 4, 97), Msg.Touch, 0);         // end of game
        Assert.Empty(rec.Calls);
    }

    [Fact]
    public void BlockedCheckpointIsSilent()
    {
        var (w, rec) = World();
        int c = Checkpoint(w, 2, 99);
        Add(w, ObjectKind.Token, 1, 200, 200); // gate key still on the level
        w.Dispatch(c, Msg.Touch, 0);
        Assert.Empty(rec.Calls);
    }

    [Fact]
    public void TranspadPlaysSwitchOnOnlyWhenEnteredAndNotWhileCoolingDown()
    {
        var (w, rec) = World();
        int t = Add(w, ObjectKind.TransPad, 0);
        w.InputDy = 0;
        w.Dispatch(t, Msg.Touch, 0);
        Assert.Empty(rec.Calls); // standing on it without pressing up

        w.InputDy = -1;
        w.Dispatch(t, Msg.Touch, 0);
        Assert.Equal([(2, Snd.SwitchOn)], rec.Calls);
        w.Dispatch(t, Msg.Touch, 0); // zaphold cooldown
        Assert.Equal([(2, Snd.SwitchOn)], rec.Calls);
    }

    [Fact]
    public void AutoTranspadPlaysOnceWithoutUp()
    {
        var (w, rec) = World();
        int t = Add(w, ObjectKind.TransPad, 0);
        w.Obj(t).Xd = 1;
        w.Dispatch(t, Msg.Touch, 0);
        Assert.Equal([(2, Snd.SwitchOn)], rec.Calls);
    }

    [Fact]
    public void OneWayTranspadIsSilent()
    {
        var (w, rec) = World();
        int t = Add(w, ObjectKind.TransPad, 0);
        w.Obj(t).Counter = -1;
        w.InputDy = -1;
        w.Dispatch(t, Msg.Touch, 0);
        Assert.Empty(rec.Calls);
    }

    // ---- msg_timerpad (5 sites) -------------------------------------------------------------

    [Fact]
    public void TimerpadDownwardFireBreathPlaysFireBrthOncePerBreath()
    {
        var (w, rec) = World();
        int t = Add(w, ObjectKind.TimerPad, 0);
        w.Obj(t).Yd = 1; w.Obj(t).Info1 = 1; w.Obj(t).StateCount = 7;
        w.Dispatch(t, Msg.Update, 0); // 7 -> 6
        w.Dispatch(t, Msg.Update, 0); // 6 -> 5
        Assert.Empty(rec.Calls);
        w.Dispatch(t, Msg.Update, 0); // statecount==5: breathe
        Assert.Equal([(2, Snd.FireBrth)], rec.Calls);
        Assert.Equal(1, w.CountKind(ObjectKind.Fire));
        for (int i = 0; i < 4; i++) w.Dispatch(t, Msg.Update, 0); // 4,3,2,1: no more
        Assert.Equal([(2, Snd.FireBrth)], rec.Calls);
    }

    [Fact]
    public void TimerpadUpwardBurstPlaysFireBrthOncePerFireball()
    {
        var (w, rec) = World();
        int t = Add(w, ObjectKind.TimerPad, 0);
        w.Obj(t).Yd = 2; w.Obj(t).Info1 = 2;
        w.Dispatch(t, Msg.Update, 0);
        Assert.Equal([(2, Snd.FireBrth)], rec.Calls);
        for (int i = 0; i < 100; i++) w.Dispatch(t, Msg.Update, 0);
        Assert.Equal(w.CountKind(ObjectKind.Fire), rec.Calls.Count); // one sound per fire spawned, never extra
        Assert.All(rec.Calls, c => Assert.Equal((2, Snd.FireBrth), c));
    }

    [Fact]
    public void TimerpadXargbotSpawnerPlaysXargFireOnlyWhenItSpawns()
    {
        var (w, rec) = World();
        int t = Add(w, ObjectKind.TimerPad, 0);
        w.Obj(t).Yd = 3; w.Obj(t).Counter = 1; // random(1)==0: spawns on every update
        w.Obj(0).State = 0;
        w.Dispatch(t, Msg.Update, 0);
        Assert.Equal([(3, Snd.XargFire)], rec.Calls);
        Assert.Equal(1, w.CountKind(ObjectKind.Xargbot));

        var (w2, rec2) = World();
        int q = Add(w2, ObjectKind.TimerPad, 0);
        w2.Obj(q).Yd = 3; w2.Obj(q).Counter = 1;
        w2.Obj(0).State = 1; // st_still: nothing spawns
        for (int i = 0; i < 5; i++) w2.Dispatch(q, Msg.Update, 0);
        Assert.Empty(rec2.Calls);
    }

    [Fact]
    public void TimerpadBonusSpawnerPlaysBonus2OnceThenIsGone()
    {
        var (w, rec) = World();
        int t = Add(w, ObjectKind.TimerPad, 3);
        w.Obj(t).Yd = 4;
        for (int i = 0; i < 20000 && w.Obj(t).Kind != ObjectKind.Killme; i++) w.Dispatch(t, Msg.Update, 0);
        Assert.Equal(ObjectKind.Killme, (int)w.Obj(t).Kind);
        Assert.Equal([(3, Snd.Bonus2)], rec.Calls);
        for (int i = 0; i < 50; i++) w.Dispatch(t, Msg.Update, 0);
        Assert.Equal([(3, Snd.Bonus2)], rec.Calls);
    }

    [Fact]
    public void TimerpadCreeperSpawnerPlaysGruntOnlyWhenItSpawns()
    {
        var (w, rec) = World();
        int t = Add(w, ObjectKind.TimerPad, 0);
        w.Obj(t).Yd = 5; w.Obj(t).Counter = 1;
        w.Obj(0).State = 0;
        w.Dispatch(t, Msg.Update, 0);
        Assert.Equal([(3, Snd.Grunt)], rec.Calls);
        Assert.Equal(1, w.CountKind(ObjectKind.Creeper));

        var (w2, rec2) = World();
        int q = Add(w2, ObjectKind.TimerPad, 0);
        w2.Obj(q).Yd = 5; w2.Obj(q).Counter = 1;
        w2.Obj(0).State = 1;
        for (int i = 0; i < 5; i++) w2.Dispatch(q, Msg.Update, 0);
        Assert.Empty(rec2.Calls);
    }
}

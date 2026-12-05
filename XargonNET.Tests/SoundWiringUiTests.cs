using Xunit;
using XargonNET.Assets;
using XargonNET.Audio;
using XargonNET.Engine;
using XargonNET.Objects;
using XargonNET.Ui;
using XargonNET.Video;

namespace XargonNET.Tests;

/// <summary>
/// Task 9: the original's menu and interface snd_play calls in xargon.c (drawstats, loadsavewin, dotextmsg,
/// dialogmsg, domenu, mainmenu, buymenu, inv_win, gamemenu, play), asserted by exact (priority, sound) and by call
/// count. The decisions live in SDL-free code (<see cref="InterfaceSounds"/>, <see cref="SlotCursor"/>, the popup and
/// inventory hosts, <see cref="ObjectManager.UpdateFruitHeart"/>); the SDL loops only call them.
/// </summary>
public class SoundWiringUiTests
{
    /// <summary>Every distinct Snd id asserted below (Task 10 checks each exists in every episode's bank).</summary>
    public static readonly int[] UsedSoundIds = [Snd.Menu, Snd.Jump, Snd.Masher, Snd.GetHeart];

    private static readonly (int, int) Menu5 = (5, Snd.Menu), Jump4 = (4, Snd.Jump), Masher4 = (4, Snd.Masher);

    private static (PopupWindows pw, RecordingSoundHost rec, AssetSet set) Popups(bool latched = true)
    {
        var set = AssetSet.Mount(AssetSet.FindAssetsDir(), 3);
        var screen = new VgaScreen();
        set.LoadPalette(screen);
        var shapes = new ShapeManager(set.Graphics);
        var text = new TextRenderer(shapes);
        var rec = new RecordingSoundHost();
        var pw = new PopupWindows(screen, () => shapes, () => text, () => set.Text,
            null, null, null, null, null, () => latched, rec);
        return (pw, rec, set);
    }

    // ---- dotextmsg 536 / dialogmsg 637: (5, Menu) once, before text_get, so also for an absent message ----------------

    [Fact]
    public void TextMessagePlaysMenuOnce()
    {
        var (pw, rec, set) = Popups();
        int n = Enumerable.Range(0, 200).First(i => set.Text.Get(i) is not null);
        pw.TextMessage(n, PopupStyle.Plain);
        Assert.Equal([Menu5], rec.Calls);
    }

    [Fact]
    public void TextMessageAbsentStillPlaysMenu()
    {
        var (pw, rec, set) = Popups(latched: false);
        int n = Enumerable.Range(0, 200).First(i => set.Text.Get(i) is null);
        pw.TextMessage(n, PopupStyle.Plain);
        Assert.Equal([Menu5], rec.Calls);
    }

    [Fact]
    public void DialogMessagePlaysMenuOnce()
    {
        var (pw, rec, set) = Popups();
        int n = Enumerable.Range(0, 200).First(i => set.Text.Get(i) is not null);
        pw.DialogMessage(n, eagle: false);
        Assert.Equal([Menu5], rec.Calls);
    }

    [Fact]
    public void DialogMessageAbsentStillPlaysMenu()
    {
        var (pw, rec, set) = Popups(latched: false);
        int n = Enumerable.Range(0, 200).First(i => set.Text.Get(i) is null);
        pw.DialogMessage(n, eagle: true);
        Assert.Equal([Menu5], rec.Calls);
    }

    [Fact]
    public void NoticeIsSilent() // a port addition with no counterpart in the C
    {
        var (pw, rec, _) = Popups();
        pw.Notice("x");
        Assert.Empty(rec.Calls);
    }

    // ---- inv_win 1009 -----------------------------------------------------------------------------------------------

    [Fact]
    public void InventoryWindowPlaysMenuOnce()
    {
        var (pw, rec, set) = Popups();
        var screen = new VgaScreen();
        var shapes = new ShapeManager(set.Graphics);
        var text = new TextRenderer(shapes);
        var inv = new InventoryWindow(screen, () => shapes, () => text, null, pw, rec);
        inv.Show(new InventoryCounts(0, 0, 0, 0, 0, 0, 0));
        Assert.Equal([Menu5], rec.Calls);
    }

    // ---- domenu 839 / loadsavewin 404: (4, Jump) only when the moved cursor is still inside the list ----------------

    [Theory]
    [InlineData(0, +1, 9, 1, true)]
    [InlineData(4, -1, 9, 3, true)]
    [InlineData(7, +1, 9, 8, true)]    // onto the last item is in range
    [InlineData(0, -1, 9, 0, false)]   // off the top: clamped, silent
    [InlineData(8, +1, 9, 8, false)]   // off the bottom: clamped, silent
    public void MenuMovePlaysJumpOnlyInRange(int cur, int delta, int num, int expected, bool sound)
    {
        var rec = new RecordingSoundHost();
        Assert.Equal(expected, InterfaceSounds.MenuMoved(rec, cur, delta, num));
        Assert.Equal(sound ? new[] { Jump4 } : [], rec.Calls);
    }

    [Fact]
    public void SlotCursorPlaysJumpPerMoveInRangeOnly()
    {
        var rec = new RecordingSoundHost();
        var c = new SlotCursor(rec);
        Assert.True(c.Move(-1, 0, false));        // slot 0, up: clamped, silent
        Assert.Empty(rec.Calls);
        for (int i = 0; i < SaveGames.Slots - 1; i++) c.Move(+1, 10 + i * 5, false);
        Assert.Equal(SaveGames.Slots - 1, c.Cur);
        Assert.Equal(Enumerable.Repeat(Jump4, SaveGames.Slots - 1), rec.Calls); // 0 -> 6 is six moves
        c.Move(+1, 100, false);                    // past the last slot: silent
        Assert.Equal(SaveGames.Slots - 1, rec.Calls.Count);
    }

    [Fact]
    public void SlotCursorThrottledRepeatIsSilent()
    {
        var rec = new RecordingSoundHost();
        var c = new SlotCursor(rec);
        c.Move(+1, 10, false);
        Assert.False(c.Move(+1, 11, true)); // repeat inside the window: not processed, so no sound
        Assert.Equal([Jump4], rec.Calls);
    }

    // ---- domenu 860 / loadsavewin 408-409: (4, Masher) on every choice -----------------------------------------------

    [Fact]
    public void MenuChosenPlaysMasher()
    {
        var rec = new RecordingSoundHost();
        InterfaceSounds.MenuChosen(rec);
        Assert.Equal([Masher4], rec.Calls);
    }

    [Fact]
    public void SlotWindowClosedPlaysMasherForEscAndChoice()
    {
        var rec = new RecordingSoundHost();
        InterfaceSounds.SlotWindowClosed(rec);
        Assert.Equal([Masher4], rec.Calls);
    }

    // ---- mainmenu 868 / buymenu 926 / gamemenu 1066: entry (5, Menu) ------------------------------------------------

    [Fact]
    public void MenuEntrySoundsArePriorityFiveMenu()
    {
        var rec = new RecordingSoundHost();
        InterfaceSounds.MainMenuEntered(rec);
        InterfaceSounds.BuyMenuOpened(rec);
        InterfaceSounds.GameMenuOpened(rec);
        Assert.Equal([Menu5, Menu5, Menu5], rec.Calls);
    }

    // ---- mainmenu 887/897/904/912: Menu after the sub-screen returns ------------------------------------------------

    [Theory]
    [InlineData('P', true, true)]    // 887 after play(0)
    [InlineData('L', true, true)]    // 897 only when loadgame() succeeded
    [InlineData('L', false, false)]
    [InlineData('S', true, true)]    // 904 after pageview(0)
    [InlineData('C', true, true)]    // 912 after pageview(20)
    [InlineData('I', true, false)]   // dotextmsg plays its own sound
    [InlineData('H', true, false)]
    [InlineData('E', true, false)]
    public void MainMenuReturnSounds(char key, bool completed, bool sound)
    {
        var rec = new RecordingSoundHost();
        InterfaceSounds.AfterMainMenuChoice(rec, key, completed);
        Assert.Equal(sound ? new[] { Menu5 } : [], rec.Calls);
    }

    // ---- play 1208 / 1215: the S and L hotkeys play Masher; S only when the save is allowed (on the map) ----------

    [Theory]
    [InlineData(HotkeyAction.Save, true, true)]
    [InlineData(HotkeyAction.Save, false, false)] // dotextmsg(4) instead; it plays its own Menu
    [InlineData(HotkeyAction.Load, true, true)]
    [InlineData(HotkeyAction.Load, false, true)]  // 1215 is unconditional
    [InlineData(HotkeyAction.Buy, true, false)]
    [InlineData(HotkeyAction.Inventory, true, false)]
    [InlineData(HotkeyAction.OpenGameMenu, true, false)]
    [InlineData(HotkeyAction.Help, true, false)]
    public void HotkeySounds(HotkeyAction action, bool onMap, bool sound)
    {
        var rec = new RecordingSoundHost();
        InterfaceSounds.Hotkey(rec, action, onMap);
        Assert.Equal(sound ? new[] { Masher4 } : [], rec.Calls);
    }

    // ---- drawstats 199: the 16th fruit grants a heart with (3, GetHeart), once ---------------------------------------

    private static (ObjectManager w, RecordingSoundHost rec) World(int health, int fruit)
    {
        var w = TestWorld.Load(1, "BOARD_01");
        w.Pl.Health = health; w.Pl.Fruit = fruit;
        var rec = new RecordingSoundHost();
        w.Sound = rec;
        return (w, rec);
    }

    [Fact]
    public void FruitHeartPlaysGetHeartOnce()
    {
        var (w, rec) = World(3, 16);
        w.UpdateFruitHeart();
        w.UpdateFruitHeart(); // the counter reset: a repeated refresh adds nothing
        Assert.Equal([(3, Snd.GetHeart)], rec.Calls);
        Assert.Equal(4, w.Pl.Health);
    }

    [Theory]
    [InlineData(5, 16)] // full health: no heart, no sound
    [InlineData(3, 15)] // fewer than 16 fruit
    public void NoFruitHeartNoSound(int health, int fruit)
    {
        var (w, rec) = World(health, fruit);
        w.UpdateFruitHeart();
        Assert.Empty(rec.Calls);
    }

    // ---- forwarding host: UI built once must follow the per-episode engine swap -------------------------------------

    [Fact]
    public void ForwardingHostFollowsTheCurrentTarget()
    {
        var a = new RecordingSoundHost();
        var b = new RecordingSoundHost();
        ISoundHost current = a;
        var fwd = new ForwardingSoundHost(() => current);
        fwd.Play(5, Snd.Menu);
        current = b;
        fwd.Play(4, Snd.Jump);
        Assert.Equal([Menu5], a.Calls);
        Assert.Equal([Jump4], b.Calls);
    }
}

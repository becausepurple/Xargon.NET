using XargonNET.Audio;
using XargonNET.Objects;
using XargonNET.Ui;

namespace XargonNET.Engine;

/// <summary>
/// The menu/interface <c>snd_play</c> decisions of xargon.c, SDL-free so they can be unit-tested; the SDL loops in
/// <c>GameApp</c> and the modal windows only call these at the original's event points.
/// </summary>
public static class InterfaceSounds
{
    /// <summary>mainmenu:868 - the main menu is entered (once per mainmenu() call).</summary>
    public static void MainMenuEntered(ISoundHost host) => host.Play(5, Snd.Menu);

    /// <summary>gamemenu:1066 - the game menu opens (once, before its loop).</summary>
    public static void GameMenuOpened(ISoundHost host) => host.Play(5, Snd.Menu);

    /// <summary>buymenu:926 - the buy menu opens (once, before its purchase loop, not on each reopen).</summary>
    public static void BuyMenuOpened(ISoundHost host) => host.Play(5, Snd.Menu);

    /// <summary>dotextmsg:536, dialogmsg:637, inv_win:1009 - a popup/window opens.</summary>
    public static void PopupOpened(ISoundHost host) => host.Play(5, Snd.Menu);

    /// <summary>domenu:860 - a menu item was chosen (any key that ends the domenu loop).</summary>
    public static void MenuChosen(ISoundHost host) => host.Play(4, Snd.Masher);

    /// <summary>loadsavewin:408-409 - the slot window ends, by Esc or by choosing a slot.</summary>
    public static void SlotWindowClosed(ISoundHost host) => host.Play(4, Snd.Masher);

    /// <summary>
    /// domenu:839 and loadsavewin:404: <c>cur += delta; if (cur>=0 &amp;&amp; cur&lt;num) snd_play(4, jump);</c> then clamp.
    /// A move that would leave the list is silent. Returns the clamped cursor.
    /// </summary>
    public static int MenuMoved(ISoundHost host, int cur, int delta, int num)
    {
        int next = cur + delta;
        if (next >= 0 && next < num) host.Play(4, Snd.Jump);
        return Menu.MoveSelection(cur, delta, num);
    }

    /// <summary>
    /// mainmenu:887/897/904/912: after a sub-screen returns to the intro board, <c>snd_play(5, menu)</c>: PLAY NEW
    /// GAME, LOAD GAME (only when the load succeeded: <paramref name="completed"/>), THE STORY and CREDITS. (The
    /// original's DEMO-PREVIEW and ORDERING INFO entries do not exist in the port.)
    /// </summary>
    public static void AfterMainMenuChoice(ISoundHost host, char key, bool completed = true)
    {
        bool play = key switch { 'P' or 'S' or 'C' => true, 'L' => completed, _ => false };
        if (play) host.Play(5, Snd.Menu);
    }

    /// <summary>
    /// play():1208/1215: the S hotkey plays Masher only when saving is allowed (the checkpoint-0 object is in state 5,
    /// i.e. on the map: otherwise dotextmsg(4) shows instead); the L hotkey always does.
    /// </summary>
    public static void Hotkey(ISoundHost host, HotkeyAction action, bool onMap)
    {
        if ((action == HotkeyAction.Save && onMap) || action == HotkeyAction.Load) host.Play(4, Snd.Masher);
    }
}

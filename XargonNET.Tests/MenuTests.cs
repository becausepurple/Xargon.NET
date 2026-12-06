using XargonNET.Assets;
using XargonNET.Engine;
using XargonNET.Ui;
using XargonNET.Video;
using Xunit;

namespace XargonNET.Tests;

public class MenuTests
{
    // The game/buy menu strings are the shared constants (GameMenuDefs), the same ones the game and --menuframe use.
    private const string GameMenuText = GameMenuDefs.GameText;
    private const string BuyMenuText = GameMenuDefs.BuyText;

    private static (VgaScreen screen, ShapeManager shapes, TextRenderer text) Fixture()
    {
        var set = AssetSet.Mount(AssetSet.FindAssetsDir(), 1);
        var screen = new VgaScreen();
        set.LoadPalette(screen);
        var shapes = new ShapeManager(set.Graphics);
        return (screen, shapes, new TextRenderer(shapes));
    }

    [Fact]
    public void EpisodeSelectDefaultShowsAllThreeAndUnavailableRowIsAbsent()
    {
        var (all, _, text) = Fixture();
        EpisodeSelectScreen.Draw(all, text, 1, new[] { 1, 2, 3 });
        var (two, _, text2) = Fixture();
        EpisodeSelectScreen.Draw(two, text2, 1, new[] { 1, 3 });
        var (blank, _, text3) = Fixture();
        EpisodeSelectScreen.Draw(blank, text3, 1, Array.Empty<int>());

        const int W = VgaScreen.Width;
        bool RowDiffers(VgaScreen a, VgaScreen b, int ep)
        {
            for (int y = 80 + (ep - 1) * 20; y < 80 + ep * 20; y++)
                for (int x = 0; x < W; x++)
                    if (a.Pixels[y * W + x] != b.Pixels[y * W + x]) return true;
            return false;
        }
        Assert.True(RowDiffers(all, blank, 2));   // the default draws episode 2
        Assert.False(RowDiffers(two, blank, 2));  // unavailable: nothing drawn in its rows
        Assert.False(RowDiffers(all, two, 1));    // the others keep their places
        Assert.False(RowDiffers(all, two, 3));
        Assert.True(RowDiffers(all, two, 2));
    }

    private static int CrCount(string s) => s.Count(c => c == '\r');

    [Fact]
    public void MainMenuWindowHeightIsCrCountBased()
    {
        Assert.Equal(10, CrCount(GameApp.MainMenuText));
        var m = new Menu(GameApp.MainMenuText, GameApp.MainMenuKeys, 1, 8, 24, 11, 8, 24, 1);
        Assert.Equal((CrCount(GameApp.MainMenuText) / 2 + 1) * 16, m.Inside.H); // 96
        Assert.Equal(96, m.Inside.H);
        Assert.Equal(112, m.Border.H); // identical to the pre-change geometry (Split gave 11 segments -> 6 rows)
        Assert.Equal((88, 24, 144, 112), (m.Border.X, m.Border.Y, m.Border.W, m.Border.H));
    }

    [Fact]
    public void GameMenuWindowIsSevenRows()
    {
        Assert.Equal(12, CrCount(GameMenuText));
        var m = new Menu(GameMenuText, GameMenuDefs.GameKeys, 1, 10, 24, 9, 10, 24, 2);
        Assert.Equal(112, m.Inside.H);
        Assert.Equal((72, 24, 176, 128), (m.Border.X, m.Border.Y, m.Border.W, m.Border.H));
        Assert.Equal((80, 32, 160, 112), (m.Inside.X, m.Inside.Y, m.Inside.W, m.Inside.H));
    }

    [Fact]
    public void GameMenuHasTenSelectableItemsAndMusicKey()
    {
        Assert.Equal(10, GameMenuDefs.GameKeys.Length);
        Assert.Equal('M', GameMenuDefs.GameKeys[9]);
        Assert.Equal(GameMenuAction.Music, GameMenuDefs.Map('M'));
        Assert.Equal(10, GameMenuDefs.CreateGameMenu().ItemCount);
        Assert.StartsWith("RQSLIABGN", GameMenuDefs.GameKeys);
        Assert.Equal(GameMenuAction.Return, GameMenuDefs.Map('R'));
        Assert.Equal(GameMenuAction.Quit, GameMenuDefs.Map('Q'));
        Assert.Equal(GameMenuAction.Save, GameMenuDefs.Map('S'));
        Assert.Equal(GameMenuAction.Load, GameMenuDefs.Map('L'));
        Assert.Equal(GameMenuAction.Instructions, GameMenuDefs.Map('I'));
        Assert.Equal(GameMenuAction.Inventory, GameMenuDefs.Map('A'));
        Assert.Equal(GameMenuAction.Buy, GameMenuDefs.Map('B'));
        Assert.Equal(GameMenuAction.Granny, GameMenuDefs.Map('G'));
        Assert.Equal(GameMenuAction.Noise, GameMenuDefs.Map('N'));
    }

    [Fact]
    public void BuyMenuWindowIsFiveRows()
    {
        Assert.Equal(9, CrCount(BuyMenuText));
        var m = new Menu(BuyMenuText, GameMenuDefs.BuyKeys, 1, 7, 24, 7, 12, 32, 0); // domenu(menu3,..,1,7,0,24,7,12,32,0)
        Assert.Equal(80, m.Inside.H);
        Assert.Equal((56, 32, 208, 96), (m.Border.X, m.Border.Y, m.Border.W, m.Border.H));
    }

    [Fact]
    public void MoveSelectionClampsAtBothEnds()
    {
        Assert.Equal(0, Menu.MoveSelection(0, -1, 8));
        Assert.Equal(7, Menu.MoveSelection(7, +1, 8));
        Assert.Equal(1, Menu.MoveSelection(0, +1, 8));
        Assert.Equal(6, Menu.MoveSelection(7, -1, 8));
        Assert.Equal(0, Menu.MoveSelection(0, 0, 8));
    }

    [Fact]
    public void ResolveKeyMapsLikeDomenu()
    {
        const string keys = "PLISDHCE";
        Assert.Equal('E', Menu.ResolveKey(Menu.KeyEsc, keys, 3, 'E'));
        Assert.Equal('R', Menu.ResolveKey(Menu.KeyEsc, "RQSLIABGN", 3, 'R'));
        Assert.Equal('I', Menu.ResolveKey(Menu.KeyF1, keys, 0, 'E'));
        Assert.Equal('S', Menu.ResolveKey('S', keys, 0, 'E'));
        Assert.Equal('L', Menu.ResolveKey('\r', keys, 1, 'E'));   // Return picks the highlighted item
        Assert.Equal('C', Menu.ResolveKey(' ', keys, 6, 'E'));    // Space too
        Assert.Equal('\0', Menu.ResolveKey('Z', keys, 0, 'E'));   // not in keytab
        Assert.Equal('\0', Menu.ResolveKey('\0', keys, 0, 'E'));
    }

    private static byte Px(VgaScreen s, int x, int y) => s.Pixels[y * VgaScreen.Width + x];

    private static byte[] Render(string text, int flag, bool granny, bool noise, bool music = false)
    {
        var (screen, shapes, tr) = Fixture();
        var m = new Menu(text, GameMenuDefs.GameKeys, 1, 10, 24, 9, 10, 24, flag);
        m.Draw(screen, tr, shapes, 0, 0, granny, noise, music);
        return (byte[])screen.Pixels.Clone();
    }

    private static (int six, int four, int other, int outside) DiffStats(byte[] a, byte[] b, int rx, int ry, int rw, int rh)
    {
        int six = 0, four = 0, other = 0, outside = 0;
        for (int y = 0; y < VgaScreen.Height; y++)
            for (int x = 0; x < VgaScreen.Width; x++)
            {
                byte pa = a[y * VgaScreen.Width + x], pb = b[y * VgaScreen.Width + x];
                if (pa == pb) continue;
                if (x < rx || x >= rx + rw || y < ry || y >= ry + rh) { outside++; continue; }
                if (pa == 6) six++; else if (pa == 4) four++; else other++;
            }
        return (six, four, other, outside);
    }

    [Fact]
    public void OnOffOverlayDrawsColour6WhenOnAndColour4WhenOff()
    {
        // Inside origin of the game menu: (80, 32). GRANNY state at inside-(118,70), NOISE at (82,78).
        const int ix = 80, iy = 32;
        var baseline = Render(GameMenuText, 0, false, false); // same lines, no overlay

        // Granny ON (2 chars = 12px wide), noise OFF (3 chars = 18px wide).
        var a = Render(GameMenuText, 2, true, false);
        var g = DiffStats(a, baseline, ix + 118, iy + 70, 12, 6);
        Assert.True(g.six > 0);
        Assert.Equal(0, g.four);
        Assert.Equal(0, g.other);
        var n = DiffStats(a, baseline, ix + 82, iy + 78, 18, 6);
        Assert.True(n.four > 0);
        Assert.Equal(0, n.six);
        Assert.Equal(0, n.other);

        // Flipped: granny OFF -> 4, noise ON -> 6.
        var b = Render(GameMenuText, 2, false, true);
        var g2 = DiffStats(b, baseline, ix + 118, iy + 70, 18, 6);
        Assert.True(g2.four > 0);
        Assert.Equal(0, g2.six);
        var n2 = DiffStats(b, baseline, ix + 82, iy + 78, 12, 6);
        Assert.True(n2.six > 0);
        Assert.Equal(0, n2.four);
    }

    [Fact]
    public void MusicOverlayDrawsOnItsRowOnly()
    {
        const int ix = 80, iy = 32;
        var off = Render(GameMenuText, 2, false, false, music: false);
        var on = Render(GameMenuText, 2, false, false, music: true);
        var baseline = Render(GameMenuText, 0, false, false);
        // music OFF draws "OFF" (colour 4, 18px) at (82,86); ON draws "ON" (colour 6, 12px) there.
        var dOff = DiffStats(off, baseline, ix + 82, iy + 86, 18, 6);
        Assert.True(dOff.four > 0); Assert.Equal(0, dOff.six); Assert.Equal(0, dOff.other);
        Assert.Equal(dOff.four + dOff.six + dOff.other, DiffAll(off, baseline, ix + 82, iy + 86, 18, 6) - dOff.outside);
        var dOn = DiffStats(on, baseline, ix + 82, iy + 86, 12, 6);
        Assert.True(dOn.six > 0); Assert.Equal(0, dOn.four); Assert.Equal(0, dOn.other);
        // on vs off differ only inside the music rectangle
        var d = DiffStats(on, off, ix + 82, iy + 86, 18, 6);
        Assert.Equal(0, d.outside);
        Assert.True(d.six + d.four + d.other > 0);
        // other menu flags ignore it
        Assert.Equal(Render(GameMenuText, 0, false, false, false), Render(GameMenuText, 0, false, false, true));
        Assert.Equal(Render(GameMenuText, 1, false, false, false), Render(GameMenuText, 1, false, false, true));
    }

    private static int DiffAll(byte[] a, byte[] b, int rx, int ry, int rw, int rh)
    {
        int n = 0;
        for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) n++;
        return n;
    }

    [Fact]
    public void ExistingOverlaysUnchanged()
    {
        // music defaulted vs music false: identical (the parameter is optional and off by default)
        var (s1, sh1, tr1) = Fixture();
        var (s2, sh2, tr2) = Fixture();
        var m1 = GameMenuDefs.CreateGameMenu(); var m2 = GameMenuDefs.CreateGameMenu();
        m1.Draw(s1, tr1, sh1, 0, 0, true, false);
        m2.Draw(s2, tr2, sh2, 0, 0, true, false, false);
        Assert.Equal(s1.Pixels, s2.Pixels);
        // granny/noise pixels are unaffected by the music flag
        var a = Render(GameMenuText, 2, true, true, false);
        var b = Render(GameMenuText, 2, true, true, true);
        Assert.Equal(0, DiffStats(a, b, 80 + 82, 32 + 86, 18, 6).outside);
    }

    [Fact]
    public void OverlayOnlyForMenuFlag2()
    {
        var plain0 = Render(GameMenuText, 0, false, false);
        var withFlags0 = Render(GameMenuText, 0, true, true);
        Assert.Equal(plain0, withFlags0);
        var withFlags1 = Render(GameMenuText, 1, true, true);
        var plain1 = Render(GameMenuText, 1, false, false);
        Assert.Equal(plain1, withFlags1);
    }

    [Fact]
    public void CursorUsesTwoToneColour8()
    {
        // The cursor glyph (font shapes 1..6) uses fontcolor 8 = two-tone 6/14, never solid 14 only.
        var (screen, shapes, tr) = Fixture();
        var m = new Menu(GameMenuText, GameMenuDefs.GameKeys, 1, 10, 24, 9, 10, 24, 0);
        m.Draw(screen, tr, shapes, 0, 0);
        bool has6 = false, has14 = false;
        // cursor at inside x=8..16, y = 6 + 1*8 = 14
        for (int y = 32 + 14; y < 32 + 14 + 8; y++)
            for (int x = 80 + 8; x < 80 + 8 + 8; x++)
            {
                byte p = Px(screen, x, y);
                if (p == 6) has6 = true;
                if (p == 14) has14 = true;
            }
        Assert.True(has6 && has14);
    }
}

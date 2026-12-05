using Xunit;
using XargonNET.Assets;
using XargonNET.Engine;
using XargonNET.Objects;
using XargonNET.Video;

namespace XargonNET.Tests;

/// <summary>ISoundHost plumbing: ObjectManager.PlaySound and the session handing its host to every world it builds.</summary>
public class SoundPlumbingTests
{
    private static Board SynthMap()
    {
        var b = new Board();
        b.Objects.Add(new Obj { Kind = (byte)ObjectKind.Tiny, X = 320, Y = 320 });
        b.Objects.Add(new Obj { Kind = (byte)ObjectKind.Checkpt, Counter = 1, State = 0, X = 240, Y = 160, Inside = "level" });
        b.Player = new PlayerState { Health = 5, Level = LevelSession.MapLevel };
        return b;
    }

    private static Board SynthLevel()
    {
        var b = new Board();
        b.Objects.Add(new Obj { Kind = (byte)ObjectKind.Player, X = 100, Y = 100 });
        b.Objects.Add(new Obj { Kind = (byte)ObjectKind.Checkpt, Counter = 1, State = 1, X = 64, Y = 160, Inside = "*song" });
        b.Player = new PlayerState { Health = 5, Level = 1 };
        return b;
    }

    private static LevelSession NewSession(RecordingSoundHost? host, PlayerState pl)
    {
        var set = AssetSet.Mount(AssetSet.FindAssetsDir(), 1);
        var screen = new VgaScreen();
        set.LoadPalette(screen);
        var session = new LevelSession(n => n == "MAP" ? SynthMap() : SynthLevel(), new ShapeManager(set.Graphics),
            set.Info, screen, new Viewport(0, 2, VgaScreen.Width, 158), pl, episode: 1);
        if (host is not null) session.Sound = host;
        return session;
    }

    [Fact]
    public void PlaySoundForwardsPriorityAndSound()
    {
        var w = TestWorld.Load(1, "MAP");
        var rec = new RecordingSoundHost();
        w.Sound = rec;
        w.PlaySound(3, 7);
        w.PlaySound(0, 1);
        Assert.Equal(new[] { (3, 7), (0, 1) }, rec.Calls.ToArray());
    }

    [Fact]
    public void DefaultSoundHostIsNullAndSilent()
    {
        var w = TestWorld.Load(1, "MAP");
        Assert.Same(NullSoundHost.Instance, w.Sound);
        w.PlaySound(1, 1); // must not throw
    }

    [Fact]
    public void SessionDefaultSoundIsNull()
    {
        var s = NewSession(null, new PlayerState { Health = 5, Level = LevelSession.MapLevel });
        Assert.Same(NullSoundHost.Instance, s.Sound);
        Assert.Same(NullSoundHost.Instance, s.Load("MAP").Objects.Sound);
    }

    private static (LevelSession S, RecordingSoundHost Host, PlayerState Pl) Rig(int level = LevelSession.MapLevel)
    {
        var host = new RecordingSoundHost();
        var pl = new PlayerState { Health = 5, Level = level };
        return (NewSession(host, pl), host, pl);
    }

    [Fact]
    public void LoadCarriesSessionSound()
    {
        var (s, host, _) = Rig();
        Assert.Same(host, s.Load("MAP").Objects.Sound);
    }

    [Fact]
    public void EnterLevelCarriesSessionSound()
    {
        var (s, host, pl) = Rig();
        s.Load("MAP");
        pl.Level = 1;
        Assert.Same(host, s.EnterLevel("LEVEL").Objects.Sound);
    }

    [Fact]
    public void ExitToMapCarriesSessionSound()
    {
        var (s, host, pl) = Rig();
        s.Load("MAP");
        pl.Level = 1;
        s.EnterLevel("LEVEL");
        Assert.Same(host, s.ExitToMap().Objects.Sound);
    }

    [Fact]
    public void DieReloadCarriesSessionSound()
    {
        var (s, host, pl) = Rig();
        s.Load("MAP");
        pl.Level = 1;
        var level = s.EnterLevel("LEVEL");
        var died = s.Die(); // reloading checkpoint (State 1): a freshly built world
        Assert.NotSame(level.Objects, died.Objects);
        Assert.Same(host, died.Objects.Sound);
    }

    [Fact]
    public void LoadSavedCarriesSessionSound()
    {
        var (s, host, _) = Rig();
        var w = s.LoadSaved(SynthMap(), new PlayerState { Health = 5, Level = LevelSession.MapLevel });
        Assert.Same(host, w.Objects.Sound);
    }
}

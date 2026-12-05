using Xunit;
using XargonNET.Assets;
using XargonNET.Engine;
using XargonNET.Objects;
using XargonNET.Video;

namespace XargonNET.Tests;

/// <summary>Task 4: what the launch plan changes in GameApp, via the SDL-free decisions in <see cref="LaunchFlow"/>.</summary>
public class LaunchFlowTests
{
    private static LaunchPlan Plan(int episode, bool fixedEp, string? board = null, params int[] episodes) =>
        new("assets", true, episode, board, fixedEp, episodes.Length == 0 ? new[] { 1, 2, 3 } : episodes);

    [Fact]
    public void NoPlanChangesNothing()
    {
        Assert.Equal(StartAction.ShowEpisodeSelect, LaunchFlow.Decide(null));
        Assert.False(LaunchFlow.ExitQuits(null));
        Assert.Equal(StartAction.ShowEpisodeSelect, LaunchFlow.Decide(Plan(0, false)));
        Assert.False(LaunchFlow.ExitQuits(Plan(0, false)));
    }

    [Fact]
    public void FixedEpisodeGoesToMainMenuAndExitQuits()
    {
        var p = Plan(2, true);
        Assert.Equal(StartAction.MainMenu, LaunchFlow.Decide(p));
        Assert.True(LaunchFlow.ExitQuits(p));
        Assert.Equal(2, LaunchFlow.InitialEpisode(p));
    }

    [Fact]
    public void BoardStartsInBoard()
    {
        var p = Plan(1, true, "board_05");
        Assert.Equal(StartAction.StartInBoard, LaunchFlow.Decide(p));
        Assert.True(LaunchFlow.ExitQuits(p));
    }

    [Fact]
    public void SingleEpisodeFolderSkipsSelection()
    {
        // TryResolve makes a one-episode folder EpisodeFixed with that episode.
        var p = Plan(3, true, null, 3);
        Assert.Equal(StartAction.MainMenu, LaunchFlow.Decide(p));
        Assert.Equal(3, LaunchFlow.InitialEpisode(p));
    }

    [Fact]
    public void InitialEpisodeWhenChoosingIsTheFirstAvailable()
    {
        Assert.Equal(2, LaunchFlow.InitialEpisode(Plan(0, false, null, 2, 3)));
        Assert.Equal(1, LaunchFlow.InitialEpisode(null));
    }

    [Fact]
    public void EpisodeScreenRestrictedToAvailableEpisodes()
    {
        int[] av = { 1, 3 };
        Assert.Equal(3, LaunchFlow.NextEpisode(av, 1, +1));
        Assert.Equal(3, LaunchFlow.NextEpisode(av, 1, -1));
        Assert.Equal(1, LaunchFlow.NextEpisode(av, 3, +1));
        Assert.Equal(1, LaunchFlow.NextEpisode(av, 3, -1));
        Assert.Null(LaunchFlow.EpisodeFromDigit(av, 2));
        Assert.Equal(3, LaunchFlow.EpisodeFromDigit(av, 3));
        // the unchanged default
        int[] all = { 1, 2, 3 };
        Assert.Equal(3, LaunchFlow.NextEpisode(all, 1, -1));
        Assert.Equal(1, LaunchFlow.NextEpisode(all, 3, +1));
        Assert.Equal(2, LaunchFlow.NextEpisode(all, 1, +1));
        Assert.Equal(2, LaunchFlow.EpisodeFromDigit(all, 2));
    }

    [Theory]
    [InlineData("board_05", 5)]
    [InlineData("board_12", 12)]
    [InlineData("BOARD_07", 7)]
    [InlineData("custom", LevelSession.MapLevel)]
    [InlineData("board_5", LevelSession.MapLevel)]
    [InlineData("board_xx", LevelSession.MapLevel)]
    public void LevelNumberParsesBoardNN(string board, int expected) =>
        Assert.Equal(expected, LaunchFlow.LevelNumber(board));

    private static (LevelSession session, PlayerState pl) Real()
    {
        var set = AssetSet.Mount(AssetSet.FindAssetsDir(), 1);
        var screen = new VgaScreen();
        set.LoadPalette(screen);
        var shapes = new ShapeManager(set.Graphics);
        var pl = PlayerState.NewGame();
        pl.Level = LevelSession.MapLevel;
        var vp = new Viewport(0, 2, VgaScreen.Width, 158);
        var session = new LevelSession(n => set.LoadBoard(n.ToUpperInvariant()), shapes, set.Info, screen, vp, pl);
        return (session, pl);
    }

    [Fact]
    public void BoardStartPreparesMapWorldAndPendingTransition()
    {
        var (session, pl) = Real();
        var w = LaunchFlow.PrepareBoardStart(session, pl, "board_05");
        Assert.Equal(ObjectKind.Tiny, (int)w.Board.Objects[0].Kind); // the MAP
        Assert.Equal("board_05", w.Objects.NewLevel);
        Assert.Equal(5, pl.Level);
        Assert.False(session.InLevel);

        // GameFlow.PostUpdate (not died) calls the transition on the very first frame.
        bool called = false;
        GameFlow.PostUpdate(w.Objects, false, die: () => { }, transition: () => called = true);
        Assert.True(called);

        // the real transition path
        Assert.True(session.TryEnterLevel(w.Objects.NewLevel!, out var lv, deferPalette: true));
        Assert.Equal(ObjectKind.Player, (int)lv.Board.Objects[0].Kind);
        Assert.True(session.InLevel);

        var back = session.ExitToMap(deferPalette: true);
        Assert.Equal(ObjectKind.Tiny, (int)back.Board.Objects[0].Kind); // the real map, not the level
        Assert.False(session.InLevel);
    }

    [Fact]
    public void PendingTransitionToMissingBoardLeavesMapIntact()
    {
        var (session, pl) = Real();
        var w = LaunchFlow.PrepareBoardStart(session, pl, "board_98");
        Assert.Equal("board_98", w.Objects.NewLevel);
        Assert.False(session.TryEnterLevel(w.Objects.NewLevel!, out _, deferPalette: true));
        Assert.False(session.InLevel);
        Assert.Equal(ObjectKind.Tiny, (int)w.Board.Objects[0].Kind);
    }

    [Fact]
    public void NonNumberedBoardKeepsMapLevel()
    {
        var (session, pl) = Real();
        LaunchFlow.PrepareBoardStart(session, pl, "intro");
        Assert.Equal(LevelSession.MapLevel, pl.Level);
    }
}

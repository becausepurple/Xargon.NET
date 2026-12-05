using System.Globalization;

namespace XargonNET.Engine;

/// <summary>Where GameApp.Run begins.</summary>
internal enum StartAction { ShowEpisodeSelect, MainMenu, StartInBoard }

/// <summary>The SDL-free decisions behind the launch options; GameApp only wires them to the screen.</summary>
internal static class LaunchFlow
{
    public static StartAction Decide(LaunchPlan? plan)
    {
        if (plan is null || !plan.EpisodeFixed) return StartAction.ShowEpisodeSelect;
        return plan.Board is null ? StartAction.MainMenu : StartAction.StartInBoard;
    }

    /// <summary>With a fixed episode there is no selection screen to return to, so EXIT leaves the game.</summary>
    public static bool ExitQuits(LaunchPlan? plan) => plan is { EpisodeFixed: true };

    /// <summary>The episode mounted first (shell fonts and palette): the fixed one, else the first available, else 1.</summary>
    public static int InitialEpisode(LaunchPlan? plan)
    {
        if (plan is null) return 1;
        if (plan.EpisodeFixed) return plan.Episode;
        return plan.Episodes.Count > 0 ? plan.Episodes[0] : 1;
    }

    /// <summary>The next episode in <paramref name="available"/> (ascending) after <paramref name="current"/>, wrapping.
    /// <paramref name="step"/> is +1 (Down) or -1 (Up).</summary>
    public static int NextEpisode(IReadOnlyList<int> available, int current, int step)
    {
        int i = -1;
        for (int k = 0; k < available.Count; k++) if (available[k] == current) i = k;
        if (i < 0) return available[0];
        int n = available.Count;
        return available[((i + (step > 0 ? 1 : -1)) % n + n) % n];
    }

    public static int? EpisodeFromDigit(IReadOnlyList<int> available, int digit)
    {
        for (int k = 0; k < available.Count; k++) if (available[k] == digit) return digit;
        return null;
    }

    /// <summary>The level number for <c>board_NN</c> (exactly two digits, any case), else the map level.</summary>
    public static int LevelNumber(string board)
    {
        if (board.Length == 8 && board.StartsWith("board_", StringComparison.OrdinalIgnoreCase)
            && char.IsAsciiDigit(board[6]) && char.IsAsciiDigit(board[7])
            && int.TryParse(board.AsSpan(6), NumberStyles.None, CultureInfo.InvariantCulture, out int n))
            return n;
        return LevelSession.MapLevel;
    }

    /// <summary>Start of a new game directly in <paramref name="board"/>: the map is the world, the player's level number
    /// is the board's (as the map checkpoint would have set it) and the transition is left pending, so the loop's first
    /// post-update enters the level with the map stashed behind it.</summary>
    public static LevelSession.World PrepareBoardStart(LevelSession session, Assets.PlayerState pl, string board)
    {
        var w = session.Load("MAP");
        pl.Level = LevelNumber(board);
        w.Objects.NewLevel = board;
        return w;
    }
}

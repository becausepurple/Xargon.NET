using System.Globalization;
using XargonNET.Assets;

namespace XargonNET.Engine;

/// <summary>What the command line asked for. <see cref="Board"/> is already normalised (lower-case plain name).</summary>
public sealed record LaunchOptions(string? AssetsDir, int? Episode, string? Board, bool Help);

/// <summary>The validated launch: the asset folder, the episodes it holds and what to start with.
/// <see cref="Episode"/> is 0 when the player must choose on the selection screen; <see cref="EpisodeFixed"/> means
/// that screen is skipped.</summary>
public sealed record LaunchPlan(string AssetsDir, bool IsDefaultAssets, int Episode, string? Board, bool EpisodeFixed,
    IReadOnlyList<int> Episodes);

public static class LaunchArgs
{
    public const string Usage =
        "Usage: XargonNET [--assets FOLDER] [--episode 1|2|3] [--board NAME|N] [--help]\n" +
        "  (--option=value also works; needed for a folder name that starts with --)\n" +
        "  --assets FOLDER   use the game files in FOLDER (default: the Assets folder next to the game)\n" +
        "  --episode N       start episode N (1-3) and skip the episode selection screen\n" +
        "  --board NAME|N    start a new game and enter that level, e.g. BOARD_05 or just 5\n" +
        "  --help, -h        show this help\n" +
        "Examples:\n" +
        "  XargonNET --episode 2\n" +
        "  XargonNET --assets \"my episode\" --board 5";

    public static bool TryParse(string[] args, out LaunchOptions options, out string error)
    {
        string? assets = null, board = null;
        int? episode = null;
        bool help = false;
        options = new LaunchOptions(null, null, null, false);
        error = "";

        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            if (arg is "--help" or "-h")
            {
                if (help) { error = "Option '--help' was given more than once."; return false; }
                help = true;
                continue;
            }

            string name = arg, value;
            bool inline = false;
            int eq = arg.StartsWith("--", StringComparison.Ordinal) ? arg.IndexOf('=') : -1;
            if (eq > 0) { name = arg.Substring(0, eq); inline = true; }
            if (name is not ("--assets" or "--episode" or "--board"))
            {
                error = $"Unknown option '{arg}'.";
                return false;
            }

            if (inline) value = arg.Substring(eq + 1);
            else if (i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal)) value = args[++i];
            else value = "";
            if (value.Length == 0)
            {
                error = $"Option '{name}' needs a value.";
                return false;
            }

            switch (name)
            {
                case "--assets":
                    if (assets is not null) return Repeated(name, out error);
                    assets = value;
                    break;
                case "--episode":
                    if (episode is not null) return Repeated(name, out error);
                    if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int e) || e is < 1 or > 3)
                    {
                        error = $"Episode must be 1, 2 or 3 (got '{value}').";
                        return false;
                    }
                    episode = e;
                    break;
                default:
                    if (board is not null) return Repeated(name, out error);
                    string? normalised = NormaliseBoard(value);
                    if (normalised is null)
                    {
                        error = $"Board '{value}' is not a valid board name (use BOARD_05, a plain name, or a number 1-99).";
                        return false;
                    }
                    board = normalised;
                    break;
            }
        }

        options = new LaunchOptions(assets, episode, board, help);
        return true;
    }

    private static bool Repeated(string name, out string error)
    {
        error = $"Option '{name}' was given more than once.";
        return false;
    }

    /// <summary>1..99 (digits only) becomes <c>board_NN</c>; anything else must be a plain name and is lower-cased
    /// (so <c>100</c> is just the name "100"). Null when invalid.</summary>
    private static string? NormaliseBoard(string value)
    {
        if (value.Length > 0 && value.All(c => c is >= '0' and <= '9')
            && value.Length <= 9 && int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int n)
            && n is >= 1 and <= 99)
            return "board_" + n.ToString("00", CultureInfo.InvariantCulture);
        return BoardNames.IsPlain(value) ? value.ToLowerInvariant() : null;
    }

    public static bool TryResolve(LaunchOptions options, Func<string> findDefaultAssets, out LaunchPlan plan, out string error)
    {
        plan = null!;
        error = "";

        string dir;
        bool isDefault;
        if (options.AssetsDir is { } explicitDir)
        {
            try { dir = Normalise(explicitDir); }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException)
            {
                error = $"Assets folder not found: {explicitDir}.";
                return false;
            }
            if (!Directory.Exists(dir))
            {
                error = $"Assets folder not found: {dir}.";
                return false;
            }
            // The default folder only decides whether the saves are shared; any trouble finding it means "not the default".
            string? defaultDir = null;
            try { defaultDir = Normalise(findDefaultAssets()); }
            catch (Exception) { }
            isDefault = defaultDir is not null
                && PathsEqual(dir, defaultDir, OperatingSystem.IsWindows() || OperatingSystem.IsMacOS());
        }
        else
        {
            try { dir = Normalise(findDefaultAssets()); }
            catch (Exception)
            {
                error = "Assets folder not found (looked next to the program and in ./Assets).";
                return false;
            }
            isDefault = true;
        }

        var episodes = AssetFolder.DetectEpisodes(dir);
        if (episodes.Count == 0)
        {
            error = $"No episode (GRAPHICS, TILES and MAP files) found in {dir}.";
            return false;
        }

        int episode;
        bool fixedEpisode;
        if (options.Episode is { } wanted)
        {
            if (!episodes.Contains(wanted))
            {
                error = $"Episode {wanted} is not in {dir} (available: {string.Join(", ", episodes)}).";
                return false;
            }
            episode = wanted;
            fixedEpisode = true;
        }
        else if (episodes.Count == 1)
        {
            episode = episodes[0];
            fixedEpisode = true;
        }
        else
        {
            episode = 0;
            fixedEpisode = false;
        }

        if (options.Board is { } board)
        {
            if (episode == 0)
            {
                error = "--board needs --episode when the folder has several episodes.";
                return false;
            }
            if (AssetFolder.FindFile(dir, $"{board}.XR{episode}") is null)
            {
                error = $"Board '{board}' was not found for episode {episode} in {dir}.";
                return false;
            }
        }

        plan = new LaunchPlan(dir, isDefault, episode, options.Board, fixedEpisode, episodes);
        return true;
    }

    private static string Normalise(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    /// <summary>Whether two normalised folder paths are the same folder; case rules depend on the platform's file
    /// system (case-insensitive on Windows and macOS), so the choice is a parameter.</summary>
    internal static bool PathsEqual(string a, string b, bool ignoreCase) =>
        string.Equals(a, b, ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
}

namespace XargonNET.Assets;

/// <summary>
/// Case-insensitive lookup of asset files in a folder, so <c>graphics.xr1</c> works as well as <c>GRAPHICS.XR1</c>
/// on case-sensitive file systems (the DOS originals were upper case; copies often are not).
/// </summary>
public static class AssetFolder
{
    private static readonly string[] EpisodeFiles = { "GRAPHICS", "TILES", "MAP" };

    /// <summary>The full path of the file in <paramref name="dir"/> named <paramref name="fileName"/> ignoring case
    /// (an exact-case match wins when several differ only by case), or null when there is none or the folder cannot
    /// be read. Never throws. <paramref name="fileName"/> must be a bare file name (no separators); callers validate it
    /// (<c>AssetSet.PathFor</c> does with <c>BoardNames.IsPlain</c>).</summary>
    public static string? FindFile(string dir, string fileName)
    {
        try
        {
            var byName = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var path in Directory.EnumerateFiles(dir))
                byName.TryAdd(Path.GetFileName(path), path);
            string? chosen = ChooseName(byName.Keys, fileName);
            return chosen is null ? null : byName[chosen];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>Pick the name matching <paramref name="wanted"/>: an exact-case match wins wherever it is in the list,
    /// otherwise the first match ignoring case; null when none.</summary>
    internal static string? ChooseName(IEnumerable<string> names, string wanted)
    {
        string? caseless = null;
        foreach (var name in names)
        {
            if (string.Equals(name, wanted, StringComparison.Ordinal)) return name;
            if (caseless is null && string.Equals(name, wanted, StringComparison.OrdinalIgnoreCase)) caseless = name;
        }
        return caseless;
    }

    /// <summary>The path to open for <paramref name="fileName"/> in <paramref name="dir"/>: the case-insensitive match
    /// when one exists, otherwise the plain combined path (so a missing file fails with the usual message).</summary>
    public static string Resolve(string dir, string fileName) => FindFile(dir, fileName) ?? Path.Combine(dir, fileName);

    /// <summary>The episodes 1..3 whose <c>GRAPHICS.XRn</c>, <c>TILES.XRn</c> and <c>MAP.XRn</c> are all in
    /// <paramref name="dir"/>, ascending. Empty for a missing folder.</summary>
    public static IReadOnlyList<int> DetectEpisodes(string dir)
    {
        var found = new List<int>();
        for (int episode = 1; episode <= 3; episode++)
            if (EpisodeFiles.All(n => FindFile(dir, $"{n}.XR{episode}") is not null))
                found.Add(episode);
        return found;
    }
}

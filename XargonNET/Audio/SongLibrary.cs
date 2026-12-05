using XargonNET.Assets;

namespace XargonNET.Audio;

/// <summary>Finds and loads <c>SONG_&lt;NAME&gt;.XR&lt;episode&gt;</c> files (case-insensitively, never leaving the assets folder).</summary>
public static class SongLibrary
{
    /// <summary>The song file for a plain NAME: SONG_NAME.XRep, else SONG_NAME.XR0; null if neither exists or NAME is not plain.</summary>
    public static string? FindPath(string assetsDir, string name, int episode)
    {
        if (!BoardNames.IsPlain(name)) return null;
        return AssetFolder.FindFile(assetsDir, $"SONG_{name}.XR{episode}") ?? AssetFolder.FindFile(assetsDir, $"SONG_{name}.XR0");
    }

    /// <summary>Loads the song, or null on any failure (bad name, missing file, unplayable data); never throws.</summary>
    public static CmfSong? TryLoad(string assetsDir, string name, int episode)
    {
        try
        {
            string? path = FindPath(assetsDir, name, episode);
            return path is null ? null : CmfSong.Load(path);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// Splits a level-song marker such as <c>*SONG_32.xr1</c>, <c>#song_0.xr1</c> or <c>SONG_D.XR0</c> into the song
    /// name and episode. The leading <c>*</c>/<c>#</c>/<c>&amp;</c>, the <c>SONG_</c> prefix and the <c>.xrN</c>
    /// extension are optional; the digit of the extension is the episode, with 0 meaning episode-independent (null).
    /// Returns null for anything that is not a plain name afterwards.
    /// </summary>
    public static (string Name, int? Episode)? ParseMarkerName(string? marker)
    {
        if (string.IsNullOrEmpty(marker)) return null;
        string s = marker;
        if (s[0] is '*' or '#' or '&') s = s.Substring(1);
        int? episode = null;
        int dot = s.IndexOf('.');
        if (dot >= 0)
        {
            string ext = s.Substring(dot + 1);
            if (ext.Length != 3 || !ext.StartsWith("XR", StringComparison.OrdinalIgnoreCase) || ext[2] is < '0' or > '9') return null;
            int n = ext[2] - '0';
            episode = n == 0 ? null : n;
            s = s.Substring(0, dot);
        }
        if (s.StartsWith("SONG_", StringComparison.OrdinalIgnoreCase)) s = s.Substring(5);
        return BoardNames.IsPlain(s) ? (s, episode) : null;
    }
}

using XargonNET.Audio;
using XargonNET.Objects;

namespace XargonNET.Engine;

/// <summary>Port of the original's <c>dolevelsong()</c>: find the song marker (<c>*NAME</c>, <c>#NAME</c>, <c>&amp;NAME</c>) on the
/// checkpoint of the current level, else on checkpoint 0, and queue it as the pending level change. SDL-free.</summary>
internal static class LevelSongs
{
    /// <summary>The marker the C would queue for <paramref name="level"/>, or null when there is none.</summary>
    public static string? MarkerFor(ObjectManager objects, int level)
    {
        int n = objects.FindCheckpt(level);
        if (n > 0)
        {
            string? s = objects.Obj(n).Inside;
            if (MusicDirector.IsSongMarker(s)) return s;
        }
        int c = objects.FindCheckpt(0);
        if (c > 0)
        {
            string? s = objects.Obj(c).Inside;
            if (MusicDirector.IsSongMarker(s)) return s;
        }
        return null;
    }

    /// <summary>Queue the marker as <c>NewLevel</c> unless a level change is already pending (a <c>--board</c> start must survive).</summary>
    public static void Queue(ObjectManager objects, int level)
    {
        if (objects.NewLevel is not null) return;
        string? marker = MarkerFor(objects, level);
        if (marker is not null) objects.NewLevel = marker;
    }
}

using System.Globalization;
using System.Security;
using XargonNET.Assets;
using XargonNET.Audio;

namespace XargonNET.Engine;

/// <summary>--music / --music-wav: audition a CMF song through the audio device, or render it offline to a WAV file (no game window).</summary>
public static class DebugMusic
{
    public const string Usage =
        "Usage: --music NAME [EPISODE] [--seconds S]\n" +
        "       --music-wav NAME [EPISODE] FILE\n" +
        "  NAME is the song id in SONG_<NAME>.XR<EPISODE> (e.g. 1, 32, D); EPISODE is 1-3 (default 1); SONG_<NAME>.XR0 is the fallback.\n" +
        "  --music-wav: the second argument is EPISODE only when it is exactly 1, 2 or 3 and a FILE follows; otherwise it is FILE.\n" +
        "  --seconds S (0 < S <= 3600) plays for S seconds, looping if the song is shorter.";

    private const int TailMs = 300, SafetyMs = 10000, RenderBlock = 4096, MaxSeconds = 3600;
    private const long MaxRenderValues = 24L * 60 * SoundEngine.OutputRate * 2; // 24 minutes of interleaved stereo

    /// <summary>The song file for a plain NAME: SONG_NAME.XRep, else SONG_NAME.XR0; null if neither exists or NAME is not plain.</summary>
    public static string? SongPath(string dir, string name, int episode)
    {
        if (!BoardNames.IsPlain(name)) return null;
        return AssetFolder.FindFile(dir, $"SONG_{name}.XR{episode}") ?? AssetFolder.FindFile(dir, $"SONG_{name}.XR0");
    }

    private static CmfSong? LoadSong(string name, int episode, Func<string>? findAssetsDir)
    {
        if (episode < 1 || episode > 3)
        {
            Console.WriteLine($"Invalid episode {episode} (valid: 1-3).");
            return null;
        }
        if (!BoardNames.IsPlain(name))
        {
            Console.WriteLine($"Invalid song name '{name}' (letters, digits and underscores only).");
            return null;
        }
        string dir;
        try { dir = (findAssetsDir ?? AssetSet.FindAssetsDir)(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.WriteLine($"Assets directory not found: {ex.Message}");
            return null;
        }
        string? path = SongPath(dir, name, episode);
        if (path is null)
        {
            Console.WriteLine($"Song {name} not found (looked for SONG_{name}.XR{episode} and SONG_{name}.XR0 in {dir}).");
            return null;
        }
        var song = CmfSong.Load(path);
        if (song is null)
            Console.WriteLine($"{path} is not a playable CMF song.");
        return song;
    }

    public static int Play(string name, int episode, double? seconds, Func<string>? findAssetsDir = null)
    {
        if (seconds is double sec && !(sec > 0 && sec <= MaxSeconds))
        {
            Console.WriteLine($"Invalid --seconds (valid: more than 0 and at most {MaxSeconds}).");
            return 1;
        }
        var song = LoadSong(name, episode, findAssetsDir);
        if (song is null) return 1;

        var source = new MusicSource(song, loop: seconds is not null);
        double songSeconds = (double)source.LoopLengthSamples / SoundEngine.OutputRate;
        var mixer = new AudioMixer(new SoundEngine(SampleBank.Empty)) { Music = source };
        using var output = AudioOutput.TryOpen(mixer);
        if (output is null)
        {
            Console.WriteLine("No audio device available; cannot play.");
            return 1;
        }
        double tailSeconds = (double)MusicSource.TailSamples / SoundEngine.OutputRate;
        double playSeconds = seconds ?? songSeconds + tailSeconds;
        Console.WriteLine(seconds is null
            ? $"Playing song {name} (episode {episode}), {songSeconds:F1} s plus release tail, once."
            : $"Playing song {name} (episode {episode}), {songSeconds:F1} s long, for {seconds:F1} s{(seconds > songSeconds ? " (looping)" : "")}.");
        double limitMs = (Math.Max(playSeconds, songSeconds) + SafetyMs / 1000.0) * 1000.0;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < limitMs)
        {
            if (seconds is null ? source.Finished : sw.ElapsedMilliseconds >= seconds * 1000.0) break;
            Thread.Sleep(10);
        }
        Thread.Sleep(TailMs);
        return 0;
    }

    public static int RenderWav(string name, int episode, string path, Func<string>? findAssetsDir = null)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            Console.WriteLine("No output file given.");
            return 1;
        }
        string full;
        try { full = Path.GetFullPath(path); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or SecurityException)
        {
            Console.WriteLine($"Invalid output path '{path}': {ex.Message}");
            return 1;
        }
        string? parent = Path.GetDirectoryName(full);
        if (Directory.Exists(full))
        {
            Console.WriteLine($"Output path '{path}' is a directory.");
            return 1;
        }
        if (parent is not null && !Directory.Exists(parent))
        {
            Console.WriteLine($"Output directory '{parent}' does not exist.");
            return 1;
        }
        var song = LoadSong(name, episode, findAssetsDir);
        if (song is null) return 1;

        var source = new MusicSource(song, loop: false);
        long expected = (source.LoopLengthSamples + MusicSource.TailSamples) * 2;
        if (expected > MaxRenderValues)
        {
            Console.WriteLine("Song is longer than 24 minutes; refusing to render.");
            return 1;
        }
        var samples = new short[expected];
        int pos = 0;
        while (!source.Finished && pos < samples.Length)
        {
            int n = Math.Min(RenderBlock * 2, samples.Length - pos);
            source.Render(samples.AsSpan(pos, n));
            pos += n;
        }
        if (!source.Finished || pos == 0)
        {
            Console.WriteLine("The song could not be rendered.");
            return 1;
        }
        int peak = 0;
        for (int i = 0; i < pos; i++) peak = Math.Max(peak, Math.Abs((int)samples[i]));
        try { WavWriter.WriteStereo16(full, samples.AsSpan(0, pos), SoundEngine.OutputRate); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or SecurityException)
        {
            Console.WriteLine($"Cannot write '{path}': {ex.Message}");
            return 1;
        }
        double secs = (double)(pos / 2) / SoundEngine.OutputRate;
        Console.WriteLine($"Wrote {path}: song {name} (episode {episode}), {secs:F2} s at {SoundEngine.OutputRate} Hz stereo 16-bit, peak {peak}/32768.");
        return 0;
    }

    /// <summary>--music-wav NAME [EP] FILE: the second argument is EP when it is exactly 1, 2 or 3 and a third argument follows; otherwise FILE.</summary>
    public static bool TryParseWavArgs(string[] args, out string name, out int episode, out string file, out string error)
    {
        name = file = error = "";
        episode = 1;
        int n = args.Length - 1; // arguments after the command
        if (n < 2 || n > 3)
        {
            error = "Usage: --music-wav NAME [EPISODE] FILE";
            return false;
        }
        name = args[1];
        if (n == 3)
        {
            if (!(args[2] is "1" or "2" or "3"))
            {
                error = $"Invalid episode '{args[2]}' (valid: 1-3). Usage: --music-wav NAME [EPISODE] FILE";
                return false;
            }
            episode = int.Parse(args[2], CultureInfo.InvariantCulture);
            file = args[3];
        }
        else file = args[2];
        return true;
    }

    /// <summary>--music NAME [EP] [--seconds S].</summary>
    public static bool TryParseMusicArgs(string[] args, out string name, out int episode, out double? seconds, out string error)
    {
        name = error = "";
        episode = 1;
        seconds = null;
        const string usage = "Usage: --music NAME [EPISODE] [--seconds S]";
        var rest = new List<string>();
        for (int i = 1; i < args.Length; i++)
        {
            if (args[i] == "--seconds")
            {
                if (i + 1 >= args.Length || seconds is not null
                    || !double.TryParse(args[i + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out double s)
                    || !(s > 0 && s <= MaxSeconds))
                {
                    error = $"--seconds needs a number above 0 and at most {MaxSeconds}. {usage}";
                    return false;
                }
                seconds = s;
                i++;
            }
            else rest.Add(args[i]);
        }
        if (rest.Count is < 1 or > 2)
        {
            error = usage;
            return false;
        }
        name = rest[0];
        if (rest.Count == 2)
        {
            if (!(rest[1] is "1" or "2" or "3"))
            {
                error = $"Invalid episode '{rest[1]}' (valid: 1-3). {usage}";
                return false;
            }
            episode = int.Parse(rest[1], CultureInfo.InvariantCulture);
        }
        return true;
    }
}

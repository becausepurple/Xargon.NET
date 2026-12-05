using System.Reflection;
using XargonNET.Assets;
using XargonNET.Audio;

namespace XargonNET.Engine;

/// <summary>--sounds / --sound: list and audition the samples in AUDIO.XRn (no game window).</summary>
public static class DebugSound
{
    private const int TailMs = 300, TimeoutMs = 10000;

    /// <summary>The <see cref="Snd"/> constant name for a sample id, or "?" when none has that value.</summary>
    public static string NameOf(int id)
    {
        foreach (var f in typeof(Snd).GetFields(BindingFlags.Public | BindingFlags.Static))
            if (f.IsLiteral && f.Name != nameof(Snd.Max) && f.GetRawConstantValue() is int v && v == id) return f.Name;
        return "?";
    }

    private static SampleBank? LoadBank(int episode, Func<string>? findAssetsDir)
    {
        if (episode < 1 || episode > 3)
        {
            Console.WriteLine($"Invalid episode {episode} (valid: 1-3).");
            return null;
        }
        string dir;
        try { dir = (findAssetsDir ?? AssetSet.FindAssetsDir)(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.WriteLine($"Assets directory not found: {ex.Message}");
            return null;
        }
        string path = AssetFolder.Resolve(dir, $"AUDIO.XR{episode}");
        var bank = SampleBank.Load(path);
        if (bank.Count == 0)
        {
            Console.WriteLine($"No samples found in {path}.");
            return null;
        }
        return bank;
    }

    public static int List(int episode, Func<string>? findAssetsDir = null)
    {
        var bank = LoadBank(episode, findAssetsDir);
        if (bank is null) return 1;
        Console.WriteLine($"AUDIO.XR{episode}: {bank.Count} samples");
        for (int id = 1; id <= Snd.Max; id++)
        {
            if (!bank.TryGet(id, out var pcm)) continue;
            double secs = (double)pcm.Length / SoundEngine.SampleRate;
            Console.WriteLine($"{id,3}  {NameOf(id),-12} {pcm.Length,6} bytes  {secs:F2} s @ {SoundEngine.SampleRate} Hz  stored rate {bank.StoredRate(id)} Hz");
        }
        return 0;
    }

    public static int Play(int id, int episode, Func<string>? findAssetsDir = null)
    {
        var bank = LoadBank(episode, findAssetsDir);
        if (bank is null) return 1;
        if (id < 1 || id > Snd.Max)
        {
            Console.WriteLine($"Invalid sound id {id} (valid: 1-{Snd.Max}).");
            return 1;
        }
        if (!bank.TryGet(id, out var pcm))
        {
            Console.WriteLine($"Sound {id} is empty in AUDIO.XR{episode}.");
            return 1;
        }
        var engine = new SoundEngine(bank);
        using var output = AudioOutput.TryOpen(new AudioMixer(engine));
        if (output is null)
        {
            Console.WriteLine("No audio device available; cannot play.");
            return 1;
        }
        Console.WriteLine($"Playing {id} ({NameOf(id)}), {pcm.Length} bytes, episode {episode}");
        if (!Start(engine, id))
        {
            Console.WriteLine($"Sound {id} did not start.");
            return 1;
        }
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (engine.IsPlaying && sw.ElapsedMilliseconds < TimeoutMs) Thread.Sleep(10);
        Thread.Sleep(TailMs);
        return 0;
    }

    /// <summary>Queues the sample (priority 1) and reports whether the engine is now playing it.</summary>
    public static bool Start(SoundEngine engine, int id)
    {
        engine.Play(1, id);
        return engine.IsPlaying;
    }

    /// <summary>Parses the optional episode argument (default 1); false on non-numeric input.</summary>
    public static bool TryParseArgs(string[] args, int firstIndex, out int episode)
    {
        episode = 1;
        return args.Length <= firstIndex || int.TryParse(args[firstIndex], out episode);
    }
}

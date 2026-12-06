using System.Diagnostics;
using Xunit;
using Xunit.Abstractions;
using XargonNET.Assets;
using XargonNET.Audio;

namespace XargonNET.Tests;

public class MusicHeadroomTests
{
    private readonly ITestOutputHelper _out;

    public MusicHeadroomTests(ITestOutputHelper output) => _out = output;

    private static IEnumerable<(int Episode, string Name, string Path)> RealSongs(string dir)
    {
        for (int ep = 1; ep <= 3; ep++)
        {
            foreach (var file in Directory.EnumerateFiles(dir, $"SONG_*.XR{ep}").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                string name = Path.GetFileNameWithoutExtension(file).Substring(5);
                yield return (ep, name, file);
            }
        }
        string? d = AssetFolder.FindFile(dir, "SONG_D.XR0");
        if (d is not null) yield return (0, "D", d);
    }

    [AssetFact]
    public void MusicPlusLoudestEffectClipReport()
    {
        string dir = AssetSet.FindAssetsDir();
        var songs = RealSongs(dir).ToList();
        if (songs.Count == 0) return;

        long totalClipped = 0;
        var failing = new List<string>();
        foreach (var (episode, name, path) in songs)
        {
            string? audio = AssetFolder.FindFile(dir, $"AUDIO.XR{Math.Max(1, episode)}");
            if (audio is null) continue;
            var bank = SampleBank.Load(audio);
            var engine = new SoundEngine(bank);
            var song = CmfSong.Load(path)!;
            var mixer = new AudioMixer(engine) { Music = new MusicSource(song, loop: true) };

            var buf = new short[2048];
            int chunks = 8 * SoundEngine.OutputRate / (buf.Length / 2);
            int next = 1;
            long clipped = 0;
            int peak = 0;
            for (int c = 0; c < chunks; c++)
            {
                if (!engine.IsPlaying)
                {
                    for (int tries = 0; tries < Snd.Max && !engine.IsPlaying; tries++)
                    {
                        engine.Play(0, next);
                        next = next % Snd.Max + 1;
                    }
                }
                mixer.Render(buf);
                foreach (short v in buf)
                {
                    if (v == short.MinValue || v == short.MaxValue) clipped++;
                    peak = Math.Max(peak, Math.Abs((int)v));
                }
            }
            _out.WriteLine($"episode {episode} song {name}: peak {peak}, clipped {clipped}");
            if (clipped > 0) failing.Add($"episode {episode} song {name}: {clipped}");
            totalClipped += clipped;
        }
        // REPORT-ONLY measurement, asserts nothing: every real song clips when a full-scale effect plays back-to-back over it
        // (8 s per song). The AudioMixer gain decision is pending with the user; the mixer is deliberately not changed here.
        _out.WriteLine($"songs that clip: {failing.Count} of {songs.Count}; total clipped values {totalClipped}");
    }

    [AssetFact]
    public void LargestSongLoadsQuickly()
    {
        string dir = AssetSet.FindAssetsDir();
        var songs = RealSongs(dir).ToList();
        if (songs.Count == 0) return;
        var (episode, name, path) = songs.OrderByDescending(s => new FileInfo(s.Path).Length).First();
        _ = SongLibrary.TryLoad(dir, name, episode); // warm up the JIT
        var sw = Stopwatch.StartNew();
        var song = SongLibrary.TryLoad(dir, name, episode);
        var source = song is null ? null : new MusicSource(song, loop: true);
        sw.Stop();
        Assert.NotNull(source);
        _out.WriteLine($"largest song episode {episode} {name} ({new FileInfo(path).Length} bytes): load + source in {sw.Elapsed.TotalMilliseconds:F2} ms");
    }
}

using System.Numerics;
using Xunit;
using XargonNET.Assets;
using XargonNET.Audio;

namespace XargonNET.Tests;

public class MusicSourceTests
{
    // Loud, instant-attack, sustained (EG type bit 0x20), instant sustain, fast release (15): FM, modulator silent.
    private static readonly byte[] Loud = [0x21, 0x21, 0x3F, 0x00, 0xF0, 0xF0, 0x0F, 0x0F, 0x00, 0x00, 0x00, 0, 0, 0, 0, 0];

    // Fast attack, decays to silence in about a second, instant release: only a restarted envelope sounds again.
    private static readonly byte[] Pluck = [0x01, 0x01, 0x3F, 0x00, 0xFA, 0xFA, 0xF5, 0xF5, 0x00, 0x00, 0x00, 0, 0, 0, 0, 0];

    // Both operators audible and decaying, so the drum tests hear whether the envelope restarted.
    private static readonly byte[] DrumPluck = [0x01, 0x01, 0x00, 0x00, 0xFA, 0xFA, 0xF5, 0xF5, 0x00, 0x00, 0x00, 0, 0, 0, 0, 0];

    private static string Assets => AssetSet.FindAssetsDir();

    private static CmfSong LoadReal(string name)
    {
        string path = Directory.EnumerateFiles(Assets).First(p => string.Equals(Path.GetFileName(p), name, StringComparison.OrdinalIgnoreCase));
        return CmfSong.Load(path) ?? throw new InvalidOperationException(name + " did not load");
    }

    private static List<string> AllSongs() =>
        Directory.EnumerateFiles(Assets)
            .Where(p => System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(p).ToUpperInvariant(), @"^SONG_[0-9D]+\.XR[0-3]$"))
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>A synthetic song: (tick, status, d1, d2) events in tick order, then end-of-track at endTick.</summary>
    private static CmfSong Synth(long endTick, IEnumerable<(long Tick, byte Status, byte D1, byte D2)> events, int tempo = 120, int tpq = 48, int clock = 96)
    {
        var music = new List<byte>();
        void Vlq(long v)
        {
            var parts = new Stack<byte>();
            parts.Push((byte)(v & 0x7F));
            for (v >>= 7; v > 0; v >>= 7) parts.Push((byte)(v & 0x7F | 0x80));
            music.AddRange(parts);
        }
        long last = 0;
        foreach (var e in events)
        {
            Vlq(e.Tick - last); last = e.Tick;
            music.Add(e.Status); music.Add(e.D1);
            if ((e.Status & 0xF0) != 0xC0) music.Add(e.D2);
        }
        Vlq(endTick - last);
        music.AddRange([0xFF, 0x2F, 0x00]);

        var d = new byte[0x2A + 48 + music.Count];
        "CTMF"u8.CopyTo(d);
        d[4] = 1; d[5] = 1;
        void W(int o, int v) { d[o] = (byte)v; d[o + 1] = (byte)(v >> 8); }
        W(6, 0x2A); W(8, 0x2A + 48); W(10, tpq); W(12, clock); W(0x24, 3); W(0x26, tempo);
        Loud.CopyTo(d, 0x2A);
        Pluck.CopyTo(d, 0x2A + 16);
        DrumPluck.CopyTo(d, 0x2A + 32);
        music.CopyTo(d, 0x2A + 48);
        Assert.True(CmfSong.TryParse(d, out var song, out var err), err);
        return song;
    }

    private static (long, byte, byte, byte) On(long tick, int ch, int note) => (tick, (byte)(0x90 | ch), (byte)note, (byte)127);
    private static (long, byte, byte, byte) Off(long tick, int ch, int note) => (tick, (byte)(0x80 | ch), (byte)note, (byte)0);

    private static short[] RenderAll(MusicSource s, int frames, int chunkFrames)
    {
        var all = new short[frames * 2];
        for (int pos = 0; pos < frames; pos += chunkFrames)
        {
            int n = Math.Min(chunkFrames, frames - pos);
            Assert.Equal(n, s.Render(all.AsSpan(pos * 2, n * 2)));
        }
        return all;
    }

    private static int Peak(ReadOnlySpan<short> stereo, int from, int to)
    {
        int peak = 0;
        for (int i = from * 2; i < to * 2; i++) peak = Math.Max(peak, Math.Abs((int)stereo[i]));
        return peak;
    }

    // ---- exact timing ----

    [Fact]
    public void EventSampleIsAnExactFloorOfTheRationalTime()
    {
        var song = Synth(10, [On(0, 0, 60)], clock: 94); // 48000 / 94 = 510.64 samples per tick
        Assert.Equal(0, MusicSource.EventSample(song, 0));
        Assert.Equal(510, MusicSource.EventSample(song, 1));
        Assert.Equal(1021, MusicSource.EventSample(song, 2)); // 1021.28: floor
        foreach (long tick in new long[] { 3, 7, 1000, 123_456_789, 1L << 40, (1L << 50) + 12345 })
            Assert.Equal((long)(tick * (BigInteger)48000 / 94), MusicSource.EventSample(song, tick));
        var real = Synth(10, [On(0, 0, 60)]);
        Assert.Equal(500, MusicSource.EventSample(real, 1)); // 96 ticks per second = 500 samples per tick
        Assert.Equal(48000, MusicSource.EventSample(real, 96));
    }

    [Fact]
    public void TickTimeUsesTheClockNotTempoTimesTicksPerQuarter()
    {
        // old formula would give tick * 2,880,000 / (100 * 48) = 600 samples per tick; the clock says 500
        var song = Synth(10, [On(0, 0, 60)], tempo: 100, tpq: 48, clock: 96);
        foreach (long tick in new long[] { 1, 2, 7, 96, 1000, 123_457 })
        {
            Assert.Equal(tick * 48000 / 96, MusicSource.EventSample(song, tick));
            Assert.NotEqual(tick * 2_880_000 / (100 * 48), MusicSource.EventSample(song, tick));
        }
        Assert.Equal(10 * 500, new MusicSource(song).LoopLengthSamples);
    }

    [Fact]
    public void ClockDifferingFromTempoTimesTpqGivesTickTimesFourHundred()
    {
        // clock 120 = 400 samples per tick; Tempo * TPQ / 60 would be 96
        var song = Synth(20, [On(3, 0, 69), Off(9, 0, 69)], clock: 120);
        Assert.Equal(1200, MusicSource.EventSample(song, 3));
        Assert.Equal(3600, MusicSource.EventSample(song, 9));
        var s = new MusicSource(song, loop: false);
        Assert.Equal(20 * 400, s.LoopLengthSamples);
        var pcm = RenderAll(s, 8000, 1000);
        Assert.True(Peak(pcm, 0, 1200) <= 2, "silent before tick 3 (sample 1200)");
        Assert.True(Peak(pcm, 1208, 3600) > 500, "note sounds until tick 9 (sample 3600)");
    }

    [Fact]
    public void EventsFireAtTheExactSample()
    {
        var song = Synth(192, [On(96, 0, 69), Off(150, 0, 69)]);
        var s = new MusicSource(song, loop: false);
        var pcm = RenderAll(s, 60000, 4096);
        Assert.True(Peak(pcm, 0, 48000) <= 2, "nothing may sound before the event time");
        int first = -1;
        for (int i = 48000; i < 60000; i++)
            if (Math.Abs((int)pcm[i * 2]) > 32) { first = i; break; }
        Assert.True(first >= 48000, "onset not before the event");
        // measured chip + resampler latency: the event is applied before sample 48000 is generated, the chip
        // reacts within the resampler's one-native-sample lookahead
        Assert.InRange(first - 48000, 0, 8);
        for (int i = 0; i < pcm.Length; i += 2) Assert.Equal(pcm[i], pcm[i + 1]);
    }

    [Fact]
    public void NoDriftOverManyLoops()
    {
        foreach (int clock in new[] { 96, 94, 61, 65535 })
        {
            var song = Synth(10, [On(0, 0, 60)], clock: clock);
            var s = new MusicSource(song);
            long len = (long)(10 * (BigInteger)48000 / clock);
            Assert.Equal(len, s.LoopLengthSamples);
            Assert.Equal(100_000 * len, s.LoopOriginSample(100_000));
            Assert.Equal(len, s.LoopOriginSample(1));
            Assert.Equal(0, s.LoopOriginSample(0));
        }
    }

    [Fact]
    public void LoopsRestartExactlyOnTheLoopLength()
    {
        // a note at tick 5 of a 10-tick song (5000 samples): its onset lands 2500 samples into every loop
        var song = Synth(10, [On(5, 0, 69), Off(8, 0, 69)]);
        var s = new MusicSource(song);
        const int loops = 50;
        var pcm = RenderAll(s, loops * 5000 + 1, 777); // +1: the restart of the 51st loop happens at its first sample
        Assert.Equal(loops, s.LoopCount);
        Assert.Equal(loops * 5000L + 1, s.Position);
        for (int k = 0; k < loops; k++)
        {
            int first = -1;
            for (int i = k * 5000; i < (k + 1) * 5000; i++)
                if (Math.Abs((int)pcm[i * 2]) > 32) { first = i - k * 5000; break; }
            Assert.InRange(first, 2500, 2508);
        }
    }

    [Fact]
    public void LoopLengthFollowsTheClockOfTheSong()
    {
        var song = Synth(10, [On(5, 0, 69), Off(8, 0, 69)], clock: 94);
        var s = new MusicSource(song);
        long len = s.LoopLengthSamples; // floor(10 * 48000 / 94) = 5106
        Assert.Equal(5106, len);
        var pcm = RenderAll(s, (int)(7 * len) + 1, 1000);
        Assert.Equal(7, s.LoopCount);
        for (int k = 0; k < 7; k++)
        {
            long start = k * len, onset = start + MusicSource.EventSample(song, 5);
            Assert.True(Peak(pcm, (int)start + 100, (int)onset) <= 2, "quiet before the event of loop " + k);
            Assert.True(Peak(pcm, (int)onset + 8, (int)onset + 400) > 500, "note of loop " + k);
        }
    }

    [Fact]
    public void LoopRestartLeavesNoStuckNotes()
    {
        // a note keyed at tick 5 and never released: the loop point must silence it (the next loop keys it again at tick 5)
        var song = Synth(10, [On(5, 3, 60)]);
        var s = new MusicSource(song);
        var pcm = RenderAll(s, 5 * 5000, 999);
        for (int k = 0; k < 5; k++)
        {
            int start = k * 5000;
            if (k > 0) Assert.True(Peak(pcm, start + 1500, start + 2400) <= 2, $"stuck note in loop {k}");
            Assert.True(Peak(pcm, start + 2600, start + 4900) > 500, $"note missing in loop {k}");
        }
    }

    // A note or drum that is still held at EndTick and struck again at tick 0 of the next loop must restart its
    // envelope: the chip has to see the key off for a sample between the loop-point Reset and the events at tick 0.
    private static void AssertEveryLoopAttacks(CmfSong song, int loops, int minPeak)
    {
        var s = new MusicSource(song);
        long len = s.LoopLengthSamples;
        var pcm = RenderAll(s, (int)(loops * len) + 1, 1234);
        int first = Peak(pcm, 8, 1500);
        Assert.True(first > minPeak, $"loop 0 peak {first}");
        for (int k = 1; k < loops; k++)
        {
            int peak = Peak(pcm, (int)(k * len) + 8, (int)(k * len) + 1500);
            Assert.True(peak > first * 0.7, $"loop {k}: peak {peak} vs {first} in loop 0");
        }
    }

    [Fact]
    public void LoopedPluckStruckAtTickZeroAttacksInEveryLoop() =>
        AssertEveryLoopAttacks(Synth(10, [(0, 0xC0, 1, 0), On(0, 0, 69)]), 4, 500);

    [Fact]
    public void LoopedSustainedNoteHeldAtEndTickAttacksInEveryLoop() =>
        AssertEveryLoopAttacks(Synth(10, [On(0, 0, 69)]), 4, 500);

    [Fact]
    public void LoopedDrumBitSetAtEndTickAttacksInEveryLoop()
    {
        foreach (int ch in new[] { 11, 12 }) // bass drum, snare
            AssertEveryLoopAttacks(Synth(10, [(0, 0xB0, 103, 1), (0, (byte)(0xC0 | ch), 2, 0), On(0, ch, 40)]), 4, 100);
    }

    [Fact]
    public void LoopRestartDelaysTheFirstEventsByOneSampleWithoutDrift()
    {
        var song = Synth(10, [On(0, 0, 69), On(5, 1, 71)]);
        var s = new MusicSource(song);
        Assert.Equal(5000, s.LoopLengthSamples);
        RenderAll(s, 3 * 5000 + 1, 4096);
        Assert.Equal(3, s.LoopCount);
        Assert.Equal(100_000 * 5000L, s.LoopOriginSample(100_000)); // the length (hence every origin) is unchanged
    }

    [Fact]
    public void HostileSongsAreRejectedAtLoadAndHarmlessInTheSource()
    {
        // clock 1: a tick lasts 1 s, so 24 hours are 86400 ticks; a delta of 98304 is beyond them
        var d = new byte[0x2A + 10];
        "CTMF"u8.CopyTo(d);
        d[4] = 1; d[5] = 1;
        void W(int o, int v) { d[o] = (byte)v; d[o + 1] = (byte)(v >> 8); }
        W(6, 0x2A); W(8, 0x2A); W(10, 1); W(12, 1); W(0x24, 0); W(0x26, 1);
        new byte[] { 0, 0x90, 60, 100, 0x86, 0x80, 0x00, 0xFF, 0x2F, 0x00 }.CopyTo(d, 0x2A); // note, then end-of-track after a delta of 98304
        Assert.False(CmfSong.TryParse(d, out _, out var error));
        Assert.Contains("24 hours", error);
        d[0x2E] = 10; d[0x2F] = 0xFF; d[0x30] = 0x2F; d[0x31] = 0x00; // delta 10 instead: playable
        Assert.True(CmfSong.TryParse(d, out _, out _));

        // a directly constructed hostile song: no exception, no hang, silent and finished, deterministic
        var good = Synth(10, [On(0, 0, 69)], clock: 1);
        foreach (var hostile in new[]
        {
            good.WithEvents(good.Events, 6_700_000_000_000L),
            good.WithEvents([new CmfEvent(long.MaxValue / 2, CmfEventKind.NoteOn, 0, 60, 100)], 10),
            good.WithEvents(good.Events, long.MaxValue),
            good.WithEvents(good.Events, -5),
        })
        {
            var s = new MusicSource(hostile);
            var a = RenderAll(s, 5000, 777);
            Assert.True(s.Finished);
            Assert.All(a, v => Assert.Equal(0, v));
            s.Restart();
            Assert.Equal(a, RenderAll(s, 5000, 5000));
        }
    }

    [Fact]
    public void NonLoopingSongFinishesAfterTheTail()
    {
        var song = Synth(10, [On(0, 0, 60)]); // held to the end tick, then released
        var s = new MusicSource(song, loop: false);
        Assert.False(s.Finished);
        const int end = 5000, total = end + 96000;
        var pcm = RenderAll(s, total - 1, 1000);
        Assert.False(s.Finished);
        Assert.True(Peak(pcm, end - 100, end) > 500);
        Assert.True(Peak(pcm, end + 8, end + 40) > 20, "the release tail is rendered");
        Assert.True(Peak(pcm, total - 3000, total - 1) <= 2, "silent by the end of the tail");
        var last = new short[2];
        Assert.Equal(1, s.Render(last));
        Assert.True(s.Finished);
        var more = new short[64];
        Array.Fill(more, (short)7);
        Assert.Equal(32, s.Render(more));
        Assert.All(more, v => Assert.Equal(0, v));
        Assert.True(s.Finished);
    }

    [Fact]
    public void NonLoopingFinishInsideOneLargeRenderZeroFillsTheRest()
    {
        var song = Synth(10, [On(0, 0, 60), Off(2, 0, 60)]);
        var s = new MusicSource(song, loop: false);
        var buf = new short[2 * 120000 + 1];
        Array.Fill(buf, (short)5);
        Assert.Equal(120000, s.Render(buf));
        Assert.True(s.Finished);
        Assert.Equal(0, buf[^1]); // odd trailing short zeroed
        for (int i = 2 * (5000 + 96000); i < buf.Length; i++) Assert.Equal(0, buf[i]);
        Assert.True(Peak(buf, 600, 1000) > 500);
    }

    [Fact]
    public void StopSilencesAndRestartResumesFromTheStart()
    {
        var song = Synth(192, [On(10, 0, 69), Off(150, 0, 69)]);
        var s = new MusicSource(song);
        var first = RenderAll(s, 8000, 1000);
        Assert.True(Peak(first, 5100, 8000) > 500);
        s.Stop();
        var silent = new short[2000];
        Array.Fill(silent, (short)3);
        Assert.Equal(1000, s.Render(silent));
        Assert.All(silent, v => Assert.Equal(0, v));
        Assert.False(s.Finished);
        s.Restart();
        var again = RenderAll(s, 8000, 333);
        Assert.Equal(first, again); // a restart replays the song from a clean chip: identical output
        s.Stop();
        s.Restart();
        s.Restart();
        Assert.Equal(first, RenderAll(s, 8000, 8000));
    }

    [Fact]
    public void RestartAfterFinishPlaysAgain()
    {
        var song = Synth(10, [On(0, 0, 60), Off(5, 0, 60)]);
        var s = new MusicSource(song, loop: false);
        var a = RenderAll(s, 5000 + 96000, 8192);
        Assert.True(s.Finished);
        s.Restart();
        Assert.False(s.Finished);
        var b = RenderAll(s, 5000 + 96000, 4096);
        Assert.Equal(a, b);
        Assert.True(s.Finished);
    }

    [Fact]
    public void ChunkingDoesNotChangeTheOutput()
    {
        var song = LoadReal("SONG_1.XR1");
        var one = RenderAll(new MusicSource(song), 48000, 48000);
        Assert.True(Peak(one, 0, 48000) > 500);
        foreach (int chunk in new[] { 1, 333, 4096 })
            Assert.Equal(one, RenderAll(new MusicSource(song), 48000, chunk));
    }

    [Fact]
    public void ChunkingDoesNotChangeTheOutputWithRetriggersLoopsAndDrums()
    {
        // same note retriggered every tick (deferred key-ons), drums retriggered, short loops
        var ev = new List<(long, byte, byte, byte)> { (0, 0xB0, 103, 1) };
        for (int t = 0; t < 10; t++)
        {
            ev.Add(On(t, 0, 60));
            ev.Add(On(t, 12, 40)); ev.Add(On(t, 15, 50)); ev.Add(On(t, 11, 36));
            if (t % 3 == 2) ev.Add(Off(t, 12, 40));
        }
        var song = Synth(12, ev);
        var one = RenderAll(new MusicSource(song), 40000, 40000);
        Assert.True(Peak(one, 0, 40000) > 500);
        foreach (int chunk in new[] { 1, 7, 333, 4096 })
            Assert.Equal(one, RenderAll(new MusicSource(song), 40000, chunk));
    }

    [Fact]
    public void RetriggerRestartsTheEnvelopeThroughTheCommitPath()
    {
        // plucked note (decays to silence); the same note again at tick 96 (sample 48000): only a restarted envelope sounds
        var song = Synth(300, [(0, 0xC0, 1, 0), On(0, 0, 69), On(96, 0, 69)]);
        var pcm = RenderAll(new MusicSource(song, loop: false), 60000, 4096);
        int first = Peak(pcm, 0, 2000);
        Assert.True(first > 500, $"first note {first}");
        Assert.True(Peak(pcm, 47000, 47990) < first / 4, "decayed before the retrigger");
        Assert.True(Peak(pcm, 48010, 50000) > first * 0.7, "retriggered note restarts its envelope");
    }

    // ---- real songs ----

    [Fact]
    public void RealSongsProduceSoundAndNoExceptions()
    {
        var files = AllSongs();
        Assert.Equal(41, files.Count);
        var buf = new short[96000 * 2 / 20];
        foreach (var file in files)
        {
            var song = CmfSong.Load(file)!;
            var s = new MusicSource(song);
            double energy = 0; int clipped = 0, peak = 0;
            for (int block = 0; block < 15; block++) // 1.5 seconds
            {
                Assert.Equal(buf.Length / 2, s.Render(buf));
                foreach (short v in buf)
                {
                    energy += (double)v * v;
                    int a = Math.Abs((int)v);
                    if (a >= 32767) clipped++;
                    if (a > peak) peak = a;
                }
            }
            string name = Path.GetFileName(file);
            Assert.True(energy > 1e6, $"{name}: energy {energy}");
            Assert.Equal(0, clipped);
            // measured: loudest song peaks at 26793 (before the mixer's halving); 30000 leaves headroom for nothing but a bug
            Assert.True(peak < 30000, $"{name}: peak {peak}");
        }
    }

    private static bool HasRhythm(CmfSong song) =>
        song.Events.Any(e => e.Kind == CmfEventKind.Controller && e.Data1 == 103 && e.Data2 > 0);

    [Fact]
    public void DrumsAreAudibleInSongsWithRhythmMode()
    {
        int checkedSongs = 0;
        var seen = new HashSet<(int, long, int)>();
        foreach (var file in AllSongs())
        {
            var song = CmfSong.Load(file)!;
            if (!HasRhythm(song) || !seen.Add((song.Events.Count, song.EndTick, song.Events[^1].Data1))) continue; // several songs are shipped twice
            var firstDrum = song.Events.FirstOrDefault(e => e.Kind == CmfEventKind.NoteOn && e.Channel >= 11);
            if (firstDrum == default) continue;
            checkedSongs++;
            // drum-only song: melodic notes dropped, everything shifted so that the first drum is at tick 0
            long shift = firstDrum.Tick;
            var drums = song.Events.Where(e => e.Kind != CmfEventKind.NoteOn && e.Kind != CmfEventKind.NoteOff || e.Channel >= 11)
                .Select(e => e with { Tick = Math.Max(0, e.Tick - shift) }).ToList();
            var drumSong = song.WithEvents(drums, Math.Max(1, song.EndTick - shift));
            var pcm = RenderAll(new MusicSource(drumSong), 48000, 8192);
            double energy = 0;
            for (int i = 0; i < pcm.Length; i += 2) energy += (double)pcm[i] * pcm[i];
            double rms = Math.Sqrt(energy / 48000);
            Assert.True(rms > 30, $"{Path.GetFileName(file)}: drum RMS {rms}");
        }
        Assert.True(checkedSongs > 0, "no song with rhythm mode found");
    }

    // ---- real-time behaviour ----

    [Fact]
    public void RenderIsAllocationFreeInSteadyState()
    {
        var ev = new List<(long, byte, byte, byte)> { (0, 0xB0, 103, 1) };
        for (int t = 0; t < 10; t++) { ev.Add(On(t, 0, 60 + t)); ev.Add(On(t, 12, 40)); ev.Add(On(t, 0, 60 + t)); }
        var synth = new MusicSource(Synth(12, ev));
        var real = new MusicSource(LoadReal("SONG_1.XR1"));
        var buf = new short[1024];
        foreach (var s in new[] { synth, real })
        {
            for (int i = 0; i < 200; i++) s.Render(buf); // warm up (JIT, first-use)
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 400; i++) s.Render(buf); // crosses many loop points for the synthetic song
            Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        Assert.True(synth.LoopCount > 5);
    }

    [Fact]
    public void ConcurrentRestartStopAndRenderIsSafe()
    {
        var s = new MusicSource(LoadReal("SONG_1.XR1"));
        using var cts = new CancellationTokenSource();
        var errors = new List<Exception>();
        var renderer = new Thread(() =>
        {
            var buf = new short[2048];
            try { while (!cts.IsCancellationRequested) s.Render(buf); }
            catch (Exception e) { lock (errors) errors.Add(e); }
        });
        var poker = new Thread(() =>
        {
            try
            {
                var rng = new Random(1);
                while (!cts.IsCancellationRequested)
                {
                    switch (rng.Next(3)) { case 0: s.Restart(); break; case 1: s.Stop(); break; default: _ = s.Finished; break; }
                    Thread.Yield();
                }
            }
            catch (Exception e) { lock (errors) errors.Add(e); }
        });
        renderer.Start(); poker.Start();
        Thread.Sleep(1000);
        cts.Cancel();
        Assert.True(renderer.Join(5000) && poker.Join(5000), "threads did not finish within 5 s");
        Assert.Empty(errors);
        s.Restart();
        Assert.True(Peak(RenderAll(s, 48000, 4096), 0, 48000) > 500); // still plays after the storm
    }

    [Fact]
    public void SongIsStoppedAndIsPlayingTrackTheLifecycle()
    {
        var song = Synth(10, [On(0, 0, 60)]);
        var loop = new MusicSource(song);
        Assert.Same(song, loop.Song);
        Assert.False(loop.IsStopped);
        Assert.True(loop.IsPlaying);
        RenderAll(loop, 120000, 4096);
        Assert.False(loop.Finished);
        Assert.True(loop.IsPlaying);
        loop.Stop();
        Assert.True(loop.IsStopped);
        Assert.False(loop.IsPlaying);
        loop.Restart();
        Assert.False(loop.IsStopped);
        Assert.True(loop.IsPlaying);

        var once = new MusicSource(song, loop: false);
        Assert.True(once.IsPlaying);
        RenderAll(once, 5000 + 96000 + 10, 4096);
        Assert.True(once.Finished);
        Assert.False(once.IsPlaying);
        Assert.False(once.IsStopped);
    }
}

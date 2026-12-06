using System.Security.Cryptography;
using System.Text;
using Xunit;
using XargonNET.Audio;

namespace XargonNET.Tests;

/// <summary>Operator parameters in the order the OPL2 registers hold them.</summary>
public sealed record OpParams(
    int Mult = 1, int Trem = 0, int Vib = 0, int Sus = 1, int Ksr = 0,
    int Ksl = 0, int Tl = 0, int Ar = 15, int Dr = 0, int Sl = 0, int Rr = 0, int Wave = 0)
{
    /// <summary>An operator whose attack rate is 0: its envelope never leaves silence.</summary>
    public static readonly OpParams Mute = new(Ar: 0, Tl: 63);
}

// Test tooling: replays register scripts through the original C for the bit-exact comparison; public (internal causes CS0050).
/// <summary>A register script: writes interleaved with runs of samples. Public so the scratch tooling
/// that compares the port against the C original can reflect over <see cref="All"/>.</summary>
public sealed class Opl2Script
{
    // Modulator register offsets of the nine OPL2 voices; the carrier is the modulator offset + 3.
    public static readonly int[] ModOffsets = [0, 1, 2, 8, 9, 10, 16, 17, 18];

    private readonly List<(bool Wait, int A, int B)> _steps = [];

    public Opl2Script W(int reg, int value) { _steps.Add((false, reg, value)); return this; }
    public Opl2Script Wait(int samples) { _steps.Add((true, samples, 0)); return this; }

    public Opl2Script WaveSelect(bool on) => W(0x01, on ? 0x20 : 0);

    public Opl2Script Op(int offset, OpParams p)
    {
        W(0x20 + offset, (p.Trem << 7) | (p.Vib << 6) | (p.Sus << 5) | (p.Ksr << 4) | p.Mult);
        W(0x40 + offset, (p.Ksl << 6) | p.Tl);
        W(0x60 + offset, (p.Ar << 4) | p.Dr);
        W(0x80 + offset, (p.Sl << 4) | p.Rr);
        W(0xE0 + offset, p.Wave);
        return this;
    }

    public Opl2Script Voice(int v, OpParams mod, OpParams car, int feedback = 0, int connection = 0)
    {
        Op(ModOffsets[v], mod);
        Op(ModOffsets[v] + 3, car);
        return W(0xC0 + v, (feedback << 1) | connection);
    }

    public Opl2Script Note(int v, int fnum, int block, bool keyOn)
    {
        W(0xA0 + v, fnum & 0xFF);
        return W(0xB0 + v, (keyOn ? 0x20 : 0) | (block << 2) | (fnum >> 8));
    }

    /// <summary>Runs the script on a fresh chip and returns every sample produced by the waits.</summary>
    public short[] Run()
    {
        var chip = new Opl2Chip();
        var output = new List<short>();
        foreach (var (wait, a, b) in _steps)
        {
            if (!wait) { chip.WriteReg(a, (byte)b); continue; }
            for (int i = 0; i < a; i++) output.Add(chip.NextSample());
        }
        return [.. output];
    }

    public string ToText()
    {
        var sb = new StringBuilder();
        foreach (var (wait, a, b) in _steps)
            sb.Append(wait ? $"S {a}\n" : $"W {a} {b}\n");
        return sb.ToString();
    }

    // ---- scripts shared by the tests and the C comparison ----

    public const int RateHz = Opl2Chip.NativeRate;

    /// <summary>The fnum that gives <paramref name="hz"/> at <paramref name="block"/> (rate * fnum * 2^block / 2^20).</summary>
    public static int FNumFor(double hz, int block) => (int)Math.Round(hz * (1 << 20) / ((double)RateHz * (1 << block)));

    public static double HzFor(int fnum, int block) => (double)fnum * RateHz * (1 << block) / (1 << 20);

    /// <summary>A loud constant-level sine carrier behind a muted modulator (additive, so the modulator is only heard as silence).</summary>
    public static Opl2Script PureTone(int fnum, int block, int wave = 0, bool waveSelect = true, int samples = 49716)
    {
        var s = new Opl2Script();
        if (waveSelect) s.WaveSelect(true);
        s.Voice(0, OpParams.Mute with { Wave = 2 }, new OpParams(Wave: wave), 0, 1);   // the muted modulator uses a waveform that never goes negative
        s.Note(0, fnum, block, true);
        return s.Wait(samples);
    }

    public static Opl2Script Instrument(OpParams mod, OpParams car, int feedback, int connection, int fnum = 580, int block = 4, int samples = 10000)
    {
        var s = new Opl2Script().WaveSelect(true).Voice(0, mod, car, feedback, connection).Note(0, fnum, block, true);
        return s.Wait(samples);
    }

    public static Opl2Script Adsr(OpParams car, int onSamples, int offSamples)
    {
        var s = new Opl2Script().Voice(0, OpParams.Mute, car, 0, 1).Note(0, 580, 4, true).Wait(onSamples);
        return s.Note(0, 580, 4, false).Wait(offSamples);
    }

    public static Opl2Script Ksl(int ksl, int fnum, int block)
    {
        var s = new Opl2Script().Voice(0, OpParams.Mute, new OpParams(Ksl: ksl, Tl: 8), 0, 1).Note(0, fnum, block, true);
        return s.Wait(2000);
    }

    public static Opl2Script Lfo(int op, int bd, int fnum, int block, int samples)
    {
        var s = new Opl2Script().Voice(0, OpParams.Mute, new OpParams(Trem: op & 1, Vib: op >> 1), 0, 1);
        s.W(0xBD, bd).Note(0, fnum, block, true);
        return s.Wait(samples);
    }

    /// <summary>Rhythm mode: only the operators at <paramref name="loudOffsets"/> are audible (the others have attack rate 0); the key bits in <paramref name="bd"/> are set.</summary>
    public static Opl2Script Rhythm(int[] loudOffsets, int bd, int samples = 20000)
    {
        var s = new Opl2Script();
        for (int v = 6; v < 9; v++)
        {
            int m = ModOffsets[v];
            s.Voice(v, loudOffsets.Contains(m) ? new OpParams() : OpParams.Mute, loudOffsets.Contains(m + 3) ? new OpParams() : OpParams.Mute, 0, 0);
            s.Note(v, 300 + 40 * v, 3, false);
        }
        s.W(0xBD, 0x20 | bd);
        return s.Wait(samples);
    }

    public static Opl2Script Golden()
    {
        var s = new Opl2Script().WaveSelect(true).W(0x08, 0x40);
        uint rng = 12345;
        int Next(int n) { rng = rng * 1664525u + 1013904223u; return (int)((rng >> 16) % (uint)n); }
        for (int v = 0; v < 9; v++)
        {
            s.Voice(v,
                new OpParams(Mult: Next(8), Trem: Next(2), Vib: Next(2), Sus: Next(2), Ksr: Next(2), Ksl: Next(4), Tl: 8 + Next(30), Ar: 6 + Next(10), Dr: 2 + Next(8), Sl: Next(12), Rr: 2 + Next(10), Wave: Next(4)),
                new OpParams(Mult: 1 + Next(3), Trem: Next(2), Vib: Next(2), Sus: Next(2), Ksr: Next(2), Ksl: Next(4), Tl: Next(10), Ar: 8 + Next(8), Dr: 2 + Next(8), Sl: Next(10), Rr: 2 + Next(10), Wave: Next(4)),
                Next(8), Next(2));
        }
        s.W(0xBD, 0xC0);
        for (int step = 0; step < 38; step++)
        {
            int v = step % 9;
            s.Note(v, 200 + Next(600), 1 + Next(6), true).Wait(2500);
            if (step % 3 == 2) s.Note((step + 3) % 9, 400, 3, false);
            if (step == 12) s.W(0xBD, 0xE0 | 0x1F);   // switch to rhythm mode with every drum keyed
            if (step == 16) s.W(0xBD, 0xA0 | 0x15);
        }
        return s.Wait(4000);
    }

    /// <summary>Rhythm mode with all five drums audible (hi-hat, snare and cymbal depend on the noise generator) and shifting key patterns.</summary>
    public static Opl2Script RhythmGolden()
    {
        var s = new Opl2Script().WaveSelect(true);
        for (int v = 6; v < 9; v++)
            s.Voice(v, new OpParams(Mult: 1 + v % 3, Ar: 12, Dr: 4 + v % 3, Sl: 5, Rr: 6, Sus: v % 2, Wave: v % 4, Tl: 4),
                       new OpParams(Mult: 2 - v % 2, Ar: 13, Dr: 5, Sl: 4, Rr: 7, Sus: 0, Wave: (v + 1) % 4, Tl: 2), v % 2, v % 2);
        s.Note(6, 340, 3, false).Note(7, 480, 4, false).Note(8, 410, 3, false);
        s.W(0xBD, 0xE0);
        foreach (int keys in new[] { 0x10, 0x00, 0x08, 0x00, 0x04, 0x01, 0x03, 0x00, 0x1F, 0x0A, 0x15, 0x00, 0x02, 0x09 })
        {
            s.W(0xBD, 0xE0 | keys).Wait(2400);
            s.W(0xBD, 0xE0).Wait(800);
        }
        return s.Wait(2000);
    }

    public static IEnumerable<KeyValuePair<string, Opl2Script>> All()
    {
        yield return new("silent_reset", new Opl2Script().Wait(10000));
        yield return new("silent_keyoff", new Opl2Script().Voice(0, new OpParams(), new OpParams()).Note(0, 580, 4, false).Wait(10000));
        for (int b = 0; b < 8; b += 2)
            yield return new($"tone_b{b}", PureTone(FNumFor(220 * (1 << (b / 2)), b), b, samples: 10000));
        for (int w = 0; w < 4; w++)
            yield return new($"wave{w}", PureTone(580, 4, w, samples: 10000));
        yield return new("wave1_nowse", PureTone(580, 4, 1, false, 10000));
        for (int fb = 0; fb < 8; fb += 7)
            for (int c = 0; c < 2; c++)
                yield return new($"fb{fb}_c{c}", Instrument(new OpParams(Mult: 2), new OpParams(), fb, c));
        yield return new("adsr", Adsr(new OpParams(Ar: 6, Dr: 7, Sl: 6, Rr: 7, Sus: 1), 12000, 8000));
        yield return new("adsr_nosus", Adsr(new OpParams(Ar: 6, Dr: 7, Sl: 6, Rr: 7, Sus: 0), 12000, 8000));
        yield return new("sl15", Adsr(new OpParams(Ar: 15, Dr: 11, Sl: 15, Sus: 1), 30000, 100));
        yield return new("sl14", Adsr(new OpParams(Ar: 15, Dr: 11, Sl: 14, Sus: 1), 30000, 100));
        yield return new("adsr_ksr", Adsr(new OpParams(Ar: 5, Dr: 5, Sl: 3, Rr: 4, Sus: 0, Ksr: 1), 12000, 8000));
        for (int k = 0; k < 4; k++)
        {
            yield return new($"ksl{k}_high", Ksl(k, 900, 7));
            yield return new($"ksl{k}_low", Ksl(k, 40, 0));
        }
        for (int op = 0; op < 4; op++)
            for (int bd = 0; bd < 256; bd += 0x40)
                yield return new($"lfo_op{op}_bd{bd:X2}", Lfo(op, bd, 1000, 7, 30000));
        foreach (int off in new[] { 0x10, 0x11, 0x12, 0x13, 0x14, 0x15 })
            for (int bd = 0; bd < 32; bd++)
                yield return new($"rhythm_op{off}_bd{bd:X2}", Rhythm([off], bd, 6000));
        for (int bd = 0; bd < 32; bd += 3)
            yield return new($"rhythm_all_bd{bd:X2}", Rhythm([0x10, 0x11, 0x12, 0x13, 0x14, 0x15], bd, 6000));
        yield return new("golden", Golden());
        yield return new("rhythm_golden", RhythmGolden());
    }
}

public class Opl2ChipTests
{
    private static short[] Run(Opl2Script s) => s.Run();

    private static int Peak(short[] s, int from = 0, int count = -1)
    {
        if (count < 0) count = s.Length - from;
        int p = 0;
        for (int i = from; i < from + count; i++) p = Math.Max(p, Math.Abs((int)s[i]));
        return p;
    }

    private static double Rms(short[] s, int from, int count)
    {
        double sum = 0;
        for (int i = from; i < from + count; i++) sum += (double)s[i] * s[i];
        return Math.Sqrt(sum / count);
    }

    /// <summary>Rising zero crossings (negative to non-negative) in [from, to).</summary>
    private static int RisingCrossings(short[] s, int from, int to, out int first, out int last)
    {
        int n = 0; first = -1; last = -1;
        for (int i = Math.Max(from, 1); i < to; i++)
        {
            if (s[i - 1] < 0 && s[i] >= 0)
            {
                if (first < 0) first = i;
                last = i;
                n++;
            }
        }
        return n;
    }

    // The silent half of the OPL waveforms is the ones-complement "-1" of a muted negative half-wave,
    // so "silent" here means within a few LSB, never an audible level.
    private const int SilentPeak = 16;

    [Fact]
    public void SilentUntilKeyOn()
    {
        Assert.All(Run(new Opl2Script().Wait(5000)), x => Assert.Equal(0, x));

        // Envelopes, levels and a frequency programmed but never keyed on.
        var keyedOff = new Opl2Script().Voice(0, new OpParams(), new OpParams(), 3, 0).Note(0, 580, 4, false).Wait(20000);
        Assert.True(Peak(Run(keyedOff)) <= SilentPeak);

        // ... and the same voice sounds once keyed.
        var keyedOn = new Opl2Script().Voice(0, new OpParams(), new OpParams(), 3, 0).Note(0, 580, 4, true).Wait(20000);
        Assert.True(Peak(Run(keyedOn)) > 1000);
    }

    [Fact]
    public void KeyOnProducesSignalAndKeyOffDecays()
    {
        var car = new OpParams(Ar: 8, Dr: 0, Sl: 0, Rr: 8, Sus: 1);
        var s = Run(Opl2Script.Adsr(car, 16000, 20000));
        double early = Rms(s, 0, 200), loud = Rms(s, 14000, 2000), tail = Rms(s, 16000 + 18000, 2000);
        Assert.True(early < loud / 4, $"attack should rise: {early} vs {loud}");
        Assert.True(loud > 1000);
        Assert.True(tail < loud / 50, $"release should decay: {tail} vs {loud}");
    }

    [Theory]
    [InlineData(4, 440.0)]
    [InlineData(3, 300.0)]
    [InlineData(5, 880.0)]
    [InlineData(1, 90.0)]
    [InlineData(6, 2000.0)]
    public void FrequencyMatchesFNumberAndBlock(int block, double hz)
    {
        int fnum = Opl2Script.FNumFor(hz, block);
        Assert.InRange(fnum, 1, 1023);
        double expected = Opl2Script.HzFor(fnum, block);
        var s = Run(Opl2Script.PureTone(fnum, block));
        int n = RisingCrossings(s, 2000, s.Length, out int first, out int last);
        double measured = (n - 1) * (double)Opl2Chip.NativeRate / (last - first);
        Assert.InRange(Math.Abs(measured - expected) / expected, 0, 0.005);
        Assert.InRange(Math.Abs(expected - hz) / hz, 0, 0.01);   // the fnum really targets the requested note
    }

    [Fact]
    public void WaveSelectIgnoredUntilEnabled()
    {
        var sine = Run(Opl2Script.PureTone(580, 4, 0, true, 8000));
        var sineDisabled = Run(Opl2Script.PureTone(580, 4, 0, false, 8000));
        var halfDisabled = Run(Opl2Script.PureTone(580, 4, 1, false, 8000));
        var halfEnabled = Run(Opl2Script.PureTone(580, 4, 1, true, 8000));
        Assert.Equal(sineDisabled, halfDisabled);              // waveform 1 is plain sine while bit 5 of register 1 is clear
        Assert.Contains(sine, x => x < -1000);
        Assert.NotEqual(sine, halfEnabled);
        Assert.All(halfEnabled, x => Assert.True(x >= 0));     // a half-wave has no negative samples
    }

    [Fact]
    public void WaveSelectCanBeSwitchedOffAgain()
    {
        var s = new Opl2Script().WaveSelect(true).Voice(0, OpParams.Mute with { Wave = 2 }, new OpParams(Wave: 1), 0, 1).Note(0, 580, 4, true)
            .Wait(2000).WaveSelect(false).Wait(4000);
        var r = Run(s);
        Assert.All(r.AsSpan(0, 2000).ToArray(), x => Assert.True(x >= 0));
        Assert.Contains(r.AsSpan(3000, 3000).ToArray(), x => x < -1000);
    }

    // Number of separate runs where the sample is above half of the peak.
    private static int Humps(short[] s, int from, int to)
    {
        int half = Peak(s, from, to - from) / 2, n = 0;
        bool inside = false;
        for (int i = from; i < to; i++)
        {
            bool hi = s[i] > half;
            if (hi && !inside) n++;
            inside = hi;
        }
        return n;
    }

    [Fact]
    public void AllFourWaveformsHaveTheirShape()
    {
        // 580 at block 4 is 440 Hz (about 113 samples per period): one second holds about 440 periods.
        var sine = Run(Opl2Script.PureTone(580, 4, 0));
        var half = Run(Opl2Script.PureTone(580, 4, 1));
        var abs = Run(Opl2Script.PureTone(580, 4, 2));
        var pulse = Run(Opl2Script.PureTone(580, 4, 3));
        int len = sine.Length;
        double Zeros(short[] x) => x.Count(v => v == 0) / (double)x.Length;

        // Sine: symmetric, both polarities, one hump of each sign per period (positive humps counted via crossings).
        Assert.True(Peak(sine) > 3000);
        Assert.InRange(Math.Abs(sine.Max() + sine.Min()), 0, 4);
        Assert.InRange(RisingCrossings(sine, 0, len, out _, out _), 438, 441);

        // Half sine: no negatives, silent for half of each period.
        Assert.True(half.Min() >= 0);
        Assert.InRange(Zeros(half), 0.45, 0.55);

        // Absolute sine: no negatives, hardly any silence, twice as many humps as the sine.
        Assert.True(abs.Min() >= 0);
        Assert.True(Zeros(abs) < 0.03);
        Assert.InRange(Humps(abs, 2000, len) / (double)Humps(sine, 2000, len), 1.95, 2.05);

        // Pulse sine: no negatives, silent for half of each period, two pulses per period.
        Assert.True(pulse.Min() >= 0);
        Assert.InRange(Zeros(pulse), 0.45, 0.55);
        Assert.InRange(Humps(pulse, 2000, len) / (double)Humps(half, 2000, len), 1.95, 2.05);

        // Each pulse is a rising quarter sine that is cut off at its peak.
        int p = 3000;
        while (pulse[p] != 0) p++;
        while (pulse[p] == 0) p++;                       // start of a pulse
        int prev = -1;
        for (; pulse[p] != 0; p++) { Assert.True(pulse[p] >= prev); prev = pulse[p]; }
        Assert.True(prev > 0.95 * Peak(pulse));

        // The four streams are all different.
        Assert.NotEqual(sine, half); Assert.NotEqual(half, abs); Assert.NotEqual(abs, pulse); Assert.NotEqual(half, pulse);
    }

    [Fact]
    public void FeedbackChangesTheSpectrum()
    {
        var mod = new OpParams(Mult: 2);
        var plain = Run(Opl2Script.Instrument(mod, new OpParams(), 0, 0));
        var fb7 = Run(Opl2Script.Instrument(mod, new OpParams(), 7, 0));
        Assert.NotEqual(plain, fb7);
        // Heard on its own (additive, muted carrier), the modulator with strong feedback is much rougher: more energy in the harmonics.
        var tone0 = Run(Opl2Script.Instrument(mod, OpParams.Mute, 0, 1));
        var tone7 = Run(Opl2Script.Instrument(mod, OpParams.Mute, 7, 1));
        double Roughness(short[] x) { double d = 0, e = 0; for (int i = 1; i < x.Length; i++) { d += Math.Abs(x[i] - x[i - 1]); e += Math.Abs((int)x[i]); } return d / e; }
        Assert.True(Roughness(tone7) > Roughness(tone0) * 1.3, $"{Roughness(tone7)} vs {Roughness(tone0)}");
        // Feedback levels are distinct steps.
        var seen = new HashSet<string>();
        for (int fb = 0; fb < 8; fb++)
            seen.Add(Convert.ToHexString(SHA256.HashData(System.Runtime.InteropServices.MemoryMarshal.AsBytes(Run(Opl2Script.Instrument(mod, OpParams.Mute, fb, 1)).AsSpan()))));
        Assert.Equal(8, seen.Count);
    }

    [Fact]
    public void ConnectionModesDiffer()
    {
        var mod = new OpParams(Mult: 3);
        var fm = Run(Opl2Script.Instrument(mod, new OpParams(), 0, 0));
        var add = Run(Opl2Script.Instrument(mod, new OpParams(), 0, 1));
        Assert.NotEqual(fm, add);
        // Additive output is the plain sum of two tones: its peak is above either tone alone.
        var carrierOnly = Run(Opl2Script.Instrument(OpParams.Mute, new OpParams(), 0, 1));
        Assert.True(Peak(add) > Peak(carrierOnly) * 1.1);
        // FM output with a muted modulator is the plain carrier, i.e. the same as additive with a muted modulator.
        var fmMuted = Run(Opl2Script.Instrument(OpParams.Mute, new OpParams(), 0, 0));
        Assert.True(Peak(fmMuted) > 3000);
        Assert.InRange(RisingCrossings(fmMuted, 0, fmMuted.Length, out _, out _), 87, 90);
    }

    private static int[] BlockPeaks(short[] s, int block)
    {
        var r = new int[s.Length / block];
        for (int i = 0; i < r.Length; i++) r[i] = Peak(s, i * block, block);
        return r;
    }

    [Fact]
    public void AttackDecaySustainOrder()
    {
        const int Block = 226;                     // two periods of the 440 Hz tone, so a window peak does not depend on the phase
        var car = new OpParams(Ar: 6, Dr: 7, Sl: 6, Rr: 7, Sus: 1);
        var s = Run(Opl2Script.Adsr(car, 12000, 8000));
        var peaks = BlockPeaks(s, Block);
        int top = Array.IndexOf(peaks, peaks.Take(12000 / Block).Max());

        // Attack: rises from near-silence to the peak, without ever dipping on the way.
        Assert.True(peaks[0] < peaks[top] / 8);
        for (int i = 1; i <= top; i++) Assert.True(peaks[i] >= peaks[i - 1] - 2, $"block {i}");
        // Decay: falls after the peak to the sustain level (6 steps of 3 dB is 18 dB: about an eighth) and then holds with sustain mode on.
        int tail = 12000 / Block - 1;
        Assert.True(peaks[tail] < peaks[top] * 0.2);
        Assert.True(peaks[tail] > peaks[top] * 0.07);
        Assert.InRange(peaks[tail] / (double)peaks[tail - 20], 0.97, 1.03);
        // Release: falls again after key-off.
        Assert.True(peaks[^2] < peaks[tail] / 5);

        // Without the sustain-mode bit the sustain phase keeps falling at the release rate.
        var noSus = BlockPeaks(Run(Opl2Script.Adsr(car with { Sus = 0 }, 12000, 8000)), Block);
        Assert.True(noSus[tail] < noSus[tail - 20] * 0.7, "sustain stage must fall without the sustain-mode bit");
        Assert.True(noSus[tail] < peaks[tail] * 0.5);

        // The decay stage itself falls monotonically (never rises again after the peak up to the sustain level).
        for (int i = top + 1; i < tail; i++) Assert.True(peaks[i] <= peaks[i - 1] + 2, $"decay block {i}");
    }

    [Fact]
    public void SustainLevelFifteenDecaysToSilence()
    {
        // Sustain level 15 is the quietest step (-93 dB: inaudible), unlike level 14 which holds at -42 dB.
        short[] Play(int sl) => Opl2Script.Adsr(new OpParams(Ar: 15, Dr: 11, Sl: sl, Sus: 1), 30000, 100).Run();
        Assert.True(Peak(Play(15), 20000, 5000) <= 2);   // only the "-1" of the two muted negative half-waves is left
        Assert.InRange(Peak(Play(14), 20000, 5000), 10, 100);
    }

    [Fact]
    public void RatesOrderByRegisterValueAndKeyScaleRate()
    {
        // A larger attack rate is faster; with KSR set a higher note decays faster.
        int RiseTime(int ar)
        {
            var s = Run(Opl2Script.Adsr(new OpParams(Ar: ar), 40000, 100));
            int th = Peak(s, 30000, 1000) / 2;
            return Array.FindIndex(s, x => Math.Abs((int)x) >= th);
        }
        Assert.True(RiseTime(5) > RiseTime(7));
        Assert.True(RiseTime(7) > RiseTime(9));
        Assert.True(RiseTime(9) >= RiseTime(11));

        int DecayTime(int block, int ksr)
        {
            var s = new Opl2Script().Voice(0, OpParams.Mute, new OpParams(Dr: 5, Sl: 12, Sus: 1, Ksr: ksr), 0, 1).Note(0, 580, block, true).Wait(60000).Run();
            var peaks = BlockPeaks(s, 226);
            return Array.FindIndex(peaks, p => p < peaks.Max() / 4);
        }
        Assert.True(DecayTime(1, 1) > DecayTime(7, 1));        // key scale rate: higher block, faster envelope
        Assert.True(DecayTime(1, 0) >= 0);
        Assert.True(DecayTime(1, 0) >= DecayTime(1, 1));
    }

    [Fact]
    public void KeyScaleLevelAttenuatesHighNotes()
    {
        int High(int k) => Peak(Run(Opl2Script.Ksl(k, 900, 7)));
        int Low(int k) => Peak(Run(Opl2Script.Ksl(k, 40, 0)));
        // Opal: level 1 = half, 2 = quarter, 3 = full key-scale attenuation.
        Assert.True(High(0) > High(2) && High(2) > High(1) && High(1) > High(3), $"{High(0)} {High(2)} {High(1)} {High(3)}");
        Assert.True(High(3) < High(0) / 4);
        // The lowest octave is not attenuated at all.
        Assert.Equal(Low(0), Low(1));
        Assert.Equal(Low(0), Low(3));
    }

    [Fact]
    public void NoteSelectBitChangesKeyScaleRate()
    {
        // Register 8 bit 6 picks which fnum bit joins the block in the key-scale number, which sets the envelope speed under KSR.
        short[] Play(int r8) => new Opl2Script().W(0x08, r8).Voice(0, OpParams.Mute, new OpParams(Ar: 6, Dr: 5, Sl: 8, Ksr: 1), 0, 1)
            .Note(0, 0x1FF, 5, true).Wait(6000).Run();
        Assert.NotEqual(Play(0x00), Play(0x40));
    }

    [Fact]
    public void TremoloAndVibratoBitsChangeOutput()
    {
        // Tremolo: the operator bit plus the depth bit of register BD (bit 7).
        var plain = Run(Opl2Script.Lfo(0, 0x00, 1000, 7, 30000));
        var opOnlyShallow = Run(Opl2Script.Lfo(1, 0x00, 1000, 7, 30000));
        var opDeep = Run(Opl2Script.Lfo(1, 0x80, 1000, 7, 30000));
        Assert.NotEqual(plain, opOnlyShallow);
        Assert.NotEqual(opOnlyShallow, opDeep);
        Assert.Equal(plain, Run(Opl2Script.Lfo(0, 0x80, 1000, 7, 30000)));      // depth bit alone, no operator bit: nothing happens

        // Tremolo amplitude is an LFO with a period of 210 steps of 64 samples = 13440 samples.
        const int Win = 4 * 64;
        double Level(short[] s, int at) => Peak(s, at, Win);
        double lo = double.MaxValue, hi = 0;
        for (int at = 1000; at < 1000 + 13440; at += Win) { double l = Level(opDeep, at); lo = Math.Min(lo, l); hi = Math.Max(hi, l); }
        Assert.True(hi > lo * 1.5, $"{hi} vs {lo}");
        Assert.True(Level(opDeep, 6720) < Level(opDeep, 100) * 0.7, "the LFO is at its deepest half a period (105 steps of 64 samples) after the start");
        for (int at = 1000; at < 1000 + 5000; at += 777)
            Assert.InRange(Level(opDeep, at + 13440) / Level(opDeep, at), 0.98, 1.02);

        // Vibrato: operator bit plus the depth bit (bit 6).
        var vPlain = Run(Opl2Script.Lfo(0, 0x00, 1000, 7, 30000));
        var vShallow = Run(Opl2Script.Lfo(2, 0x00, 1000, 7, 30000));
        var vDeep = Run(Opl2Script.Lfo(2, 0x40, 1000, 7, 30000));
        Assert.NotEqual(vPlain, vShallow);
        Assert.NotEqual(vShallow, vDeep);
        Assert.Equal(vPlain, Run(Opl2Script.Lfo(0, 0x40, 1000, 7, 30000)));

        // The vibrato LFO has 8 steps of 1024 samples (0,+1,+2,+1,0,-1,-2,-1 halves of fnum/128): the pitch of window 2 is above window 6
        // and the pattern repeats every 8192 samples.
        double Pitch(short[] s, int win)
        {
            int n = RisingCrossings(s, win * 1024, win * 1024 + 1024, out int f, out int l);
            return (n - 1) / (double)(l - f);
        }
        Assert.True(Pitch(vDeep, 2) > Pitch(vDeep, 4) * 1.003, "window 2 sharp");
        Assert.True(Pitch(vDeep, 6) < Pitch(vDeep, 4) / 1.003, "window 6 flat");
        Assert.InRange(Pitch(vDeep, 10) / Pitch(vDeep, 2), 0.9995, 1.0005);
        Assert.InRange(Pitch(vDeep, 14) / Pitch(vDeep, 6), 0.9995, 1.0005);
        // The sweep is symmetric (+2 then -2 half units) and the odd steps bend half as far as the even ones.
        double up = Pitch(vDeep, 2) - Pitch(vDeep, 4), down = Pitch(vDeep, 4) - Pitch(vDeep, 6);
        Assert.InRange(down / up, 0.75, 1.25);
        foreach (int w in new[] { 1, 3 })
            Assert.InRange((Pitch(vDeep, w) - Pitch(vDeep, 4)) / up, 0.3, 0.7);
        foreach (int w in new[] { 5, 7 })
            Assert.InRange((Pitch(vDeep, 4) - Pitch(vDeep, w)) / up, 0.3, 0.7);
        // The shallow depth bends by half as much.
        double deepBend = Pitch(vDeep, 2) - Pitch(vDeep, 4), shallowBend = Pitch(vShallow, 2) - Pitch(vShallow, 4);
        Assert.InRange(shallowBend / deepBend, 0.3, 0.7);
    }

    [Theory]
    [InlineData(0x10, 0x13)]   // bass drum (bit 4): the carrier of voice 6 is the only one heard in either connection mode
    [InlineData(0x08, 0x14)]   // snare drum
    [InlineData(0x04, 0x12)]   // tom-tom
    [InlineData(0x02, 0x15)]   // cymbal
    [InlineData(0x01, 0x11)]   // hi-hat
    public void RhythmModeKeyBitsGateTheDrums(int bit, int loudOffset)
    {
        // Only that operator is audible; its key bit alone makes sound ...
        Assert.True(Peak(Run(Opl2Script.Rhythm([loudOffset], bit))) > 200, $"bit {bit:X2} must sound");
        // ... and every combination of the five bits that lacks it stays silent.
        for (int bd = 0; bd < 32; bd++)
        {
            if ((bd & bit) != 0) continue;
            Assert.True(Peak(Run(Opl2Script.Rhythm([loudOffset], bd))) <= SilentPeak, $"bits {bd:X2} must not sound");
        }
    }

    [Fact]
    public void BassDrumModulatorIsKeyedByTheBassBit()
    {
        // Voice 6 in rhythm mode is FM: its modulator (slot 12) shapes the carrier, and is keyed by the same bit as the carrier.
        var carrierOnly = Run(Opl2Script.Rhythm([0x13], 0x10));
        var both = Run(Opl2Script.Rhythm([0x10, 0x13], 0x10));
        Assert.NotEqual(carrierOnly, both);
        Assert.True(Peak(both) > 200);
        // With another drum keyed instead, the bass pair stays silent.
        Assert.True(Peak(Run(Opl2Script.Rhythm([0x10, 0x13], 0x0F))) <= SilentPeak);
    }

    [Fact]
    public void RhythmModeBitsNeedRhythmModeEnabled()
    {
        // With bit 5 of register BD clear the five low bits do nothing and voices 6..8 are ordinary voices.
        var s = new Opl2Script().Voice(6, new OpParams(), new OpParams(), 0, 0).Note(6, 580, 4, false).W(0xBD, 0x1F).Wait(8000).Run();
        Assert.True(Peak(s) <= SilentPeak);
        // Switching rhythm mode off again releases the drums.
        var t = new Opl2Script().Voice(6, new OpParams(Rr: 15), new OpParams(Rr: 15), 0, 0).Note(6, 580, 4, false).W(0xBD, 0x3F).Wait(4000)
            .W(0xBD, 0x00).Wait(4000).Run();
        Assert.True(Peak(t, 0, 4000) > 200);
        Assert.True(Peak(t, 6000, 2000) <= SilentPeak);
    }

    [Fact]
    public void RhythmDrumsAreNotJustTheTone()
    {
        // The snare, cymbal and hi-hat take their phase from the noise generator: not periodic like a tone.
        var snare = Run(Opl2Script.Rhythm([0x14], 0x08, 20000));
        var tom = Run(Opl2Script.Rhythm([0x12], 0x04, 20000));
        Assert.True(RisingCrossings(tom, 1000, tom.Length, out _, out _) > 50);
        int distinctSnare = snare.Skip(5000).Distinct().Count();
        Assert.True(distinctSnare > 3);
        Assert.True(snare.Skip(1000).Min() >= short.MinValue);
    }

    [Fact]
    public void ResetIsClean()
    {
        var script = Opl2Script.Golden();
        var fresh = Run(script);
        // Use a chip heavily, drop it, and a new chip must still behave exactly like a fresh one (no shared state).
        var used = new Opl2Chip();
        for (int r = 0; r < 256; r++) used.WriteReg(r, (byte)(r * 7 + 3));
        for (int i = 0; i < 30000; i++) used.NextSample();
        Assert.Equal(fresh, Run(script));
        Assert.All(Run(new Opl2Script().Wait(2000)), x => Assert.Equal(0, x));
    }

    [Fact]
    public void UnsupportedRegistersAreIgnored()
    {
        // Writes to the OPL3 second bank, the timers and holes in the register map must not disturb a playing voice.
        Opl2Script Play(bool junk)
        {
            var s = new Opl2Script().Voice(0, new OpParams(), new OpParams(), 2, 0).Note(0, 580, 4, true).Wait(500);
            if (junk)
                foreach (int r in new[] { 0x00, 0x02, 0x03, 0x04, 0x06, 0x09, 0x1F, 0x26, 0x27, 0x36, 0x38, 0x56, 0x96, 0xB9, 0xBE, 0xC9, 0xD0, 0xF6, 0xFF, 0x100, 0x105, 0x1A0, 0x1B0, 0x1BD, 0x1C0, 0x1E0, 0x120, -1 })
                    s.W(r, 0xFF);
            return s.Wait(5500);
        }
        Assert.Equal(Play(false).Run(), Play(true).Run());
    }

    [Fact]
    public void OutputSaturatesTo16Bits()
    {
        // Nine loud additive voices at the same pitch add up beyond 16 bits and must clip, never wrap.
        var s = new Opl2Script().WaveSelect(true);
        for (int v = 0; v < 9; v++)
            s.Voice(v, new OpParams(), new OpParams(), 0, 1).Note(v, 580, 4, true);
        var r = s.Wait(4000).Run();
        Assert.Contains(r, x => x == short.MaxValue);
        Assert.Contains(r, x => x == short.MinValue);
    }

    [Fact]
    public void DeterministicRhythmGoldenHash()
    {
        var samples = Run(Opl2Script.RhythmGolden());
        Assert.True(Peak(samples) > 2000);
        Assert.Equal("0BB5E9CDAE32795B9099CC704B36A365E758DBEF11C39A70E50DF3570DF896B9", HashOf(samples));
    }

    private static string HashOf(short[] samples)
    {
        byte[] bytes = new byte[samples.Length * 2];
        for (int i = 0; i < samples.Length; i++) { bytes[2 * i] = (byte)samples[i]; bytes[2 * i + 1] = (byte)(samples[i] >> 8); }
        return Convert.ToHexString(SHA256.HashData(bytes));
    }

    [Fact]
    public void DeterministicGoldenHash()
    {
        var samples = Run(Opl2Script.Golden());
        Assert.InRange(samples.Length, 2 * Opl2Chip.NativeRate - 4000, 2 * Opl2Chip.NativeRate + 4000);   // about two seconds; the literal is also the SHA-256 of Opal's own C output for this script
        Assert.Equal("FE46C47C078EF43659EE1439DBF3846DB557DC8A6DAACEF9AEF07C717BFE8A3B", HashOf(samples));
    }

    // ---- self-consistency of the ported ROM tables against the properties of the real ones ----

    [Fact]
    public void LogSineTableMatchesTheRealRomProperties()
    {
        var t = Opl2Tables.LogSin;
        Assert.Equal(256, t.Length);
        Assert.Equal(2137, t[0]);                       // quarter sine starts at the deepest attenuation
        Assert.Equal(0, t[255]);                        // and ends at full level
        for (int i = 1; i < 256; i++) Assert.True(t[i] <= t[i - 1], $"not monotonic at {i}");
        // It is -256*log2(sin(x)): compare to the ideal within a few units (the ROM is rounded).
        for (int i = 0; i < 256; i++)
        {
            double ideal = -Math.Log2(Math.Sin((i + 0.5) * Math.PI / 512)) * 256;
            Assert.InRange(Math.Abs(t[i] - ideal), 0, 6);
        }
    }

    [Fact]
    public void ExponentTableMatchesTheRealRomProperties()
    {
        var t = Opl2Tables.Exponent;
        Assert.Equal(256, t.Length);
        Assert.Equal(0x000, t[0]);
        Assert.Equal(0x3FA, t[255]);
        for (int i = 1; i < 256; i++) Assert.True(t[i] > t[i - 1], $"not increasing at {i}");
        // It is 1024 * (2^(i/256) - 1) rounded, within a unit.
        for (int i = 0; i < 256; i++)
            Assert.InRange(Math.Abs(t[i] - 1024 * (Math.Pow(2, i / 256.0) - 1)), 0, 1.0);
    }

    [Fact]
    public void SmallTablesMatchTheRealChip()
    {
        Assert.Equal(new[] { 1, 2, 4, 6, 8, 10, 12, 14, 16, 18, 20, 20, 24, 24, 30, 30 }, Opl2Tables.MultiplierTimes2.Select(x => (int)x));
        Assert.Equal(new[] { 0, 32, 40, 45, 48, 51, 53, 55, 56, 58, 59, 60, 61, 62, 63, 64 }, Opl2Tables.KeyScaleRom.Select(x => (int)x));
        Assert.Equal(new[] { 4, 0, 2, 4, 3, 1 }, Opl2Tables.RhythmKeyBit.Select(x => (int)x));
    }
}

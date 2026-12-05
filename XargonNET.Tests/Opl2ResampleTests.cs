using System.Security.Cryptography;
using Xunit;
using XargonNET.Audio;

namespace XargonNET.Tests;

public class Opl2ResampleTests
{
    private const int OutputRate = 48000;

    /// <summary>Applies every register write of the script (waits are ignored), so the chip starts in the script's final configuration.</summary>
    private static Opl2Chip ChipWithWrites(Opl2Script script)
    {
        var chip = new Opl2Chip();
        foreach (string line in script.ToText().Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] p = line.Split(' ');
            if (p[0] == "W") chip.WriteReg(int.Parse(p[1]), (byte)int.Parse(p[2]));
        }
        return chip;
    }

    private static Opl2Chip BusyChip() => ChipWithWrites(Opl2Script.Golden());

    private static Opl2Chip ToneChip() => ChipWithWrites(Opl2Script.PureTone(580, 4));   // 440 Hz

    private static short[] Render(Opl2Chip chip, int total, int chunk)
    {
        var all = new short[total];
        for (int at = 0; at < total; at += chunk)
        {
            int n = Math.Min(chunk, total - at);
            Assert.Equal(n, chip.RenderMono48k(all.AsSpan(at, n)));
        }
        return all;
    }

    private static string HashOf(short[] samples)
    {
        byte[] bytes = new byte[samples.Length * 2];
        for (int i = 0; i < samples.Length; i++) { bytes[2 * i] = (byte)samples[i]; bytes[2 * i + 1] = (byte)(samples[i] >> 8); }
        return Convert.ToHexString(SHA256.HashData(bytes));
    }

    [Fact]
    public void ChunkingDoesNotChangeTheOutput()
    {
        short[] whole = Render(BusyChip(), OutputRate, OutputRate);
        Assert.Contains(whole, x => Math.Abs((int)x) > 1000);
        foreach (int chunk in new[] { 1, 7, 480, 4096, 3, 4001, 47999 })
            Assert.True(whole.AsSpan().SequenceEqual(Render(BusyChip(), OutputRate, chunk)), $"chunk {chunk}");
    }

    [Fact]
    public void EmptyRenderChangesNothing()
    {
        var a = BusyChip();
        var b = BusyChip();
        Assert.Equal(0, a.RenderMono48k(Span<short>.Empty));
        Assert.True(Render(a, 1000, 1000).AsSpan().SequenceEqual(Render(b, 1000, 1000)));
    }

    [Fact]
    public void RatioIsExact()
    {
        Assert.Equal(4143, Opl2Chip.NativeRate / 12);   // 49716 / 48000 reduces to 4143 / 4000 (gcd 12)
        Assert.Equal(4000, OutputRate / 12);
        var chip = BusyChip();
        Assert.Equal(0, chip.ResamplerAdvance);
        Span<short> buf = stackalloc short[4000];
        chip.RenderMono48k(buf);
        Assert.Equal(4143, chip.ResamplerAdvance);
        for (int i = 1; i <= 10; i++)
        {
            chip.RenderMono48k(buf);
            Assert.Equal(4143L * (i + 1), chip.ResamplerAdvance);
        }
        // One output sample at a time: after n outputs the position is floor(n * 4143 / 4000).
        var one = BusyChip();
        Span<short> s = stackalloc short[1];
        for (int n = 1; n <= 9000; n++)
        {
            one.RenderMono48k(s);
            Assert.Equal(n * 4143L / 4000, one.ResamplerAdvance);
        }
    }

    [Fact]
    public void MatchesAnIndependentRationalReference()
    {
        // Reference: output k sits at native position k * 4143 / 4000; linear interpolation, rounded half up, from the raw native stream.
        const int Count = 60000;
        int needed = (int)((long)Count * 4143 / 4000) + 2;
        var raw = new short[needed];
        var native = BusyChip();
        for (int i = 0; i < needed; i++) raw[i] = native.NextSample();

        short[] actual = Render(BusyChip(), Count, 480);
        for (int k = 0; k < Count; k++)
        {
            long pos = (long)k * 4143;
            int n = (int)(pos / 4000);
            long f = pos % 4000;
            long num = (long)raw[n] * 4000 + ((long)raw[n + 1] - raw[n]) * f;       // value * 4000
            long expected = (long)Math.Floor((num * 2 + 4000) / 8000.0);              // exact in double for these magnitudes: half up
            Assert.True(expected == actual[k], $"sample {k}: expected {expected}, got {actual[k]}");
        }
    }

    [Fact]
    public void FirstSampleIsTheFirstNativeSample()
    {
        var native = BusyChip();
        short first = native.NextSample();
        var chip = BusyChip();
        Span<short> one = stackalloc short[1];
        chip.RenderMono48k(one);
        Assert.Equal(first, one[0]);
    }

    [Fact]
    public void PitchIsPreserved()
    {
        short[] s = Render(ToneChip(), OutputRate, 4096);
        int n = 0, first = -1, last = -1;
        for (int i = 2000; i < s.Length; i++)
            if (s[i - 1] < 0 && s[i] >= 0) { if (first < 0) first = i; last = i; n++; }
        double measured = (n - 1) * (double)OutputRate / (last - first);
        double expected = Opl2Script.HzFor(580, 4);
        Assert.InRange(expected, 439, 441);
        Assert.InRange(Math.Abs(measured - expected) / expected, 0, 0.005);
    }

    [Fact]
    public void FreshChipIsExactlySilent()
    {
        var chip = new Opl2Chip();
        var buf = new short[5000];
        chip.RenderMono48k(buf);
        Assert.All(buf, x => Assert.Equal(0, x));
    }

    [Fact]
    public void KeyedOffVoiceStaysWithinTheSilenceTolerance()
    {
        var chip = ChipWithWrites(new Opl2Script().Voice(0, new OpParams(), new OpParams(), 3, 0).Note(0, 580, 4, false));
        var buf = new short[20000];
        chip.RenderMono48k(buf);
        Assert.All(buf, x => Assert.InRange((int)x, -16, 16));
    }

    [Fact]
    public void NoAllocationsInSteadyState()
    {
        var chip = BusyChip();
        var buf = new short[480];
        for (int i = 0; i < 20; i++) chip.RenderMono48k(buf);   // warm up
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 200; i++) chip.RenderMono48k(buf);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    [Fact]
    public void DeterministicGoldenHash48k()
    {
        short[] s = Render(BusyChip(), OutputRate, 480);
        Assert.Equal("EE793BF8C002371FC2CB662C21C1B7303BA22ACE254BBB32EC0D43D681F65109", HashOf(s));
    }
}

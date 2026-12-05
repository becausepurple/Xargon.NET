using Xunit;
using System.Diagnostics;
using XargonNET.Audio;

namespace XargonNET.Tests;

public class AudioMixerTests
{
    private sealed class Constant(short value) : IAudioSource
    {
        public short Value = value;
        public int Calls;
        public int Render(Span<short> s)
        {
            Calls++;
            int frames = s.Length / 2;
            s[..(frames * 2)].Fill(Value);
            if ((s.Length & 1) != 0) s[^1] = 0;
            return frames;
        }
    }

    // Deterministic ramp that is a pure function of the buffer index.
    private sealed class Ramp : IAudioSource
    {
        public int Render(Span<short> s)
        {
            for (int i = 0; i < s.Length; i++) s[i] = (short)(i * 37 - 5000);
            return s.Length / 2;
        }
    }

    private sealed class Throwing : IAudioSource
    {
        public int Render(Span<short> s) => throw new InvalidOperationException("boom");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(64)]
    [InlineData(1024)]
    [InlineData(2048)]
    [InlineData(1000)]
    public void NoMusicIsBitIdenticalToEffectsOnly(int length)
    {
        var expected = new short[length];
        new Ramp().Render(expected);
        var actual = new short[length];
        int frames = new AudioMixer(new Ramp()).Render(actual);
        Assert.Equal(length / 2, frames);
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void NoMusicWithRealEngineMatchesEngineAlone()
    {
        var a = new SoundEngine(SampleBank.Empty);
        var b = new SoundEngine(SampleBank.Empty);
        var x = new short[512]; var y = new short[512];
        Array.Fill(x, (short)7); Array.Fill(y, (short)7);
        a.Render(x);
        new AudioMixer(b).Render(y);
        Assert.Equal(x, y);
    }

    [Fact]
    public void MusicIsAttenuatedByTheGain()
    {
        var m = new AudioMixer(new Constant(100)) { Music = new Constant(1000) };
        var buf = new short[64];
        m.Render(buf);
        Assert.All(buf, v => Assert.Equal(600, v));
        Assert.Equal(1, AudioMixer.MusicGainNumerator);
        Assert.Equal(1, AudioMixer.MusicGainShift);
    }

    [Fact]
    public void MusicOverSilentEffectsIsJustAttenuated()
    {
        var m = new AudioMixer(new Constant(0)) { Music = new Constant(1000) };
        var buf = new short[64];
        m.Render(buf);
        Assert.All(buf, v => Assert.Equal(500, v));
    }

    [Fact]
    public void SumSaturatesAtInt16Limits()
    {
        var m = new AudioMixer(new Constant(30000)) { Music = new Constant(30000) };
        var buf = new short[32];
        m.Render(buf);
        Assert.All(buf, v => Assert.Equal(short.MaxValue, v));

        m = new AudioMixer(new Constant(-30000)) { Music = new Constant(-30000) };
        m.Render(buf);
        Assert.All(buf, v => Assert.Equal(short.MinValue, v));
    }

    [Fact]
    public void SwappingEffectsAndMusicWhileRenderingIsSafe()
    {
        var mixer = new AudioMixer(new Constant(10));
        var sw = Stopwatch.StartNew();
        Exception? failure = null;
        var stop = false;
        var renderer = new Thread(() =>
        {
            try
            {
                var buf = new short[1024];
                while (!Volatile.Read(ref stop) && sw.ElapsedMilliseconds < 5000) mixer.Render(buf);
            }
            catch (Exception ex) { failure = ex; }
        });
        renderer.Start();
        var a = new Constant(1); var b = new Constant(2); var mus = new Constant(3);
        for (int i = 0; i < 20000 && sw.ElapsedMilliseconds < 2000; i++)
        {
            mixer.Effects = (i & 1) == 0 ? a : b;
            mixer.Music = (i % 3) == 0 ? null : mus;
        }
        Volatile.Write(ref stop, true);
        Assert.True(renderer.Join(5000));
        Assert.Null(failure);
    }

    [Fact]
    public void ScratchBufferIsReusedInSteadyState()
    {
        var m = new AudioMixer(new Constant(0)) { Music = new Constant(1) };
        var buf = new short[2048];
        Assert.Equal(2048, m.ScratchLength); // presized on the constructing thread
        var first = m.Scratch;
        m.Render(buf.AsSpan(0, 2048));
        Assert.Equal(2048, first.Length);
        m.Render(buf.AsSpan(0, 2048));
        m.Render(buf.AsSpan(0, 1024));
        m.Render(buf.AsSpan(0, 2048));
        Assert.Same(first, m.Scratch);
        m.Render(new short[4096]);
        Assert.Equal(4096, m.ScratchLength);
    }

    [Fact]
    public void RenderDoesNotAllocateInSteadyState()
    {
        var m = new AudioMixer(new Constant(5)) { Music = new Constant(9) };
        var buf = new short[2048];
        m.Render(buf); // warm up
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++) m.Render(buf);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    [Fact]
    public void OddLengthSpansAreHandled()
    {
        var m = new AudioMixer(new Constant(100)) { Music = new Constant(1000) };
        var buf = new short[7];
        Array.Fill(buf, (short)123);
        int frames = m.Render(buf);
        Assert.Equal(3, frames);
        for (int i = 0; i < 6; i++) Assert.Equal(600, buf[i]);
        Assert.Equal(0, buf[6]);
    }

    [Fact]
    public void FaultyMusicSourceIsDroppedAndEffectsSurvive()
    {
        var m = new AudioMixer(new Constant(100)) { Music = new Throwing() };
        var buf = new short[16];
        m.Render(buf);
        Assert.All(buf, v => Assert.Equal(100, v));
        Assert.Null(m.Music);
    }

    [Fact]
    public void FaultingMusicSetsMusicFaultedAndAssigningClearsIt()
    {
        var m = new AudioMixer(new Constant(100)) { Music = new Throwing() };
        Assert.False(m.MusicFaulted);
        var buf = new short[16];
        m.Render(buf);
        Assert.True(m.MusicFaulted);
        Assert.Null(m.Music);
        Assert.All(buf, v => Assert.Equal(100, v)); // effects intact in the faulting render
        m.Music = new Constant(1000);
        Assert.False(m.MusicFaulted);
        m.Render(buf);
        Assert.False(m.MusicFaulted);
        Assert.All(buf, v => Assert.Equal(600, v));
    }

    [Fact]
    public void FirstMusicRenderDoesNotAllocate()
    {
        var m = new AudioMixer(new Constant(100)) { Music = new Constant(1000) };
        var buf = new short[2048];
        long before = GC.GetAllocatedBytesForCurrentThread();
        m.Render(buf);
        long after = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0, after - before);
        Assert.All(buf, v => Assert.Equal(600, v));

        var big = new short[6000]; // growth path still works
        m.Render(big);
        Assert.All(big, v => Assert.Equal(600, v));
        Assert.True(m.ScratchLength >= 6000);
    }
}

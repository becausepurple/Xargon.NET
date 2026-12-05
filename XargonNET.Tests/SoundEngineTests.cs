using Xunit;
using XargonNET.Audio;

namespace XargonNET.Tests;

public class SoundEngineTests
{
    // Constant-valued samples so the playing sample is identifiable from any rendered frame.
    private const byte LongByte = 200, ShortByte = 60, OtherByte = 100;
    private const int LongLen = 625, ShortLen = 10;
    private const short LongValue = (LongByte - 128) * 256, ShortValue = (ShortByte - 128) * 256, OtherValue = (OtherByte - 128) * 256;
    private const int Long = 1, Short = 2, Other = 3, Absent = 4;

    private static SampleBank Bank(params (int Id, byte[] Data)[] slots)
    {
        var file = new byte[640 + slots.Sum(s => s.Data.Length)];
        int pos = 640;
        foreach (var (id, data) in slots)
        {
            BitConverter.TryWriteBytes(file.AsSpan(4 * id), pos);
            BitConverter.TryWriteBytes(file.AsSpan(200 + 2 * id), (short)data.Length);
            data.CopyTo(file, pos);
            pos += data.Length;
        }
        return SampleBank.FromBytes(file);
    }

    private static byte[] Fill(byte v, int n) => Enumerable.Repeat(v, n).ToArray();

    private static SoundEngine Engine() => new(Bank((Long, Fill(LongByte, LongLen)), (Short, Fill(ShortByte, ShortLen)), (Other, Fill(OtherByte, LongLen))));

    private static short[] Render(SoundEngine e, int frames)
    {
        var buf = new short[frames * 2];
        Assert.Equal(frames, e.Render(buf));
        return buf;
    }

    private static short First(SoundEngine e) => Render(e, 1)[0];

    private static void Drain(SoundEngine e)
    {
        while (e.IsPlaying) Render(e, 1000);
    }

    private static int CountRemaining(SoundEngine e)
    {
        int n = 0;
        var buf = new short[2];
        while (e.IsPlaying) { e.Render(buf); n++; }
        return n;
    }

    [Fact]
    public void StartsWhenIdle()
    {
        var e = Engine();
        Assert.False(e.IsPlaying);
        e.Play(1, Long);
        Assert.True(e.IsPlaying);
        Assert.Equal(new[] { LongValue, LongValue, LongValue, LongValue, LongValue, LongValue, LongValue, LongValue }, Render(e, 4));
    }

    [Fact]
    public void IdleEngineRendersSilenceOverDirtyBuffer()
    {
        var e = Engine();
        var buf = new short[10];
        Array.Fill(buf, (short)7);
        Assert.Equal(5, e.Render(buf));
        Assert.All(buf, v => Assert.Equal(0, v));
    }

    [Fact]
    public void LowerPriorityDoesNotInterrupt()
    {
        var e = Engine();
        e.Play(5, Long);
        e.Play(3, Short);
        Assert.Equal(LongValue, First(e));
        Assert.Equal(LongLen * 48000 / 6250 - 1, CountRemaining(e));   // still the long sample
    }

    [Fact]
    public void EqualOrHigherPriorityInterrupts()
    {
        var e = Engine();
        e.Play(5, Long);
        e.Play(5, Short);
        Assert.Equal(ShortValue, First(e));
        e.Play(7, Other);
        Assert.Equal(OtherValue, First(e));
    }

    [Fact]
    public void InterruptRestartsFromFirstByte()
    {
        var e = Engine();
        e.Play(5, Long);
        Render(e, 100);
        e.Play(5, Long);
        Assert.Equal(LongLen * 48000 / 6250, CountRemaining(e));
    }

    [Fact]
    public void OldPriorityIsNotResetWhenSampleFinishes()
    {
        var e = Engine();
        e.Play(5, Short);
        Drain(e);
        Assert.False(e.IsPlaying);
        e.Play(3, Long);              // idle: always plays, oldPriority becomes 3
        Assert.Equal(LongValue, First(e));
        e.Play(2, Short);             // 2 < 3: rejected
        Assert.Equal(LongValue, First(e));
        e.Play(4, Other);             // 4 >= 3: accepted
        Assert.Equal(OtherValue, First(e));
    }

    [Fact]
    public void FinishedSampleDoesNotResetOldPriorityToZero()
    {
        var e = Engine();
        e.Play(5, Short);
        Drain(e);
        e.Play(1, Long);              // idle so plays, oldPriority = 1
        e.Play(0, Short);             // 0 < 1 rejected
        Assert.Equal(LongValue, First(e));
    }

    [Fact]
    public void IdleRequestOverwritesOldPriorityDownward()
    {
        var e = Engine();
        e.Play(9, Short);
        Drain(e);
        e.Play(1, Long);              // idle accepted: oldPriority drops from 9 to 1
        e.Play(1, Short);             // equal: accepted only because oldPriority is now 1
        Assert.Equal(ShortValue, First(e));
    }

    [Fact]
    public void RejectedRequestDoesNotLowerOldPriority()
    {
        var e = Engine();
        e.Play(5, Long);
        e.Play(3, Short);             // rejected: Long keeps playing
        e.Play(4, Other);             // must also be rejected: oldPriority is still 5
        Assert.Equal(LongValue, First(e));
    }

    [Theory]
    [InlineData(0, 1, true)]   // placeholder engine: build
    [InlineData(1, 1, false)]  // same episode re-entered: keep the engine (and any playing sample)
    [InlineData(1, 2, true)]
    public void SoundEngineIsRebuiltOnlyOnEpisodeChange(int builtFor, int episode, bool rebuild) =>
        Assert.Equal(rebuild, XargonNET.Engine.GameApp.NeedsSoundRebuild(builtFor, episode));

    [Fact]
    public void PositionRatioMatchesTheRates() =>
        Assert.Equal((long)SoundEngine.PosNum * SoundEngine.OutputRate, (long)SoundEngine.PosDen * SoundEngine.SampleRate);

    [Fact]
    public void EmptySlotStillUpdatesOldPriority()
    {
        var e = Engine();
        e.Play(2, Long);
        e.Play(9, Absent);            // absent slot: Long keeps playing, oldPriority = 9
        Assert.Equal(LongValue, First(e));
        e.Play(5, Short);             // 5 < 9 rejected
        Assert.Equal(LongValue, First(e));
        e.Play(9, Short);             // 9 >= 9 accepted
        Assert.Equal(ShortValue, First(e));
    }

    [Fact]
    public void EmptySlotWhileIdleSetsOldPriorityAndStaysSilent()
    {
        var e = Engine();
        e.Play(8, Absent);
        Assert.False(e.IsPlaying);
        e.Play(3, Long);              // idle: plays regardless, oldPriority = 3
        Assert.True(e.IsPlaying);
        e.Play(3, Short);             // equal wins
        Assert.Equal(ShortValue, First(e));
    }

    [Fact]
    public void OutOfRangeIdsAreIgnored()
    {
        var e = Engine();
        foreach (int id in new[] { 0, -1, 50, 1000 }) e.Play(99, id);
        Assert.False(e.IsPlaying);
        e.Play(1, Long);
        Assert.True(e.IsPlaying);
        e.Play(1, Short);
        Assert.Equal(ShortValue, First(e));
    }

    [Fact]
    public void OutOfRangeIdWhilePlayingDoesNotRaiseOldPriority()
    {
        var e = Engine();
        e.Play(1, Long);
        foreach (int id in new[] { 0, -1, 50, 1000 }) e.Play(99, id);
        e.Play(2, Short);             // would be rejected if an ignored call had set oldPriority = 99
        Assert.Equal(ShortValue, First(e));
    }

    [Fact]
    public void NoiseOffBlocksNewButNotCurrent()
    {
        var e = Engine();
        e.Play(1, Short);
        e.Noise = false;
        e.Play(9, Long);              // ignored while playing
        Assert.Equal(ShortValue, First(e));
        Assert.Equal(ShortLen * 48000 / 6250 - 1, CountRemaining(e));   // the current sample finished in full
        e.Play(9, Long);              // ignored while idle
        Assert.False(e.IsPlaying);
        e.Noise = true;
        e.Play(1, Long);              // oldPriority was not touched by the blocked calls
        Assert.True(e.IsPlaying);
    }

    [Fact]
    public void NoiseOffDoesNotUpdateOldPriority()
    {
        var e = Engine();
        e.Play(1, Short);
        e.Noise = false;
        e.Play(50, Long);
        e.Noise = true;
        e.Play(1, Long);              // equal: accepted only if oldPriority is still 1, not 50
        Assert.Equal(LongValue, First(e));
    }

    [Fact]
    public void RenderLengthMatchesSampleRate()
    {
        var e = Engine();
        e.Play(1, Long);
        Assert.Equal(4800, LongLen * SoundEngine.OutputRate / SoundEngine.SampleRate);
        var buf = Render(e, 5000);
        for (int f = 0; f < 4800; f++)
        {
            Assert.Equal(LongValue, buf[2 * f]);
            Assert.Equal(LongValue, buf[2 * f + 1]);
        }
        for (int f = 4800; f < 5000; f++)
        {
            Assert.Equal(0, buf[2 * f]);
            Assert.Equal(0, buf[2 * f + 1]);
        }
        Assert.False(e.IsPlaying);
    }

    [Fact]
    public void IsPlayingUntilLastFrameRendered()
    {
        var e = Engine();
        e.Play(1, Long);
        Render(e, 4799);
        Assert.True(e.IsPlaying);
        Render(e, 1);
        Assert.False(e.IsPlaying);
    }

    [Fact]
    public void ChunkingDoesNotChangeOutput()
    {
        var ramp = Enumerable.Range(0, 37).Select(i => (byte)(i * 7)).ToArray();
        var a = new SoundEngine(Bank((1, ramp)));
        var b = new SoundEngine(Bank((1, ramp)));
        a.Play(1, 1); b.Play(1, 1);
        int total = ramp.Length * 48000 / 6250;
        var whole = Render(a, total + 10);
        var pieces = new List<short>();
        int[] sizes = [1, 3, 1, 7, 2, 11, 5];
        for (int i = 0; pieces.Count < whole.Length; i++)
            pieces.AddRange(Render(b, Math.Min(sizes[i % sizes.Length], (whole.Length - pieces.Count) / 2)));
        Assert.Equal(whole, pieces);
    }

    [Fact]
    public void InterpolatesLinearlyAndHoldsLastValue()
    {
        // 2 bytes: 128 (0) then 255 (32512); duration 2*48000/6250 = 15 frames (15.36 truncated).
        // Frame f sits at source position f*25/192 bytes.
        var e = new SoundEngine(Bank((1, [128, 255])));
        e.Play(1, 1);
        var buf = Render(e, 16);
        Assert.Equal(0, buf[0]);
        Assert.Equal(32512 * 25 / 192, buf[2]);
        Assert.Equal(32512 * 50 / 192, buf[4]);
        Assert.Equal(32512 * 175 / 192, buf[2 * 7]);
        // frame 8 is at position 1.04, past the last byte: holds the last value
        Assert.Equal(32512, buf[2 * 8]);
        Assert.Equal(32512, buf[2 * 14]);
        Assert.Equal(0, buf[2 * 15]);   // 15 frames, then silence
        Assert.False(e.IsPlaying);
    }

    [Fact]
    public void SingleByteSampleHoldsItsValueForItsDuration()
    {
        var e = new SoundEngine(Bank((1, [255])));
        e.Play(1, 1);
        var buf = Render(e, 9);
        Assert.Equal(7, 1 * 48000 / 6250);
        for (int f = 0; f < 7; f++) Assert.Equal(32512, buf[2 * f]);
        Assert.Equal(0, buf[2 * 7]);
    }

    [Fact]
    public void RenderHandlesTinyAndOddSpans()
    {
        var e = Engine();
        e.Play(1, Short);
        Assert.Equal(0, e.Render(Span<short>.Empty));
        var one = new short[] { 5 };
        Assert.Equal(0, e.Render(one));
        Assert.Equal(0, one[0]);       // a stray odd element is silenced
        var three = new short[] { 9, 9, 9 };
        Assert.Equal(1, e.Render(three));
        Assert.Equal(new[] { ShortValue, ShortValue, (short)0 }, three);
        Assert.Equal(ShortLen * 48000 / 6250 - 1, CountRemaining(e));
    }

    [Fact]
    public void ConvertsUnsignedEightBit()
    {
        var e = new SoundEngine(Bank((1, [128, 128]), (2, [255, 255]), (3, [0, 0])));
        e.Play(1, 1);
        Assert.Equal(0, First(e));
        e.Play(1, 2);
        Assert.Equal(32512, First(e));
        e.Play(1, 3);
        Assert.Equal(-32768, First(e));
    }

    [Fact]
    public void ConcurrentPlayAndRenderIsSafe()
    {
        var e = Engine();
        var stop = false;
        Exception? failure = null;
        var renderer = new Thread(() =>
        {
            try
            {
                var buf = new short[512];
                while (!Volatile.Read(ref stop)) e.Render(buf);
            }
            catch (Exception ex) { failure = ex; }
        });
        var player = new Thread(() =>
        {
            try
            {
                for (int i = 0; i < 2000; i++) e.Play(i % 7, 1 + i % 4);
            }
            catch (Exception ex) { failure = ex; }
            finally { Volatile.Write(ref stop, true); }
        });
        renderer.Start(); player.Start();
        Assert.True(player.Join(TimeSpan.FromSeconds(5)), "player timed out");
        Assert.True(renderer.Join(TimeSpan.FromSeconds(5)), "renderer timed out");
        Assert.Null(failure);
    }
}

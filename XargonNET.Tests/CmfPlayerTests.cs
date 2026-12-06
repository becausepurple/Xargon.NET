using Xunit;
using XargonNET.Assets;
using XargonNET.Audio;

namespace XargonNET.Tests;

public class CmfPlayerTests
{
    private sealed class RecordingPort : IOplPort
    {
        public readonly List<(int Reg, int Val)> Writes = [];
        public void WriteReg(int reg, byte value) => Writes.Add((reg, value));
        public void Clear() => Writes.Clear();
    }

    // Instrument 0: FM (connection bit 0 clear), carrier has KSL bits 0x40 and level 5.
    private static readonly byte[] Fm = [0x21, 0x31, 0x4F, 0x45, 0xF2, 0xA3, 0x45, 0x76, 0x00, 0x01, 0x0A, 0, 0, 0, 0, 0];
    // Instrument 1: additive (connection bit 0 set), modulator level 0x08 with KSL bits 0x40.
    private static readonly byte[] Add = [0x01, 0x02, 0x48, 0x10, 0xF1, 0xF2, 0x11, 0x22, 0x02, 0x03, 0x0B, 0, 0, 0, 0, 0];

    private static CmfSong MakeSong(params byte[][] instruments)
    {
        var d = new byte[0x2A + instruments.Length * 16 + 8];
        "CTMF"u8.CopyTo(d);
        d[4] = 1; d[5] = 1;
        void W(int o, int v) { d[o] = (byte)v; d[o + 1] = (byte)(v >> 8); }
        int music = 0x2A + instruments.Length * 16;
        W(6, 0x2A); W(8, music); W(10, 48); W(12, 96);
        W(0x24, instruments.Length); W(0x26, 120);
        for (int i = 0; i < instruments.Length; i++) instruments[i].CopyTo(d, 0x2A + i * 16);
        // one note-on (a song needs an event), then the end-of-track meta
        new byte[] { 0, 0x90, 60, 100, 0, 0xFF, 0x2F, 0 }.CopyTo(d, music);
        Assert.True(CmfSong.TryParse(d, out var s, out var err), err);
        return s;
    }

    private static (RecordingPort Port, CmfPlayer Player) Make(bool retune = true)
    {
        var port = new RecordingPort();
        var player = new CmfPlayer(port, MakeSong(Fm, Add), retune);
        player.Reset();
        port.Clear();
        return (port, player);
    }

    private static CmfEvent On(int ch, int note, int vel = 127) => new(0, CmfEventKind.NoteOn, ch, note, vel);
    private static CmfEvent Off(int ch, int note) => new(0, CmfEventKind.NoteOff, ch, note, 0);
    private static CmfEvent Prog(int ch, int p) => new(0, CmfEventKind.ProgramChange, ch, p, 0);
    private static CmfEvent Ctl(int ch, int c, int v) => new(0, CmfEventKind.Controller, ch, c, v);

    /// <summary>Independent reference: block/fnum of a pitch, smallest block whose fnum fits in 10 bits.</summary>
    private static (int Block, int Fnum) Expect(double semitonesFromA4)
    {
        double f = 440.0 * Math.Pow(2, semitonesFromA4 / 12.0);
        for (int b = 0; b < 8; b++)
        {
            int fn = (int)Math.Round(f * Math.Pow(2, 20 - b) / 49716.0);
            if (fn <= 1023) return (b, fn);
        }
        return (7, 1023);
    }

    private static int LastB0(RecordingPort p, int voice) => p.Writes.Last(w => w.Reg == 0xB0 + voice).Val;

    [Fact]
    public void ResetWritesInitialState()
    {
        var port = new RecordingPort();
        var player = new CmfPlayer(port, MakeSong(Fm));
        player.Reset();
        Assert.Contains((0x01, 0x20), port.Writes);
        Assert.Contains((0xBD, 0), port.Writes);
        for (int v = 0; v < 9; v++) Assert.Contains((0xB0 + v, 0), port.Writes);
        Assert.All(port.Writes, w => Assert.InRange(w.Reg, 0x01, 0xF5));
    }

    [Fact]
    public void ResetForgetsSoundingNotesInstrumentsAndOffsets()
    {
        var (port, p) = Make();
        p.Apply(Prog(0, 1));
        p.Apply(Ctl(0, 104, 100));
        p.Apply(On(0, 60));
        p.Reset();
        port.Clear();
        p.Apply(Off(0, 60)); // forgotten: ignored
        Assert.Empty(port.Writes);
        p.Apply(On(0, 60));
        var (b, fn) = Expect(60 - 69);
        Assert.Equal((0xA0, fn & 0xFF), port.Writes[^2]);
        Assert.Equal((0xB0, 0x20 | b << 2 | fn >> 8), port.Writes[^1]);
        Assert.Contains((0xC0, 0x0A), port.Writes); // instrument 0 again
    }

    [Fact]
    public void ProgramChangeThenNoteOnWritesInstrumentThenFrequencyThenKeyOn()
    {
        var (port, p) = Make();
        p.Apply(Prog(0, 0));
        Assert.Empty(port.Writes);
        p.Apply(On(0, 60, 127));
        // note 60 = 261.63 Hz: block 3, fnum 690 (0x2B2)
        var expected = new (int, int)[]
        {
            (0x20, 0x21), (0x23, 0x31),
            (0x40, 0x4F), (0x43, 0x45),
            (0x60, 0xF2), (0x63, 0xA3),
            (0x80, 0x45), (0x83, 0x76),
            (0xE0, 0x00), (0xE3, 0x01),
            (0xC0, 0x0A),
            (0xA0, 0xB2), (0xB0, 0x20 | 3 << 2 | 0x02),
        };
        Assert.Equal(expected, port.Writes.ToArray());
    }

    [Fact]
    public void NoteOnWithoutProgramChangeUsesInstrumentZero()
    {
        var (port, p) = Make();
        p.Apply(On(3, 69));
        Assert.Contains((0x23, 0x31), port.Writes);
        Assert.Contains((0xC0, 0x0A), port.Writes);
    }

    [Fact]
    public void SongWithoutInstrumentsUsesASilentDefault()
    {
        var port = new RecordingPort();
        var p = new CmfPlayer(port, MakeSong());
        p.Reset(); port.Clear();
        p.Apply(On(0, 60));
        // attack rate zero on both operators: the envelope never leaves silence
        Assert.Contains((0x60, 0x00), port.Writes);
        Assert.Contains((0x63, 0x00), port.Writes);
        Assert.Equal(0x20, LastB0(port, 0) & 0x20);
    }

    [Fact]
    public void NoteFrequencyTable()
    {
        foreach (var (note, block, fnum) in new[] { (36, 1, 690), (60, 3, 690), (69, 4, 580), (96, 6, 690) })
        {
            var (port, p) = Make();
            p.Apply(On(0, note));
            Assert.InRange(port.Writes[^2].Val | (port.Writes[^1].Val & 3) << 8, fnum - 1, fnum + 1);
            Assert.Equal(block, port.Writes[^1].Val >> 2 & 7);
            Assert.Equal(0x20, port.Writes[^1].Val & 0x20);
        }
    }

    [Fact]
    public void ConcertAIsBlock4Fnum580()
    {
        var (port, p) = Make();
        p.Apply(On(0, 69));
        Assert.Equal((0xA0, 0x44), port.Writes[^2]);
        Assert.Equal((0xB0, 0x32), port.Writes[^1]);
    }

    [Fact]
    public void ExtremeNotesAndEventsNeverThrowAndStayInRange()
    {
        var (port, p) = Make();
        foreach (int note in new[] { 0, 1, 127 })
        {
            p.Apply(On(0, note));
            int fn = port.Writes[^2].Val | (port.Writes[^1].Val & 3) << 8;
            Assert.InRange(fn, 1, 1023);
            Assert.InRange(port.Writes[^1].Val >> 2 & 7, 0, 7);
        }
        p.Apply(On(16, 60)); p.Apply(On(-1, 60)); p.Apply(On(0, 200)); p.Apply(On(0, -5));
        p.Apply(Off(99, 60)); p.Apply(Prog(40, 1)); p.Apply(Ctl(77, 104, 5)); p.Apply(Ctl(0, 104, 500));
        p.Apply(On(0, 60, 500)); p.Apply(On(0, 61, -3));
        Assert.All(port.Writes, w => { Assert.InRange(w.Reg, 0, 0xFF); Assert.InRange(w.Val, 0, 255); });
    }

    [Fact]
    public void VelocityCurveIsMonotonic()
    {
        // The carrier level register (0x43) of an FM instrument whose own level is 5, KSL bits 0x40.
        int Level(int vel)
        {
            var (port, p) = Make();
            p.Apply(On(0, 60, vel));
            return port.Writes.Single(w => w.Reg == 0x43).Val;
        }
        Assert.Equal(0x45, Level(127));
        int prev = 0x45;
        for (int v = 126; v >= 1; v--)
        {
            int l = Level(v);
            Assert.Equal(0x40, l & 0xC0);
            Assert.True((l & 0x3F) >= (prev & 0x3F), $"velocity {v} attenuates less than {v + 1}");
            prev = l;
        }
        Assert.Equal(63, Level(1) & 0x3F);
        foreach (int v in new[] { 38, 50, 63, 76, 88, 95, 101, 106 })
            Assert.InRange(Level(v) & 0x3F, 6, 62);
        Assert.Equal(0x40 | (5 + 9), Level(64));
    }

    [Fact]
    public void VelocityAttenuatesTheModulatorOnlyWhenAdditive()
    {
        var (fmPort, fm) = Make();
        fm.Apply(On(0, 60, 64));
        Assert.Equal(0x4F, fmPort.Writes.Single(w => w.Reg == 0x40).Val); // FM: modulator untouched

        var (port, p) = Make();
        p.Apply(Prog(0, 1));
        p.Apply(On(0, 60, 64));
        Assert.Equal(0x40 | (8 + 9), port.Writes.Single(w => w.Reg == 0x40).Val);
        Assert.Equal(0x10 + 9, port.Writes.Single(w => w.Reg == 0x43).Val);
    }

    [Fact]
    public void NoteOffClearsKeyOnOfThatVoiceOnly()
    {
        var (port, p) = Make();
        p.Apply(On(0, 60)); p.Apply(On(1, 64));
        port.Clear();
        p.Apply(Off(0, 60));
        Assert.Equal([(0xB0, 3 << 2 | 0x02)], port.Writes.ToArray());
    }

    [Fact]
    public void StrayNoteOffForASilentNoteIsIgnored()
    {
        var (port, p) = Make();
        p.Apply(On(0, 60));
        port.Clear();
        p.Apply(Off(0, 61));  // other pitch
        p.Apply(Off(1, 60));  // other channel
        p.Apply(Off(2, 10));  // nothing at all
        Assert.Empty(port.Writes);
        p.Apply(Off(0, 60));
        p.Apply(Off(0, 60));  // second off for the same note
        Assert.Single(port.Writes);
    }

    [Fact]
    public void RetriggerOfASoundingNoteReusesTheVoice()
    {
        var (port, p) = Make();
        p.Apply(On(0, 60));
        port.Clear();
        p.Apply(On(0, 60));
        // key off first, then the full load and the frequency with key-on CLEAR; the key-on waits for the commit
        Assert.Equal((0xB0, 3 << 2 | 0x02), port.Writes[0]);
        Assert.Equal((0xB0, 3 << 2 | 0x02), port.Writes[^1]);
        Assert.Equal(0xA0, port.Writes[^2].Reg);
        Assert.DoesNotContain(port.Writes, w => w.Reg == 0xB0 && (w.Val & 0x20) != 0);
        port.Clear();
        p.CommitPendingKeyOns();
        Assert.Equal([(0xB0, 0x20 | 3 << 2 | 0x02)], port.Writes.ToArray());
        p.Apply(On(0, 60)); // retrigger again for the checks below
        p.CommitPendingKeyOns();
        Assert.DoesNotContain(port.Writes, w => w.Reg is >= 0xA1 and <= 0xA8 or >= 0xB1 and <= 0xB8);
        Assert.Contains((0x20, 0x21), port.Writes);
        // a single note-off now silences it: only one voice was used
        port.Clear();
        p.Apply(Off(0, 60));
        Assert.Equal(0, LastB0(port, 0) & 0x20);
        port.Clear();
        p.Apply(Off(0, 60));
        Assert.Empty(port.Writes);
    }

    [Fact]
    public void TwoNotesOnChannelZeroUseTwoVoices()
    {
        var (port, p) = Make();
        p.Apply(On(0, 60)); p.Apply(On(0, 64));
        Assert.Equal(0x20, LastB0(port, 0) & 0x20);
        Assert.Equal(0x20, LastB0(port, 1) & 0x20);
        Assert.Contains((0x21, 0x21), port.Writes); // voice 1 modulator register
        Assert.Contains((0x24, 0x31), port.Writes); // voice 1 carrier register
        port.Clear();
        p.Apply(Off(0, 60));
        Assert.Equal(0, LastB0(port, 0) & 0x20);
        Assert.DoesNotContain(port.Writes, w => w.Reg == 0xB1);
    }

    [Fact]
    public void SevenSimultaneousNotesStealTheOldest()
    {
        var (port, p) = Make();
        p.Apply(Ctl(0, 103, 1));
        port.Clear();
        for (int i = 0; i < 6; i++) p.Apply(On(i % 3, 50 + i));
        Assert.Equal(6, port.Writes.Where(w => w.Reg is >= 0xB0 and <= 0xB8 && (w.Val & 0x20) != 0).Select(w => w.Reg).Distinct().Count());
        port.Clear();
        p.Apply(On(3, 80));
        // voice 0 held the oldest note (50): it is retaken, with a key off before the new load, key-on deferred
        Assert.Equal(0xB0, port.Writes[0].Reg);
        Assert.Equal(0, port.Writes[0].Val & 0x20);
        Assert.All(port.Writes.Where(w => w.Reg is >= 0xB0 and <= 0xB8), w => Assert.Equal(0xB0, w.Reg));
        Assert.All(port.Writes, w => Assert.Equal(0, w.Reg == 0xB0 ? w.Val & 0x20 : 0));
        port.Clear();
        p.CommitPendingKeyOns();
        Assert.Equal(0x20, port.Writes[^1].Val & 0x20);
        // the stolen note's off is now stray; the thief's off works
        port.Clear();
        p.Apply(Off(0, 50));
        Assert.Empty(port.Writes);
        p.Apply(Off(3, 80));
        Assert.Single(port.Writes);
        Assert.Equal(0xB0, port.Writes[0].Reg);
    }

    [Fact]
    public void StealTakesTheOldestNotTheLowestVoice()
    {
        var (port, p) = Make();
        p.Apply(Ctl(0, 103, 1));
        for (int i = 0; i < 6; i++) p.Apply(On(0, 50 + i));
        p.Apply(Off(0, 50));
        p.Apply(On(0, 70)); // takes the free voice 0, now the newest
        port.Clear();
        p.Apply(On(0, 71)); // must steal voice 1 (note 51), the oldest
        Assert.Equal(0xB1, port.Writes[0].Reg);
    }

    [Fact]
    public void NineVoicesWhenRhythmModeIsOff()
    {
        var (port, p) = Make();
        for (int i = 0; i < 9; i++) p.Apply(On(i, 40 + i));
        for (int v = 0; v < 9; v++) Assert.Equal(0x20, LastB0(port, v) & 0x20);
        Assert.Equal(9, port.Writes.Count(w => w.Reg is >= 0xB0 and <= 0xB8));
    }

    [Fact]
    public void ChannelPrefersItsLastVoice()
    {
        var (port, p) = Make();
        p.Apply(On(0, 60)); p.Apply(On(1, 62));   // voices 0 and 1
        p.Apply(Off(0, 60)); p.Apply(Off(1, 62));
        port.Clear();
        p.Apply(On(1, 65));
        Assert.Contains(port.Writes, w => w.Reg == 0xB1);
        Assert.DoesNotContain(port.Writes, w => w.Reg == 0xB0);
        port.Clear();
        p.Apply(On(0, 66));
        Assert.Contains(port.Writes, w => w.Reg == 0xB0);
    }

    [Fact]
    public void PercussionChannelsAreMelodicWhenRhythmModeIsOff()
    {
        // Changed in Task 6: percussion channels used to be ignored while rhythm mode was on; they now play the
        // drums (Drum* tests below), so only the "rhythm off => melodic" half of the old test remains.
        for (int ch = 11; ch <= 15; ch++)
        {
            var (port, p) = Make();
            p.Apply(On(ch, 40));
            Assert.Equal(0x20, LastB0(port, 0) & 0x20);
            Assert.DoesNotContain(port.Writes, w => w.Reg == 0xBD);
            p.Apply(Off(ch, 40));
            Assert.Equal(0, LastB0(port, 0) & 0x20);
        }
    }

    [Fact]
    public void RhythmControllerSetsBdBit5AndRestrictsMelodicVoices()
    {
        var (port, p) = Make();
        for (int i = 0; i < 9; i++) p.Apply(On(i, 40 + i)); // voices 0-8 keyed
        port.Clear();
        p.Apply(Ctl(0, 103, 1));
        Assert.Equal((0xBD, 0x20), port.Writes.Single(w => w.Reg == 0xBD));
        // the notes held on voices 6-8 are keyed off, 0-5 keep sounding
        for (int v = 6; v < 9; v++) Assert.Equal(0, LastB0(port, v) & 0x20);
        for (int v = 0; v < 6; v++) Assert.DoesNotContain(port.Writes, w => w.Reg == 0xB0 + v);
        port.Clear();
        for (int i = 0; i < 7; i++) p.Apply(On(i % 5, 50 + i));
        Assert.DoesNotContain(port.Writes, w => w.Reg is 0xB6 or 0xB7 or 0xB8 or 0xA6 or 0xA7 or 0xA8);
        // value 0 clears rhythm mode: nine voices again, BD back to 0
        port.Clear();
        p.Apply(Ctl(0, 103, 0));
        Assert.Equal((0xBD, 0x00), port.Writes.Single(w => w.Reg == 0xBD));
    }

    // channel, BD bit, shared voice, operator offsets written (modulator slot / carrier slot of that voice)
    private static readonly (int Ch, int Bit, int Voice, int[] Ops)[] Drums =
    [
        (11, 0x10, 6, [0x10, 0x13]), // bass drum: both operators of voice 6
        (12, 0x08, 7, [0x14]),       // snare: carrier slot of voice 7
        (13, 0x04, 8, [0x12]),       // tom-tom: modulator slot of voice 8
        (14, 0x02, 8, [0x15]),       // top cymbal: carrier slot of voice 8
        (15, 0x01, 7, [0x11]),       // hi-hat: modulator slot of voice 7
    ];

    [Fact]
    public void DrumNotesKeyTheRightBdBitsAndVoicesFrequencies()
    {
        foreach (var (ch, bit, voice, ops) in Drums)
        {
            var (port, p) = Make();
            p.Apply(Ctl(0, 103, 1));
            port.Clear();
            p.Apply(Prog(ch, 0));
            p.Apply(On(ch, 36, 127)); // note 36: block 1, fnum 690
            var expected = new List<(int, int)>();
            if (ops.Length == 2)
            {
                // Fm record: mod 0x21/0x4F/0xF2/0x45/0x00, carrier 0x31/0x45/0xA3/0x76/0x01 (voice 6: offsets 0x10 and 0x13)
                expected.AddRange([(0x30, 0x21), (0x50, 0x4F), (0x70, 0xF2), (0x90, 0x45), (0xF0, 0x00),
                                   (0x33, 0x31), (0x53, 0x45), (0x73, 0xA3), (0x93, 0x76), (0xF3, 0x01)]);
                expected.Add((0xC6, 0x0A));
            }
            else
            {
                int o = ops[0];
                expected.AddRange([(0x20 + o, 0x21), (0x40 + o, 0x4F), (0x60 + o, 0xF2), (0x80 + o, 0x45), (0xE0 + o, 0x00)]);
                expected.Add((0xC0 + voice, 0x0A));
            }
            // frequency with the voice key-on bit CLEAR, then the drum bit
            expected.Add((0xA0 + voice, 0xB2));
            expected.Add((0xB0 + voice, 1 << 2 | 0x02));
            expected.Add((0xBD, 0x20 | bit));
            Assert.Equal(expected, port.Writes.ToArray());

            port.Clear();
            p.Apply(Off(ch, 36));
            Assert.Equal([(0xBD, 0x20)], port.Writes.ToArray());
            port.Clear();
            p.Apply(Off(ch, 36)); // stray off
            Assert.Empty(port.Writes);
        }
    }

    [Fact]
    public void DrumBitsCombineAndOffClearsOnlyItsOwnBit()
    {
        var (port, p) = Make();
        p.Apply(Ctl(0, 103, 1));
        p.Apply(On(11, 36)); p.Apply(On(12, 40)); p.Apply(On(15, 44));
        Assert.Equal(0x20 | 0x10 | 0x08 | 0x01, port.Writes.Last(w => w.Reg == 0xBD).Val);
        p.Apply(Off(12, 40));
        Assert.Equal(0x20 | 0x10 | 0x01, port.Writes.Last(w => w.Reg == 0xBD).Val);
        // the voice key-on bits stay clear for the drum voices
        Assert.All(port.Writes.Where(w => w.Reg is 0xB6 or 0xB7 or 0xB8), w => Assert.Equal(0, w.Val & 0x20));
    }

    [Fact]
    public void SharedVoicePitchLastNoteWins()
    {
        var (port, p) = Make();
        p.Apply(Ctl(0, 103, 1));
        p.Apply(On(12, 36));  // snare, voice 7
        p.Apply(On(15, 60));  // hi-hat, voice 7: block 3 fnum 690
        Assert.Equal((0xA7, 0xB2), port.Writes[^3]);
        Assert.Equal((0xB7, 3 << 2 | 0x02), port.Writes[^2]);
        p.Apply(On(13, 36)); p.Apply(On(14, 69)); // tom then cymbal share voice 8
        Assert.Equal((0xA8, 580 & 0xFF), port.Writes[^3]);
        Assert.Equal((0xB8, 4 << 2 | 580 >> 8), port.Writes[^2]);
    }

    [Fact]
    public void DrumVelocityAttenuatesTheDrumOperator()
    {
        var (port, p) = Make();
        p.Apply(Ctl(0, 103, 1));
        port.Clear();
        p.Apply(On(12, 40, 1)); // snare (operator 0x14), velocity 1: attenuation 63
        Assert.Equal((0x54, 0x7F), port.Writes.Single(w => w.Reg == 0x54)); // KSL bits 0x40 kept, level 0x3F
        p.Apply(Off(12, 40));
        port.Clear();
        p.Apply(On(11, 40, 1)); // bass drum, FM record: carrier attenuated, modulator level untouched
        Assert.Equal(0x4F, port.Writes.Single(w => w.Reg == 0x50).Val);
        Assert.Equal(0x7F, port.Writes.Single(w => w.Reg == 0x53).Val);
        p.Apply(Off(11, 40));
        port.Clear();
        p.Apply(Prog(11, 1));
        p.Apply(On(11, 40, 1)); // additive record: both operators attenuated
        Assert.Equal(0x40 | 0x3F, port.Writes.Single(w => w.Reg == 0x50).Val);
    }

    [Fact]
    public void DrumRetriggerClearsTheBitNowAndSetsItAfterCommit()
    {
        var (port, p) = Make();
        p.Apply(Ctl(0, 103, 1));
        p.Apply(On(12, 40));
        port.Clear();
        p.Apply(On(12, 40)); // retrigger
        Assert.Equal((0xBD, 0x20), port.Writes[0]); // bit cleared first
        Assert.DoesNotContain(port.Writes, w => w.Reg == 0xBD && (w.Val & 8) != 0);
        port.Clear();
        p.CommitPendingKeyOns();
        Assert.Equal([(0xBD, 0x28)], port.Writes.ToArray());
        port.Clear();
        p.CommitPendingKeyOns();
        Assert.Empty(port.Writes);
        // an off before the commit cancels the pending key-on
        p.Apply(On(12, 40));
        p.Apply(Off(12, 40));
        port.Clear();
        p.CommitPendingKeyOns();
        Assert.Empty(port.Writes);
    }

    [Fact]
    public void ReleaseAllKeepsBit5AndResetClearsBd()
    {
        var (port, p) = Make();
        p.Apply(Ctl(0, 103, 1));
        p.Apply(On(11, 36)); p.Apply(On(14, 50)); p.Apply(On(14, 50)); // the second cymbal note is pending
        port.Clear();
        p.ReleaseAll();
        Assert.Equal([(0xBD, 0x20)], port.Writes.ToArray());
        port.Clear();
        p.CommitPendingKeyOns();
        Assert.Empty(port.Writes);
        p.Apply(On(11, 36));
        p.Reset();
        Assert.Equal((0xBD, 0x00), port.Writes.Last(w => w.Reg == 0xBD));
        port.Clear();
        p.Apply(On(11, 36)); // rhythm forgotten: melodic again
        Assert.DoesNotContain(port.Writes, w => w.Reg == 0xBD);
    }

    [Fact]
    public void RhythmOnReleasesMelodicNotesOnPercussionChannelsAndRhythmOffClearsDrums()
    {
        var (port, p) = Make();
        p.Apply(On(12, 50)); // melodic note on a percussion channel
        p.Apply(Ctl(0, 103, 1));
        Assert.Equal(0, LastB0(port, 0) & 0x20); // released
        p.Apply(On(11, 36));
        port.Clear();
        p.Apply(Ctl(0, 103, 0));
        Assert.Equal([(0xBD, 0x00)], port.Writes.ToArray());
    }

    [Fact]
    public void FineOffsetSetsAbsolutelyAndLatestWins()
    {
        int FnumFor(params CmfEvent[] setup)
        {
            var (port, p) = Make();
            foreach (var e in setup) p.Apply(e);
            port.Clear();
            p.Apply(On(0, 69));
            return port.Writes[^2].Val | (port.Writes[^1].Val & 3) << 8;
        }
        int Want(double off) => (int)Math.Round(Math.Pow(2, off / 12.0) * 440 * 65536 / 49716);
        Assert.Equal(Want(-12 / 128.0), FnumFor(Ctl(0, 105, 12)));
        Assert.Equal(Want(0), FnumFor(Ctl(0, 105, 12), Ctl(0, 105, 0)));
        Assert.Equal(Want(25 / 128.0), FnumFor(Ctl(0, 105, 12), Ctl(0, 105, 0), Ctl(0, 104, 25)));
        Assert.Equal(Want(-12 / 128.0), FnumFor(Ctl(0, 104, 25), Ctl(0, 105, 12)));
        Assert.Equal(Want(0), FnumFor(Ctl(1, 104, 100))); // another channel is unaffected
        Assert.NotEqual(Want(0), Want(25 / 128.0)); // the cases above really differ
    }

    [Fact]
    public void OffsetRetunesSoundingNotesImmediatelyWhenEnabled()
    {
        var (port, p) = Make(retune: true);
        p.Apply(On(0, 69)); p.Apply(On(0, 72)); p.Apply(On(1, 60));
        port.Clear();
        p.Apply(Ctl(0, 104, 64)); // +0.5 semitone
        Assert.Equal(4, port.Writes.Count);
        Assert.Equal(0xA0, port.Writes[0].Reg);
        Assert.Equal(0xB0, port.Writes[1].Reg);
        Assert.Equal(0xA1, port.Writes[2].Reg);
        Assert.Equal(0xB1, port.Writes[3].Reg);
        var (b69, f69) = Expect(0.5);
        var (b72, f72) = Expect(3.5);
        Assert.Equal((0xA0, f69 & 0xFF), port.Writes[0]);
        Assert.Equal((0xB0, 0x20 | b69 << 2 | f69 >> 8), port.Writes[1]);
        Assert.Equal((0xA1, f72 & 0xFF), port.Writes[2]);
        Assert.Equal((0xB1, 0x20 | b72 << 2 | f72 >> 8), port.Writes[3]);
        // a released note is not retuned
        p.Apply(Off(0, 69));
        port.Clear();
        p.Apply(Ctl(0, 104, 0));
        Assert.Equal(2, port.Writes.Count);
        Assert.Equal(0xA1, port.Writes[0].Reg);
    }

    [Fact]
    public void OffsetDoesNotRetuneWhenDisabled()
    {
        var (port, p) = Make(retune: false);
        p.Apply(On(0, 69));
        port.Clear();
        p.Apply(Ctl(0, 104, 64));
        Assert.Empty(port.Writes);
        p.Apply(On(0, 70)); // the next note still uses the offset
        var (b, fn) = Expect(1 + 0.5);
        Assert.Equal(fn & 0xFF, port.Writes[^2].Val);
        Assert.Equal(0x20 | b << 2 | fn >> 8, port.Writes[^1].Val);
    }

    [Fact]
    public void UnknownControllersAndSongPositionMarkerAreIgnored()
    {
        var (port, p) = Make();
        p.Apply(On(0, 60));
        port.Clear();
        foreach (int c in new[] { 0, 7, 10, 64, 98, 99, 100, 101, 102, 106, 120 }) p.Apply(Ctl(0, c, 77));
        Assert.Empty(port.Writes);
    }

    [Fact]
    public void ProgramChangeBeyondTheTableIsSafe()
    {
        var (port, p) = Make();
        p.Apply(Prog(0, 1));
        p.Apply(Prog(0, 2));    // beyond the 2-instrument table: keeps instrument 1
        p.Apply(Prog(0, 127));
        p.Apply(Prog(0, -1));
        p.Apply(On(0, 60));
        Assert.Contains((0xC0, 0x0B), port.Writes);
        // a beyond-range program on a fresh channel falls back to instrument 0
        p.Apply(Prog(1, 50));
        p.Apply(On(1, 60));
        Assert.Contains((0xC1, 0x0A), port.Writes);
    }

    [Fact]
    public void ProgramChangeAppliesToLaterNotesOnly()
    {
        var (port, p) = Make();
        p.Apply(On(0, 60));
        p.Apply(Prog(0, 1));
        Assert.DoesNotContain((0xC0, 0x0B), port.Writes);
        p.Apply(On(0, 64));
        Assert.Contains((0xC1, 0x0B), port.Writes);
    }

    [Fact]
    public void ReleaseAllKeysEverythingOff()
    {
        var (port, p) = Make();
        p.Apply(On(0, 60)); p.Apply(On(1, 64)); p.Apply(On(2, 67)); p.Apply(Off(1, 64));
        port.Clear();
        p.ReleaseAll();
        Assert.Equal(2, port.Writes.Count); // only the sounding voices
        Assert.Contains((0xB0, 3 << 2 | 0x02), port.Writes); // frequency bits kept
        Assert.All(port.Writes, w => Assert.Equal(0, w.Val & 0x20));
        port.Clear();
        p.ReleaseAll();
        Assert.Empty(port.Writes);
        p.Apply(Off(0, 60)); // forgotten
        Assert.Empty(port.Writes);
    }

    [Fact]
    public void ReleaseAllClearsDrumBitsInRhythmMode()
    {
        var (port, p) = Make();
        p.Apply(Ctl(0, 103, 1));
        port.Clear();
        p.ReleaseAll();
        Assert.Contains((0xBD, 0x20), port.Writes);
    }

    [Fact]
    public void NoNoteEverLeavesAVoiceKeyedAfterReleaseAll()
    {
        foreach (bool retune in new[] { true, false })
        {
            var (port, p) = Make(retune);
            var rng = new Random(12345);
            for (int i = 0; i < 5000; i++)
            {
                int ch = rng.Next(0, 17), note = rng.Next(0, 128);
                CmfEvent e = rng.Next(8) switch
                {
                    0 or 1 or 2 => On(ch, note, rng.Next(0, 128)),
                    3 or 4 => Off(ch, note),
                    5 => Prog(ch, rng.Next(0, 5)),
                    6 => Ctl(ch, rng.Next(0, 3) switch { 0 => 104, 1 => 105, _ => 103 }, rng.Next(0, 128)),
                    _ => Ctl(ch, rng.Next(0, 128), rng.Next(0, 128)),
                };
                p.Apply(e);
            }
            p.ReleaseAll();
            for (int v = 0; v < 9; v++)
            {
                var last = port.Writes.LastOrDefault(w => w.Reg == 0xB0 + v);
                Assert.Equal(0, last.Val & 0x20);
            }
            Assert.All(port.Writes, w => { Assert.InRange(w.Val, 0, 255); Assert.True(w.Reg is >= 0x20 and <= 0xF5 or 0xBD or 0x01, $"reg {w.Reg:X}"); });
        }
    }

    [Fact]
    public void ReplayingTheStartOfARealSongWritesOnlySupportedRegisters()
    {
        string path = Directory.EnumerateFiles(AssetSet.FindAssetsDir())
            .First(f => string.Equals(Path.GetFileName(f), "SONG_1.XR1", StringComparison.OrdinalIgnoreCase));
        var song = CmfSong.Load(path)!;
        var port = new RecordingPort();
        var p = new CmfPlayer(port, song);
        p.Reset();
        int applied = 0;
        foreach (var e in song.Events)
        {
            if (e.Tick > 2L * song.TicksPerSecond) break;
            p.Apply(e);
            applied++;
        }
        p.ReleaseAll();
        Assert.True(applied > 10);
        Assert.True(port.Writes.Count > 50);
        Assert.All(port.Writes, w =>
        {
            Assert.InRange(w.Val, 0, 255);
            Assert.True(w.Reg is >= 0x20 and <= 0xF5 or 0xBD or 0x01, $"reg {w.Reg:X}");
        });
        for (int v = 0; v < 9; v++)
            Assert.Equal(0, port.Writes.LastOrDefault(w => w.Reg == 0xB0 + v).Val & 0x20);
    }

    [Fact]
    public void StealWritesKeyOffInstrumentFrequencyThenKeyOnOnlyAfterCommit()
    {
        var (port, p) = Make();
        p.Apply(Ctl(0, 103, 1));
        for (int i = 0; i < 6; i++) p.Apply(On(0, 50 + i));
        port.Clear();
        p.Apply(On(1, 69)); // steals voice 0
        Assert.Equal(0xB0, port.Writes[0].Reg); // the old note's key off first
        Assert.Equal(0, port.Writes[0].Val & 0x20);
        Assert.Equal(0x20, port.Writes[1].Reg); // instrument follows the key off
        Assert.Equal((0xA0, 0x44), port.Writes[^2]);
        Assert.Equal((0xB0, 4 << 2 | 0x02), port.Writes[^1]); // block 4 fnum 580, key-on clear
        port.Clear();
        p.CommitPendingKeyOns();
        Assert.Equal([(0xB0, 0x32)], port.Writes.ToArray());
        port.Clear();
        p.CommitPendingKeyOns();
        Assert.Empty(port.Writes);
    }

    [Fact]
    public void NoteOffBeforeCommitCancelsThePendingKeyOn()
    {
        var (port, p) = Make();
        p.Apply(On(0, 60));
        p.Apply(On(0, 60)); // retrigger, pending
        p.Apply(Off(0, 60));
        port.Clear();
        p.CommitPendingKeyOns();
        Assert.Empty(port.Writes);
    }

    [Fact]
    public void ReleaseAllAndResetClearPendingKeyOns()
    {
        foreach (bool reset in new[] { false, true })
        {
            var (port, p) = Make();
            p.Apply(On(0, 60));
            p.Apply(On(0, 60));
            if (reset) p.Reset(); else p.ReleaseAll();
            port.Clear();
            p.CommitPendingKeyOns();
            Assert.Empty(port.Writes);
        }
    }

    [Fact]
    public void RetuneOfAPendingVoiceKeepsTheKeyOnPending()
    {
        var (port, p) = Make();
        p.Apply(On(0, 69));
        p.Apply(On(0, 69)); // pending
        port.Clear();
        p.Apply(Ctl(0, 104, 64));
        Assert.Equal(2, port.Writes.Count);
        Assert.Equal(0, port.Writes[1].Val & 0x20);
        port.Clear();
        p.CommitPendingKeyOns();
        var (b, fn) = Expect(0.5);
        Assert.Equal([(0xB0, 0x20 | b << 2 | fn >> 8)], port.Writes.ToArray());
    }

    [Fact]
    public void NoteOnOnAFreeVoiceKeysOnImmediately()
    {
        var (port, p) = Make();
        p.Apply(On(0, 60));
        Assert.Equal(0x20, port.Writes[^1].Val & 0x20);
        port.Clear();
        p.CommitPendingKeyOns();
        Assert.Empty(port.Writes);
    }

    [Fact]
    public void FreeVoicePreferenceIsTheOneReleasedLongestAgo()
    {
        var (port, p) = Make();
        // voices 0,1,2 used by three channels, released in the order 2, 0, 1; the playing channel (5) never used any
        p.Apply(On(0, 60)); p.Apply(On(1, 61)); p.Apply(On(2, 62));
        p.Apply(Off(2, 62)); p.Apply(Off(0, 60)); p.Apply(Off(1, 61));
        port.Clear();
        // never-used voices 3..8 are older than any released voice: voice 3 first
        p.Apply(On(5, 70));
        Assert.Contains(port.Writes, w => w.Reg == 0xB3);
        for (int ch = 6; ch < 11; ch++) p.Apply(On(ch, 71 + ch)); // voices 4..8 fill up
        port.Clear();
        p.Apply(On(5, 90)); // channel 5's own voice (3) is busy: take the voice released longest ago = voice 2
        Assert.Contains(port.Writes, w => w.Reg == 0xB2);
        port.Clear();
        p.Apply(On(5, 91)); // next: voice 0
        Assert.Contains(port.Writes, w => w.Reg == 0xB0);
    }

    // An instrument that peaks at once and decays away within a second, so a missed restart is audible as silence.
    private static readonly byte[] Pluck = [0x01, 0x01, 0x3F, 0x00, 0xFA, 0xFA, 0xF5, 0xF5, 0x00, 0x00, 0x00, 0, 0, 0, 0, 0];

    private static int Peak(Opl2Chip chip, int samples)
    {
        var buf = new short[samples];
        chip.RenderMono48k(buf);
        return buf.Max(x => Math.Abs((int)x));
    }

    private static (int First, int Second) RetriggerPeaks(bool commit)
    {
        var chip = new Opl2Chip();
        var p = new CmfPlayer(chip, MakeSong(Pluck));
        p.Reset();
        p.Apply(On(0, 69));
        int first = Peak(chip, 2000);
        Peak(chip, 46000); // about one second in
        p.Apply(On(0, 69)); // retrigger
        Peak(chip, 8);       // the chip sees the key off for some samples
        if (commit) p.CommitPendingKeyOns();
        return (first, Peak(chip, 2000));
    }

    [Fact]
    public void RetriggerRestartsTheEnvelopeOnTheRealChipOnlyAfterCommit()
    {
        var (first, second) = RetriggerPeaks(commit: true);
        Assert.True(first > 500, $"first note peak {first}");
        Assert.InRange(second, first * 0.7, first * 1.3);
        var (_, silent) = RetriggerPeaks(commit: false);
        Assert.True(silent < first * 0.7, $"no commit, peak {silent}");
    }
}

using Xunit;
using XargonNET.Assets;
using XargonNET.Audio;

namespace XargonNET.Tests;

public class CmfSongTests
{
    private static string Assets => AssetSet.FindAssetsDir();

    private static string FindReal(string name) =>
        Directory.EnumerateFiles(Assets).First(p => string.Equals(Path.GetFileName(p), name, StringComparison.OrdinalIgnoreCase));

    /// <summary>All 41 songs: 40 SONG_n.XR1/.XR2/.XR3 plus the demo song SONG_D.XR0.</summary>
    private static List<string> AllSongs() =>
        Directory.EnumerateFiles(Assets)
            .Where(p =>
            {
                var n = Path.GetFileName(p).ToUpperInvariant();
                return System.Text.RegularExpressions.Regex.IsMatch(n, @"^SONG_[0-9D]+\.XR[0-3]$");
            })
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .ToList();

    private static CmfSong LoadReal(string name) =>
        CmfSong.Load(FindReal(name)) ?? throw new InvalidOperationException(name + " did not load");

    /// <summary>Header of 0x2A bytes, two 16-byte instruments at 0x2A, music block at 0x4A.</summary>
    private static byte[] Build(byte[] music, int ticksPerQuarter = 48, int clock = 96, int tempo = 120)
    {
        var d = new byte[0x4A + music.Length];
        "CTMF"u8.CopyTo(d);
        d[4] = 1; d[5] = 1;
        void W(int o, int v) { d[o] = (byte)v; d[o + 1] = (byte)(v >> 8); }
        W(6, 0x2A); W(8, 0x4A); W(10, ticksPerQuarter); W(12, clock);
        W(0x24, 2); W(0x26, tempo);
        for (int i = 0; i < 32; i++) d[0x2A + i] = (byte)(i + 1);
        music.CopyTo(d, 0x4A);
        return d;
    }

    private static CmfSong Parse(byte[] data)
    {
        Assert.True(CmfSong.TryParse(data, out var s, out var err), err);
        return s;
    }

    [Fact]
    public void Song1HeaderAndEnd()
    {
        var s = LoadReal("SONG_1.XR1");
        Assert.Equal(10, s.Instruments.Count);
        Assert.All(s.Instruments, i => Assert.Equal(16, i.Length));
        Assert.Equal(48, s.TicksPerQuarter);
        Assert.Equal(96, s.TicksPerSecond);
        Assert.Equal(120, s.Tempo);
        Assert.Equal(9600, s.EndTick);
    }

    [Fact]
    public void Song9()
    {
        var s = LoadReal("SONG_9.XR1");
        Assert.Equal(12, s.Instruments.Count);
        Assert.Equal(8821, s.EndTick);
    }

    [Fact]
    public void Song0HasTwelveInstruments() => Assert.Equal(12, LoadReal("SONG_0.XR1").Instruments.Count);

    [Fact]
    public void DemoSong()
    {
        var s = LoadReal("SONG_D.XR0");
        Assert.Equal(8, s.Instruments.Count);
        Assert.Equal(58, s.TicksPerQuarter);
        Assert.Equal(96, s.TicksPerSecond);
        Assert.Equal(100, s.Tempo);
        Assert.Equal(3692, s.EndTick);
    }

    [Fact]
    public void InstrumentRecordsAreTheBytesAtTheInstrumentOffset()
    {
        var path = FindReal("SONG_1.XR1");
        var raw = File.ReadAllBytes(path);
        Assert.Equal(40, raw[6]);
        var s = CmfSong.Load(path)!;
        Assert.Equal(raw.AsSpan(40 + 16 * 3, 16).ToArray(), s.Instruments[3]);
    }

    [Fact]
    public void AllFortyOneSongsParseWithTheMeasuredTotals()
    {
        var files = AllSongs();
        Assert.Equal(41, files.Count);
        int on = 0, off = 0, prog = 0, ctl = 0, c103 = 0, c104 = 0, c105 = 0;
        foreach (var f in files)
        {
            var s = CmfSong.Load(f);
            Assert.NotNull(s);
            long prev = 0;
            foreach (var e in s.Events)
            {
                Assert.True(e.Tick >= prev, f);
                prev = e.Tick;
                Assert.InRange(e.Channel, 0, 15);
                switch (e.Kind)
                {
                    case CmfEventKind.NoteOn: on++; Assert.True(e.Data2 > 0); break;
                    case CmfEventKind.NoteOff: off++; break;
                    case CmfEventKind.ProgramChange: prog++; break;
                    case CmfEventKind.Controller:
                        ctl++;
                        if (e.Data1 == 103) c103++;
                        if (e.Data1 == 104) c104++;
                        if (e.Data1 == 105) c105++;
                        break;
                }
            }
            Assert.True(s.EndTick >= prev, f);
        }
        Assert.Equal(62054, on);
        Assert.Equal(62054, off);
        Assert.Equal(829, prog);
        Assert.Equal(628, ctl);
        Assert.Equal(41, c103);
        Assert.Equal(192, c104);
        Assert.Equal(395, c105);
    }

    [Fact]
    public void RhythmControllerAtTickZeroInEverySong()
    {
        foreach (var f in AllSongs())
        {
            var s = CmfSong.Load(f)!;
            Assert.Contains(s.Events, e => e.Kind == CmfEventKind.Controller && e.Data1 == 103 && e.Tick == 0);
        }
    }

    [Fact]
    public void RunningStatusIsHonoured()
    {
        // 90 3C 40 | delta 5, running: 3E 50 | delta 0 running: 40 00 | end
        var s = Parse(Build([0x00, 0x90, 0x3C, 0x40, 0x05, 0x3E, 0x50, 0x00, 0x40, 0x00, 0x00, 0xFF, 0x2F, 0x00]));
        Assert.Equal(
            [new CmfEvent(0, CmfEventKind.NoteOn, 0, 0x3C, 0x40), new CmfEvent(5, CmfEventKind.NoteOn, 0, 0x3E, 0x50), new CmfEvent(5, CmfEventKind.NoteOff, 0, 0x40, 0)],
            s.Events);
        Assert.Equal(5, s.EndTick);
    }

    [Fact]
    public void VelocityZeroNoteOnIsNoteOff()
    {
        var s = Parse(Build([0x00, 0x93, 0x30, 0x00, 0x01, 0x83, 0x30, 0x20, 0x00, 0xFF, 0x2F, 0x00]));
        Assert.Equal(new CmfEvent(0, CmfEventKind.NoteOff, 3, 0x30, 0), s.Events[0]);
        Assert.Equal(CmfEventKind.NoteOff, s.Events[1].Kind);
        Assert.Equal(1, s.Events[1].Tick);
    }

    [Fact]
    public void MultiByteDeltasAndProgramAndController()
    {
        // delta 0x81 0x00 = 128; C2 07 (program, 1 data byte); delta 0xFF 0x7F = 16383; B1 68 05
        var s = Parse(Build([0x81, 0x00, 0xC2, 0x07, 0xFF, 0x7F, 0xB1, 0x68, 0x05, 0x00, 0xFF, 0x2F, 0x00]));
        Assert.Equal(new CmfEvent(128, CmfEventKind.ProgramChange, 2, 7, 0), s.Events[0]);
        Assert.Equal(new CmfEvent(128 + 16383, CmfEventKind.Controller, 1, 0x68, 5), s.Events[1]);
        Assert.Equal(128 + 16383, s.EndTick);
    }

    [Fact]
    public void PitchBendAndSysexAndMetaAreSkippedWithoutDesync()
    {
        var s = Parse(Build(
        [
            0x00, 0xE0, 0x01, 0x02,                   // pitch bend
            0x00, 0xD0, 0x05,                         // channel pressure (1 data byte)
            0x00, 0xA0, 0x3C, 0x10,                   // polyphonic pressure
            0x00, 0xF0, 0x03, 0x01, 0x02, 0xF7,       // sysex, length 3
            0x00, 0xFF, 0x51, 0x03, 0x07, 0xA1, 0x20, // tempo meta
            0x02, 0x90, 0x3C, 0x40,                   // note-on after the meta (status given again)
            0x00, 0xFF, 0x2F, 0x00,
        ]));
        Assert.Equal([new CmfEvent(2, CmfEventKind.NoteOn, 0, 0x3C, 0x40)], s.Events);
        Assert.Equal(2, s.EndTick);
    }

    [Fact]
    public void MetaCancelsRunningStatus()
    {
        // after a meta event a bare data byte has no running status: the stream ends, earlier events are kept
        var s = Parse(Build([0x00, 0x90, 0x3C, 0x40, 0x00, 0xFF, 0x01, 0x00, 0x04, 0x3E, 0x40, 0x00, 0xFF, 0x2F, 0x00]));
        Assert.Single(s.Events);
        Assert.Equal(0, s.EndTick);
    }

    [Fact]
    public void MissingEndMarkerUsesLastEventTick()
    {
        var s = Parse(Build([0x00, 0x90, 0x3C, 0x40, 0x0A, 0x80, 0x3C, 0x00]));
        Assert.Equal(2, s.Events.Count);
        Assert.Equal(10, s.EndTick);
    }

    [Fact]
    public void UnknownStatusAndStrayDataStopGracefullyKeepingEarlierEvents()
    {
        var a = Parse(Build([0x00, 0x90, 0x3C, 0x40, 0x01, 0xF4, 0x00, 0x90, 0x3E, 0x40]));
        Assert.Single(a.Events);
        // a stream with no events at all is not playable
        Assert.False(CmfSong.TryParse(Build([0x01, 0x3C, 0x40]), out _, out var err));
        Assert.False(string.IsNullOrEmpty(err));
    }

    [Fact]
    public void TruncatedFileIsNotPlayableNotAnException()
    {
        var raw = File.ReadAllBytes(FindReal("SONG_1.XR1"));
        Assert.Equal(200, raw[8] | raw[9] << 8);
        var full = CmfSong.Load(FindReal("SONG_1.XR1"))!;
        int previous = 0;
        for (int n = 0; n <= raw.Length; n++)
        {
            bool ok = CmfSong.TryParse(raw.AsSpan(0, n), out var s, out var err);
            if (n <= 200)
            {
                Assert.False(ok, "prefix " + n);
                Assert.False(string.IsNullOrEmpty(err));
                continue;
            }
            if (!ok) { Assert.Equal(0, previous); Assert.False(string.IsNullOrEmpty(err)); continue; }
            Assert.NotEmpty(s.Events);
            Assert.True(s.Events.Count >= previous, "monotonic at " + n);
            Assert.Equal(full.Events.Take(s.Events.Count), s.Events);
            previous = s.Events.Count;
        }
        Assert.True(previous > 0);
        Assert.Equal(full.Events.Count, previous);
        Assert.Equal(10, CmfSong.Load(FindReal("SONG_1.XR1"))!.Instruments.Count);
    }

    [Fact]
    public void FuzzedSongsNeverThrow()
    {
        var rng = new Random(12345);
        var path1 = FindReal("SONG_1.XR1");
        var raw1 = File.ReadAllBytes(path1);
        for (int n = 0; n <= 400; n++) CmfSong.TryParse(raw1.AsSpan(0, n), out _, out _);
        var files = AllSongs();
        var sample = new List<byte[]> { raw1 };
        for (int i = 0; i < 8; i++) sample.Add(File.ReadAllBytes(files[rng.Next(files.Count)]));
        foreach (var raw in sample)
        {
            int music = raw[8] | raw[9] << 8;
            for (int i = 0; i < 200; i++)
            {
                var copy = (byte[])raw.Clone();
                switch (i % 4)
                {
                    case 0: copy[rng.Next(copy.Length)] = (byte)rng.Next(256); break;
                    case 1: // several bytes anywhere
                        for (int k = rng.Next(2, 8); k > 0; k--) copy[rng.Next(copy.Length)] = (byte)rng.Next(256);
                        break;
                    case 2: // VLQ-targeted: continuation bytes in the music block
                        for (int k = rng.Next(1, 6); k > 0; k--) copy[music + rng.Next(copy.Length - music)] = rng.Next(2) == 0 ? (byte)0xFF : (byte)0x80;
                        break;
                    default: // a run of continuation bytes
                        int at = music + rng.Next(copy.Length - music - 8);
                        for (int k = 0; k < 6; k++) copy[at + k] = 0xFF;
                        break;
                }
                CmfSong.TryParse(copy, out _, out _);
                CmfSong.TryParse(copy.AsSpan(0, rng.Next(copy.Length)), out _, out _);
            }
        }
    }

    [Fact]
    public void ThreeAndFourByteDeltasDecodeExactly()
    {
        // 0x81 0x80 0x00 = 16384 ; 0xFF 0xFF 0xFF 0x7F = 0x0FFFFFFF ; then 0x90 events
        var s = Parse(Build(
        [
            0x81, 0x80, 0x00, 0x90, 0x3C, 0x40,
            0xFF, 0xFF, 0xFF, 0x7F, 0x3C, 0x00,
            0xFF, 0xFF, 0xFF, 0x7F, 0x3E, 0x40,
            0x00, 0xFF, 0x2F, 0x00,
        ], ticksPerQuarter: 4800, tempo: 12000)); // a fast tick rate keeps 5.4e8 ticks inside the 24 h limit
        Assert.Equal(16384, s.Events[0].Tick);
        Assert.Equal(16384 + 0x0FFFFFFFL, s.Events[1].Tick);
        Assert.Equal(16384 + 2 * 0x0FFFFFFFL, s.Events[2].Tick);
        Assert.Equal(16384 + 2 * 0x0FFFFFFFL, s.EndTick);
        // a fifth continuation byte is invalid: stream ends, earlier events kept
        var t = Parse(Build([0x00, 0x90, 0x3C, 0x40, 0xFF, 0xFF, 0xFF, 0xFF, 0x7F, 0x3C, 0x00]));
        Assert.Single(t.Events);
    }

    private static byte[] Build10(byte[] music, int count = 2)
    {
        var d = new byte[0x45 + music.Length];
        "CTMF"u8.CopyTo(d);
        d[4] = 0; d[5] = 1;
        void W(int o, int v) { d[o] = (byte)v; d[o + 1] = (byte)(v >> 8); }
        W(6, 0x25); W(8, 0x45); W(10, 48); W(12, 96);
        d[0x24] = (byte)count;
        for (int i = 0; i < 32; i++) d[0x25 + i] = (byte)(i + 100);
        music.CopyTo(d, 0x45);
        return d;
    }

    [Fact]
    public void Version10HeaderHasEightBitCountAndDefaultTempo()
    {
        // instrument block starts at 0x25, right after the count: byte 0x25 must not leak into the count
        var s = Parse(Build10([0x00, 0x90, 0x3C, 0x40, 0x04, 0xFF, 0x2F, 0x00]));
        Assert.Equal(2, s.Instruments.Count);
        Assert.Equal(120, s.Tempo);
        Assert.Equal(48, s.TicksPerQuarter);
        Assert.Equal(96, s.TicksPerSecond);
        Assert.Equal(100, s.Instruments[0][0]);
        Assert.Equal(115, s.Instruments[0][15]);
        Assert.Equal(116, s.Instruments[1][0]);
        Assert.Equal([new CmfEvent(0, CmfEventKind.NoteOn, 0, 0x3C, 0x40)], s.Events);
        Assert.Equal(4, s.EndTick);
    }

    [Fact]
    public void Version10MusicOffsetMayFollowTheShortHeader()
    {
        // header of 0x25 bytes, no instruments, music directly at 0x25
        var d = new byte[0x25 + 4];
        "CTMF"u8.CopyTo(d);
        d[5] = 1; d[6] = 0x25; d[8] = 0x25; d[10] = 48; d[12] = 96;
        d[0x25] = 0x00; d[0x26] = 0x90; d[0x27] = 0x3C; d[0x28] = 0x40;
        var s = Parse(d);
        Assert.Empty(s.Instruments);
        Assert.Single(s.Events);
        // the same bytes read as 1.1 are rejected (music offset inside the 40-byte header)
        d[4] = 1;
        Assert.False(CmfSong.TryParse(d, out _, out _));
        // and a 1.0 file shorter than 0x25 is rejected
        d[4] = 0;
        Assert.False(CmfSong.TryParse(d.AsSpan(0, 0x24), out _, out _));
    }

    [Fact]
    public void BadSignatureOffsetsOrZeroTickRateAreRejected()
    {
        var good = Build([0x00, 0x90, 0x3C, 0x40]);
        Assert.True(CmfSong.TryParse(good, out _, out _));

        void Rejected(Action<byte[]> corrupt)
        {
            var d = (byte[])good.Clone();
            corrupt(d);
            Assert.False(CmfSong.TryParse(d, out _, out var err));
            Assert.False(string.IsNullOrEmpty(err));
            Assert.DoesNotContain('\n', err);
        }
        Rejected(d => d[0] = (byte)'X');
        Rejected(d => { d[8] = 0xFF; d[9] = 0x7F; });        // music offset beyond the file
        Rejected(d => { d[8] = (byte)d.Length; d[9] = 0; }); // music offset at the end: nothing to read
        Rejected(d => { d[8] = 4; d[9] = 0; });              // music offset inside the header
        Rejected(d => { d[10] = 0; d[11] = 0; });            // zero ticks per quarter
        Rejected(d => { d[12] = 0; d[13] = 0; });            // zero clock
        Rejected(d => d[5] = 9);                             // unknown major version
        Assert.False(CmfSong.TryParse([], out _, out _));
    }

    [Fact]
    public void HugeInstrumentCountIsCappedByTheFile()
    {
        var d = Build([0x00, 0x90, 0x3C, 0x40]);
        d[0x24] = 0xFF; d[0x25] = 0xFF;
        var s = Parse(d);
        Assert.Equal((d.Length - 0x2A) / 16, s.Instruments.Count);
        d[6] = 0xFF; d[7] = 0xFF; // instrument block outside the file
        Assert.Empty(Parse(d).Instruments);
    }

    [Fact]
    public void HostileEventCountIsCapped()
    {
        // first event with its own status, then 1.1 million running-status events
        var list = new List<byte> { 0x00, 0x90, 0x3C, 0x40 };
        for (int i = 0; i < 1_100_000; i++) { list.Add(0x00); list.Add(0x3C); list.Add(0x40); }
        var s = Parse(Build(list.ToArray()));
        Assert.Equal(CmfSong.MaxEvents, s.Events.Count);
    }

    [Fact]
    public void LoadOfMissingFileIsNull()
    {
        Assert.Null(CmfSong.Load(Path.Combine(Path.GetTempPath(), "no-such-dir-" + Guid.NewGuid(), "SONG_1.XR1")));
        var junk = Path.GetTempFileName();
        try { Assert.Null(CmfSong.Load(junk)); } finally { File.Delete(junk); }
        Assert.Null(CmfSong.Load(Path.GetTempPath())); // a directory
    }
}

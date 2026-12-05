namespace XargonNET.Audio;

public enum CmfEventKind { NoteOn, NoteOff, ProgramChange, Controller }

public readonly record struct CmfEvent(long Tick, CmfEventKind Kind, int Channel, int Data1, int Data2);

/// <summary>A Creative Music Format song: header values, instrument records and the decoded event list.</summary>
public sealed class CmfSong
{
    public const int MaxEvents = 1_000_000;

    public int TicksPerQuarter { get; private init; }
    public int Tempo { get; private init; }
    public int TicksPerSecond { get; private init; }
    public long EndTick { get; private init; }
    public IReadOnlyList<byte[]> Instruments { get; private init; } = [];
    public IReadOnlyList<CmfEvent> Events { get; private init; } = [];

    /// <summary>The last tick a playable song may use: 24 hours at the tempo (1440 * tempo * ticks per quarter; a tempo of 0 counts as 120).
    /// Beyond it the exact sample-time arithmetic of <see cref="MusicSource"/> could overflow.</summary>
    internal static long MaxTickFor(int tempo, int ticksPerQuarter) =>
        1440L * (tempo > 0 ? tempo : 120) * Math.Max(1, ticksPerQuarter);

    /// <summary>A copy of this song with another event list (tests use it to mute channels).</summary>
    internal CmfSong WithEvents(IReadOnlyList<CmfEvent> events, long? endTick = null) => new()
    {
        TicksPerQuarter = TicksPerQuarter,
        Tempo = Tempo,
        TicksPerSecond = TicksPerSecond,
        EndTick = endTick ?? EndTick,
        Instruments = Instruments,
        Events = events,
    };

    /// <summary>Loads an already resolved path; null for any failure (missing, unreadable, unplayable). Never throws.</summary>
    public static CmfSong? Load(string path)
    {
        try
        {
            return TryParse(File.ReadAllBytes(path), out var song, out _) ? song : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// Parses a song. The header must be valid and the music block inside the file. A damaged or truncated
    /// event stream is not fatal: the song is playable with the events read before the damage, as long as
    /// there is at least one. The instrument count is capped by the records that fit in the file.
    /// </summary>
    public static bool TryParse(ReadOnlySpan<byte> data, out CmfSong song, out string error)
    {
        song = null!;
        // Format description (moddingwiki CMF_Format): version bytes are minor, major. Version 1.0 has a 37-byte
        // header with an 8-bit instrument count at 0x24 and no tempo field; 1.1 has a 40-byte header with a
        // 16-bit count at 0x24 and the basic tempo at 0x26. Any minor other than 0 is read as 1.1.
        bool v10 = data.Length > 4 && data[4] == 0;
        int headerLen = v10 ? 0x25 : 0x28;
        if (data.Length < headerLen) { error = "file too short for a CMF header"; return false; }
        if (data[0] != 'C' || data[1] != 'T' || data[2] != 'M' || data[3] != 'F') { error = "missing CTMF signature"; return false; }
        if (data[5] != 1) { error = "unsupported CMF major version"; return false; }

        int instOffset = U16(data, 6);
        int musicOffset = U16(data, 8);
        int ticksPerQuarter = U16(data, 10);
        int clock = U16(data, 12);
        if (ticksPerQuarter == 0 || clock == 0) { error = "zero tick rate"; return false; }
        if (musicOffset < headerLen || musicOffset >= data.Length) { error = "music block outside the file"; return false; }

        int declared = v10 ? data[0x24] : U16(data, 0x24);
        int tempo = v10 ? 120 : U16(data, 0x26);
        int fit = instOffset >= data.Length ? 0 : (data.Length - instOffset) / 16;
        var instruments = new List<byte[]>(Math.Min(declared, fit));
        for (int i = 0; i < declared && i < fit; i++)
            instruments.Add(data.Slice(instOffset + i * 16, 16).ToArray());

        var events = new List<CmfEvent>();
        long endTick = ReadEvents(data, musicOffset, events);
        if (events.Count == 0) { error = "no events in the music block"; return false; }
        if (endTick < 0) endTick = events[^1].Tick;
        if (endTick > MaxTickFor(tempo, ticksPerQuarter)) { error = "song longer than 24 hours at its own tempo"; return false; }

        song = new CmfSong
        {
            TicksPerQuarter = ticksPerQuarter,
            Tempo = tempo,
            TicksPerSecond = clock,
            EndTick = endTick,
            Instruments = instruments,
            Events = events,
        };
        error = "";
        return true;
    }

    private static int U16(ReadOnlySpan<byte> d, int o) => d[o] | d[o + 1] << 8;

    // Returns the tick of the end-of-track meta, or -1 when the stream ended some other way.
    private static long ReadEvents(ReadOnlySpan<byte> d, int pos, List<CmfEvent> events)
    {
        long tick = 0;
        int running = 0;
        while (events.Count < MaxEvents)
        {
            // delta time: up to 4 bytes, 7 bits each, high bit continues
            long delta = 0;
            int n = 0;
            while (true)
            {
                if (pos >= d.Length) return -1;
                byte b = d[pos++];
                delta = delta << 7 | (uint)(b & 0x7F);
                if ((b & 0x80) == 0) break;
                if (++n == 4) return -1;
            }
            tick += delta;
            if (pos >= d.Length) return -1;

            int status = d[pos];
            if (status >= 0x80) pos++;
            else if (running != 0) status = running;
            else return -1;

            if (status == 0xFF)
            {
                running = 0;
                if (pos >= d.Length) return -1;
                int type = d[pos++];
                if (!ReadVlq(d, ref pos, out int len) || len > d.Length - pos) return -1;
                pos += len;
                if (type == 0x2F) return tick;
                continue;
            }
            if (status == 0xF0 || status == 0xF7)
            {
                running = 0;
                if (!ReadVlq(d, ref pos, out int len) || len > d.Length - pos) return -1;
                pos += len;
                continue;
            }
            if (status >= 0xF0) return -1; // undefined system messages

            running = status;
            int kind = status >> 4, ch = status & 15;
            int need = kind == 0xC || kind == 0xD ? 1 : 2;
            if (pos + need > d.Length) return -1;
            int d1 = d[pos], d2 = need == 2 ? d[pos + 1] : 0;
            pos += need;
            if ((d1 | d2) >= 0x80) return -1; // a status byte where data was expected: desynchronised

            switch (kind)
            {
                case 0x8: events.Add(new CmfEvent(tick, CmfEventKind.NoteOff, ch, d1, d2)); break;
                case 0x9:
                    events.Add(new CmfEvent(tick, d2 == 0 ? CmfEventKind.NoteOff : CmfEventKind.NoteOn, ch, d1, d2));
                    break;
                case 0xB: events.Add(new CmfEvent(tick, CmfEventKind.Controller, ch, d1, d2)); break;
                case 0xC: events.Add(new CmfEvent(tick, CmfEventKind.ProgramChange, ch, d1, 0)); break;
                // 0xA polyphonic pressure, 0xD channel pressure, 0xE pitch bend: consumed and ignored
            }
        }
        return -1;
    }

    private static bool ReadVlq(ReadOnlySpan<byte> d, ref int pos, out int value)
    {
        value = 0;
        for (int n = 0; n < 4; n++)
        {
            if (pos >= d.Length) return false;
            byte b = d[pos++];
            value = value << 7 | (b & 0x7F);
            if ((b & 0x80) == 0) return true;
        }
        return false;
    }
}

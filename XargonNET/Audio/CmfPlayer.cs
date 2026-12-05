namespace XargonNET.Audio;

/// <summary>
/// CMF sequencer back end: turns song events (note on/off, program change, controllers) into OPL2 register
/// writes. Channels 11-15 are the five drums (bass, snare, tom-tom, cymbal, hi-hat) while rhythm mode (controller
/// 103) is on and ordinary melodic channels while it is off. <see cref="Apply"/> allocates nothing,
/// so it can run on the audio thread.
/// <para>
/// Deferred key-on: the OPL2 only restarts an envelope when it sees the key off for at least one output sample
/// before the key on. A retrigger or a steal (a voice that is still keyed) therefore writes the key-off, the
/// instrument and the frequency with key-on CLEAR and leaves the key-on pending. The driver must call
/// <see cref="CommitPendingKeyOns"/> after at least one chip sample has been generated since those events
/// were applied. A note on a free voice keys on immediately.
/// </para>
/// </summary>
public sealed class CmfPlayer
{
    private const int Channels = 16;
    private const int Voices = 9;

    // Modulator operator register offset of each OPL2 voice; the carrier is the modulator offset + 3.
    private static readonly int[] ModOffset = [0, 1, 2, 8, 9, 10, 16, 17, 18];

    // Used for a channel whose instrument is unknown (song without instruments): attack rate 0 on both
    // operators means the envelope never leaves silence, and the levels are at their quietest as well.
    private static readonly byte[] SilentInstrument = [0x01, 0x01, 0x3F, 0x3F, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0, 0, 0, 0, 0];

    private readonly IOplPort _port;
    private readonly CmfSong _song;
    private readonly bool _retune;

    private bool _rhythm;
    private readonly int[] _program = new int[Channels];      // index into the song's instruments; -1 = none chosen yet
    private readonly int[] _fineOffset = new int[Channels];   // 1/128 semitone, signed
    private readonly int[] _lastVoice = new int[Channels];    // voice the channel used last; -1 = none

    private readonly bool[] _sounding = new bool[Voices];
    private readonly int[] _voiceChannel = new int[Voices];
    private readonly int[] _voiceNote = new int[Voices];
    private readonly long[] _voiceAge = new long[Voices];     // note-on sequence number; the smallest is the oldest
    private readonly int[] _voiceB0 = new int[Voices];        // last value written to 0xB0+voice, without the key-on bit
    private readonly bool[] _pendingKeyOn = new bool[Voices]; // key-off done, key-on waiting for CommitPendingKeyOns
    private readonly long[] _voiceReleased = new long[Voices]; // release sequence number; 0 = never used
    private long _clock;
    private long _releaseClock;

    // Register 0xBD bit 7 is the AM (tremolo) depth and bit 6 the vibrato depth; they are OR'ed into every 0xBD write.
    // Whether the original CMF driver sets them is a question for the listening test: tune by ear (0 = both shallow).
    private const int DepthBits = 0;

    // Rhythm mode drums, indexed by channel - 11 (bass, snare, tom, cymbal, hi-hat). Drum d owns BD bit 4 - d.
    private int _bd;                                          // drum key bits of register 0xBD (bits 4..0), without bit 5
    private int _pendingBd;                                   // drum bits waiting for CommitPendingKeyOns
    private readonly int[] _drumNote = new int[5];            // note of the drum that is keyed; -1 = not keyed

    // Hardware voice and operator offset(s) of each drum. Voice 6 = bass drum (both operators: modulator slot 0x10
    // and carrier slot 0x13); voice 7 = hi-hat (modulator-slot operator 0x11) and snare (carrier-slot operator 0x14);
    // voice 8 = tom-tom (modulator-slot operator 0x12) and top cymbal (carrier-slot operator 0x15).
    private static readonly int[] DrumVoice = [6, 7, 8, 8, 7];
    private static readonly int[] DrumOperator = [0x10, 0x14, 0x12, 0x15, 0x11];

    public CmfPlayer(IOplPort port, CmfSong song, bool retuneSoundingNotes = true)
    {
        _port = port;
        _song = song;
        _retune = retuneSoundingNotes;
        ForgetState();
    }

    /// <summary>Writes the chip's initial state (waveform select on, rhythm and drums off, every voice keyed
    /// off) and forgets all voices, instruments and fine offsets.</summary>
    public void Reset()
    {
        _port.WriteReg(0x01, 0x20);
        _port.WriteReg(0xBD, DepthBits);
        for (int v = 0; v < Voices; v++) _port.WriteReg(0xB0 + v, 0x00);
        ForgetState();
    }

    private void ForgetState()
    {
        _rhythm = false;
        for (int c = 0; c < Channels; c++) { _program[c] = -1; _fineOffset[c] = 0; _lastVoice[c] = -1; }
        for (int v = 0; v < Voices; v++) { _sounding[v] = false; _voiceChannel[v] = -1; _voiceNote[v] = -1; _voiceAge[v] = 0; _voiceB0[v] = 0; _pendingKeyOn[v] = false; _voiceReleased[v] = 0; }
        _clock = 0;
        _releaseClock = 0;
        _bd = 0;
        _pendingBd = 0;
        for (int d = 0; d < 5; d++) _drumNote[d] = -1;
    }

    /// <summary>True while a retriggered or stolen note (melodic or drum) waits for <see cref="CommitPendingKeyOns"/>.</summary>
    internal bool HasPendingKeyOns
    {
        get
        {
            if (_pendingBd != 0) return true;
            for (int v = 0; v < Voices; v++) if (_pendingKeyOn[v]) return true;
            return false;
        }
    }

    /// <summary>Key off every sounding voice (keeping its frequency bits so the release tail has the right pitch)
    /// and clear the drum keys when rhythm mode is on.</summary>
    public void ReleaseAll()
    {
        for (int v = 0; v < Voices; v++)
            if (_sounding[v]) KeyOff(v);
        if (_rhythm)
        {
            _bd = 0;
            _pendingBd = 0;
            for (int d = 0; d < 5; d++) _drumNote[d] = -1;
            _port.WriteReg(0xBD, (byte)(0x20 | DepthBits));
        }
    }

    /// <summary>
    /// Writes the deferred key-on of every voice that was retriggered or stolen since the last call (key-off, new
    /// instrument and frequency were already written). Contract: call it once at least one chip sample has been
    /// generated after the events were applied, so the chip has seen the key off; calling it earlier gives no
    /// envelope restart. Writes nothing when nothing is pending.
    /// </summary>
    public void CommitPendingKeyOns()
    {
        for (int v = 0; v < Voices; v++)
        {
            if (!_pendingKeyOn[v]) continue;
            _pendingKeyOn[v] = false;
            _port.WriteReg(0xB0 + v, (byte)(_voiceB0[v] | 0x20));
        }
        if (_pendingBd != 0)
        {
            _bd |= _pendingBd;
            _pendingBd = 0;
            _port.WriteReg(0xBD, (byte)(0x20 | DepthBits | _bd));
        }
    }

    public void Apply(in CmfEvent e)
    {
        int ch = e.Channel;
        if ((uint)ch >= Channels) return;
        switch (e.Kind)
        {
            case CmfEventKind.NoteOn:
                if (e.Data2 <= 0) NoteOff(ch, e.Data1); // velocity 0 is a note-off, as in MIDI
                else NoteOn(ch, e.Data1, e.Data2);
                break;
            case CmfEventKind.NoteOff:
                NoteOff(ch, e.Data1);
                break;
            case CmfEventKind.ProgramChange:
                // An index outside the table keeps the previous choice (or the default).
                if ((uint)e.Data1 < (uint)_song.Instruments.Count) _program[ch] = e.Data1;
                break;
            case CmfEventKind.Controller:
                Controller(ch, e.Data1, e.Data2);
                break;
        }
    }

    private bool IsPercussion(int ch) => _rhythm && ch >= 11;

    private int MelodicVoices => _rhythm ? 6 : 9;

    private void Controller(int ch, int controller, int value)
    {
        switch (controller)
        {
            case 103:
                SetRhythm(value != 0);
                break;
            case 104:
                SetOffset(ch, Math.Clamp(value, 0, 127));
                break;
            case 105:
                SetOffset(ch, -Math.Clamp(value, 0, 127));
                break;
            // 102 (song position marker) and everything else: ignored
        }
    }

    private void SetRhythm(bool on)
    {
        if (on == _rhythm) return;
        _rhythm = on;
        _bd = 0;
        _pendingBd = 0;
        for (int d = 0; d < 5; d++) _drumNote[d] = -1;
        _port.WriteReg(0xBD, (byte)((on ? 0x20 : 0x00) | DepthBits));
        if (on)
        {
            // voices 6-8 now belong to the drums: stop any melodic note held there
            for (int v = 6; v < Voices; v++)
                if (_sounding[v]) { KeyOff(v); _voiceChannel[v] = -1; }
            // channels 11-15 are drums from now on: a melodic note they still hold would never see its note-off
            for (int v = 0; v < 6; v++)
                if (_sounding[v] && _voiceChannel[v] >= 11) KeyOff(v);
        }
    }

    private static int DrumIndex(int ch) => ch - 11;

    private void DrumOn(int ch, int note, int velocity)
    {
        int d = DrumIndex(ch), voice = DrumVoice[d], bit = 1 << (4 - d);
        bool setNow = (_bd & bit) == 0 && (_pendingBd & bit) == 0;
        if ((_bd & bit) != 0)
        {
            // retrigger: key the drum off now, key it on again at CommitPendingKeyOns (after >= 1 chip sample)
            _bd &= ~bit;
            _pendingBd |= bit;
            _port.WriteReg(0xBD, (byte)(0x20 | DepthBits | _bd));
        }
        LoadDrumInstrument(d, ch, velocity);
        // Pitch of the shared voice (last note wins), key-on bit of 0xB0+voice kept CLEAR: in rhythm mode the drum
        // is keyed only through 0xBD.
        ComputeFrequency(note, _fineOffset[ch], out int block, out int fnum);
        _port.WriteReg(0xA0 + voice, (byte)(fnum & 0xFF));
        _port.WriteReg(0xB0 + voice, (byte)(block << 2 | fnum >> 8));
        _drumNote[d] = note;
        if (setNow)
        {
            _bd |= bit;
            _port.WriteReg(0xBD, (byte)(0x20 | DepthBits | _bd));
        }
    }

    private void DrumOff(int ch, int note)
    {
        int d = DrumIndex(ch), bit = 1 << (4 - d);
        if (_drumNote[d] != note) return; // a note-off for a note that is not sounding is ignored
        _drumNote[d] = -1;
        _pendingBd &= ~bit;
        if ((_bd & bit) == 0) return;
        _bd &= ~bit;
        _port.WriteReg(0xBD, (byte)(0x20 | DepthBits | _bd));
    }

    /// <summary>
    /// Percussion instruments (CMF description): the bass drum uses both operators of the record, every other drum
    /// uses the record's MODULATOR half only, written to the drum's hardware operator (which for the snare and the
    /// cymbal is the carrier slot of their voice). The feedback/connection byte goes to the drum's voice.
    /// </summary>
    private void LoadDrumInstrument(int d, int ch, int velocity)
    {
        int prog = _program[ch];
        if (prog < 0 && _song.Instruments.Count > 0) prog = 0;
        byte[] r = prog >= 0 && _song.Instruments[prog].Length >= 11 ? _song.Instruments[prog] : SilentInstrument;
        int voice = DrumVoice[d], o = DrumOperator[d];
        int att = VelocityToAttenuation(velocity);

        if (d == 0)
        {
            int c = o + 3;
            bool additive = (r[10] & 1) != 0;
            WriteOperator(o, r[0], additive ? Attenuate(r[2], att) : r[2], r[4], r[6], r[8]);
            WriteOperator(c, r[1], Attenuate(r[3], att), r[5], r[7], r[9]);
        }
        else
        {
            WriteOperator(o, r[0], Attenuate(r[2], att), r[4], r[6], r[8]);
        }
        _port.WriteReg(0xC0 + voice, (byte)(r[10] & 0x0F));
    }

    private void WriteOperator(int o, int characteristic, int scale, int attackDecay, int sustainRelease, int wave)
    {
        _port.WriteReg(0x20 + o, (byte)characteristic);
        _port.WriteReg(0x40 + o, (byte)scale);
        _port.WriteReg(0x60 + o, (byte)attackDecay);
        _port.WriteReg(0x80 + o, (byte)sustainRelease);
        _port.WriteReg(0xE0 + o, (byte)(wave & 3));
    }

    private void SetOffset(int ch, int offset128)
    {
        _fineOffset[ch] = offset128;
        if (!_retune) return;
        for (int v = 0; v < Voices; v++)
        {
            if (!_sounding[v] || _voiceChannel[v] != ch) continue;
            WriteFrequency(v, _voiceNote[v], offset128, keyOn: !_pendingKeyOn[v]);
        }
    }

    private void NoteOn(int ch, int note, int velocity)
    {
        if ((uint)note > 127) return;
        velocity = Math.Min(velocity, 127);
        if (IsPercussion(ch)) { DrumOn(ch, note, velocity); return; }

        int voice = FindSoundingVoice(ch, note);
        if (voice < 0) voice = Allocate(ch);

        // A voice that is still keyed (retrigger or steal) is keyed off and its key-on deferred until
        // CommitPendingKeyOns: the chip only restarts the envelope after it has seen the key off for a sample.
        bool defer = _sounding[voice];
        if (defer && !_pendingKeyOn[voice]) KeyOff(voice);

        LoadInstrument(voice, ch, velocity);
        _sounding[voice] = true;
        _voiceChannel[voice] = ch;
        _voiceNote[voice] = note;
        _voiceAge[voice] = ++_clock;
        _lastVoice[ch] = voice;
        _pendingKeyOn[voice] = defer;
        WriteFrequency(voice, note, _fineOffset[ch], keyOn: !defer);
    }

    private void NoteOff(int ch, int note)
    {
        if (IsPercussion(ch)) { DrumOff(ch, note); return; }
        int voice = FindSoundingVoice(ch, note);
        if (voice >= 0) KeyOff(voice); // a note-off for a note that is not sounding is ignored
    }

    private int FindSoundingVoice(int ch, int note)
    {
        int n = MelodicVoices;
        for (int v = 0; v < n; v++)
            if (_sounding[v] && _voiceChannel[v] == ch && _voiceNote[v] == note) return v;
        return -1;
    }

    // The channel's last voice if free, else the free melodic voice released longest ago (never-used voices
    // first, lowest index on ties, so release tails are cut as late as possible), else the oldest sounding note.
    private int Allocate(int ch)
    {
        int n = MelodicVoices;
        int last = _lastVoice[ch];
        if ((uint)last < (uint)n && !_sounding[last]) return last;
        int best = -1;
        for (int v = 0; v < n; v++)
            if (!_sounding[v] && (best < 0 || _voiceReleased[v] < _voiceReleased[best])) best = v;
        if (best >= 0) return best;
        int oldest = 0;
        for (int v = 1; v < n; v++)
            if (_voiceAge[v] < _voiceAge[oldest]) oldest = v;
        return oldest;
    }

    private void KeyOff(int voice)
    {
        _sounding[voice] = false;
        _pendingKeyOn[voice] = false;
        _voiceReleased[voice] = ++_releaseClock;
        _port.WriteReg(0xB0 + voice, (byte)_voiceB0[voice]);
    }

    /// <summary>Writes 0xA0/0xB0 for the note plus the channel's fine offset; the key-on bit goes in the 0xB0 write.</summary>
    private void WriteFrequency(int voice, int note, int offset128, bool keyOn)
    {
        ComputeFrequency(note, offset128, out int block, out int fnum);
        int b0 = block << 2 | fnum >> 8;
        _voiceB0[voice] = b0;
        _port.WriteReg(0xA0 + voice, (byte)(fnum & 0xFF));
        _port.WriteReg(0xB0 + voice, (byte)(b0 | (keyOn ? 0x20 : 0)));
    }

    /// <summary>
    /// freq = 440 * 2^((note - 69 + offset/128) / 12); fnum = round(freq * 2^(20 - block) / 49716). The smallest
    /// block whose fnum fits in 10 bits is used (the largest fnum, i.e. the best resolution); notes outside
    /// the chip's range clamp to fnum 1..1023 and block 0..7.
    /// </summary>
    private static void ComputeFrequency(int note, int offset128, out int block, out int fnum)
    {
        double freq = 440.0 * Math.Pow(2.0, (note - 69 + offset128 / 128.0) / 12.0);
        for (block = 0; block < 8; block++)
        {
            double f = Math.Round(freq * (1 << (20 - block)) / 49716.0);
            if (f <= 1023)
            {
                fnum = Math.Max(1, (int)f);
                return;
            }
        }
        block = 7;
        fnum = 1023;
    }

    /// <summary>
    /// Extra attenuation, in 0.75 dB total-level steps (0..63), for a note velocity of 1..127. Logarithmic:
    /// 9 steps (6.75 dB) per halving of the velocity, so 127 -> 0 and 1 -> 63. The original driver's curve is
    /// not known; this is the one place to change after a listening test.
    /// </summary>
    internal static int VelocityToAttenuation(int velocity)
    {
        velocity = Math.Clamp(velocity, 1, 127);
        return Math.Clamp((int)Math.Round(-9.0 * Math.Log2(velocity / 127.0)), 0, 63);
    }

    private void LoadInstrument(int voice, int ch, int velocity)
    {
        int prog = _program[ch];
        if (prog < 0 && _song.Instruments.Count > 0) prog = 0; // no program change yet: instrument 0
        byte[] r = prog >= 0 && _song.Instruments[prog].Length >= 11 ? _song.Instruments[prog] : SilentInstrument;

        int m = ModOffset[voice], c = m + 3;
        int att = VelocityToAttenuation(velocity);
        bool additive = (r[10] & 1) != 0;
        int modScale = additive ? Attenuate(r[2], att) : r[2];
        int carScale = Attenuate(r[3], att);

        _port.WriteReg(0x20 + m, r[0]);
        _port.WriteReg(0x20 + c, r[1]);
        _port.WriteReg(0x40 + m, (byte)modScale);
        _port.WriteReg(0x40 + c, (byte)carScale);
        _port.WriteReg(0x60 + m, r[4]);
        _port.WriteReg(0x60 + c, r[5]);
        _port.WriteReg(0x80 + m, r[6]);
        _port.WriteReg(0x80 + c, r[7]);
        _port.WriteReg(0xE0 + m, (byte)(r[8] & 3));
        _port.WriteReg(0xE0 + c, (byte)(r[9] & 3));
        _port.WriteReg(0xC0 + voice, (byte)(r[10] & 0x0F));
    }

    // Adds the attenuation to the 6-bit total level, keeping the key-scale bits 7-6.
    private static int Attenuate(byte scale, int attenuation) => scale & 0xC0 | Math.Min(63, (scale & 0x3F) + attenuation);
}

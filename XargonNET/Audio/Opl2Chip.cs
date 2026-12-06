/*
    OPL2 (YM3812) emulation, a C# port of the emulation core of Opal.

    Opal:       https://github.com/RealBitdancer/opal   (src/opal.c, include/opal/opal.h; ported from commit 5903c7e)
    Copyright:  Copyright (c) 2026 Bitdancer (github.com/RealBitdancer).
    Licence:    MIT (SPDX-License-Identifier: MIT); the full text is reproduced in NOTICE.md.

    Opal's own header says: "The output resampler follows the public-domain Opal by Shayde/Reality. Everything
    else is written from scratch." Nothing of that resampler is used here (see below); the rest is a port of
    Opal's code, keeping its tables, its integer arithmetic and its operator update order.

    What was kept, and what was trimmed to turn Opal's OPL3 core into an OPL2:
      - Kept: the 18 operators of one bank with Opal's phase, envelope and output arithmetic; the exponent and
        log-sine ROM tables; the key-scale tables; the tremolo and vibrato LFOs and their depth bits; operator
        feedback; both two-operator connections; rhythm mode with Opal's shared-operator phase logic (hi-hat,
        snare and cymbal derive their phase from the noise generator and each other); Opal's one-sample-late
        mixing of the carriers of voices 6-8 (Opal mixes after slot 14).
      - Removed: the OPL3 second bank (and with it the 0x1xx register space and the NEW register), four-operator
        voices, per-channel panning and channel output enables, waveforms 4-7, the timers and status register,
        the delayed write queue and the output sample-rate converter.
      - Added for the OPL2: the waveform-select enable (register 0x01 bit 5). Opal models the OPL3, which always
        allows all waveforms; the OPL2 only honours register 0xE0-0xF5 when the bit is set and plays sine
        otherwise. The written waveform is remembered, so turning the bit on later takes effect at once.
      - Noise: Opal clocks the shared 23-bit noise generator once per operator slot, 36 times per sample for its
        two banks. The idle second bank is not emulated, but its 18 clocks are kept so that the noise bits the
        rhythm operators see are identical to Opal's.

    Mono output. Opal's opalOutput() produces a stereo pair per chip sample. The left sum is the sum over the
    channels of floor(voiceSum * leftPan / 256) with leftPan = 256 (a centred, unpanned voice, which is also what
    an OPL2-mode write of register 0xC0 gives: Opal turns on both output sides), so each voice is added at gain
    1 and the left sum is simply the sum of the voices, taken after operator slot 14 has been updated and
    saturated to 16 bits. The right sum is the same mix taken after slot 32 and delayed by one sample (an OPL3
    channel B/DAC detail). For an OPL2, which is mono, this class returns Opal's left output, so
    NextSample() == Opal's left channel bit for bit.

    NextSample() is at the chip's native rate (NativeRate); RenderMono48k() adds a separate linear-interpolation
    resampler to 48 kHz (written from scratch, see the end of the class).
*/

namespace XargonNET.Audio;

/// <summary>Write-only access to an OPL register file (what a music sequencer needs).</summary>
public interface IOplPort
{
    void WriteReg(int reg, byte value);
}

/// <summary>A software OPL2 (YM3812): 9 two-operator voices or 6 voices plus 5 rhythm instruments, mono output.</summary>
public sealed class Opl2Chip : IOplPort
{
    /// <summary>The chip's native sample rate in Hz (master clock 14.318 MHz / 288).</summary>
    public const int NativeRate = 49716;

    private const int OperatorCount = 18;
    private const int ChannelCount = 9;

    private const int BassDrumChannel = 6;
    private const int RhythmFirstSlot = 12;
    private const int HiHatSlot = 13;
    private const int SnareSlot = 16;
    private const int CymbalSlot = 17;
    private const int LeftSumSlot = 14;
    private const int IdleBankSlots = 18;         // second-bank operator slots whose noise clocks are kept (see header)

    private const uint HiHatPhaseNoisy = 0xD0;
    private const uint HiHatPhaseQuiet = 0x34;
    private const uint CymbalPhase = 0x80;
    private const uint EnvelopeSilent = 511;
    private const uint EnvelopeOffZone = 504;
    private const ulong EnvelopePeriod = (1UL << 36) - 1;
    private const uint RateFast = 48;
    private const uint RateInstant = 60;
    private const uint TremoloSteps = 210;
    private const uint TremoloPeak = 105;
    private const uint AudibleLevelLimit = 3072;
    private const uint ExponentImplicitOne = 1024;

    private const int StageAttack = 0;
    private const int StageDecay = 1;
    private const int StageSustain = 2;
    private const int StageRelease = 3;

    // Algorithms (Opal's table, restricted to the two-operator entries the OPL2 uses).
    private const int AlgFm = 0;
    private const int AlgAdditive = 1;
    private const int AlgKickFm = 2;
    private const int AlgKickDirect = 3;
    private const int AlgPercussion = 4;

    // chainMask: position 1 is phase-modulated by position 0; carrierMask: positions heard; gain: output copies; selfFeedback: position 0 feeds back.
    private readonly record struct Algorithm(byte ChainMask, byte CarrierMask, int Gain, bool SelfFeedback);

    private static readonly Algorithm[] Algorithms =
    [
        new(0x2, 0x2, 1, true),     // FM
        new(0x0, 0x3, 1, true),     // additive
        new(0x2, 0x2, 2, true),     // bass drum, FM
        new(0x0, 0x2, 2, true),     // bass drum, connection bit set
        new(0x0, 0x3, 2, false),    // hi-hat/snare and tom/cymbal pairs
    ];

    private sealed class Operator
    {
        public int Stage = StageRelease;
        public byte Key;                    // bit 0: key on from 0xB0, bit 1: key on from rhythm register 0xBD
        public int Out;                     // int16 range
        public int PrevOut;
        public uint Phase;
        public uint Envelope = EnvelopeSilent;
        public byte Tremolo, Vibrato, SustainHold, KeyScaleRate, Multiple, KeyScaleLevel, TotalLevel;
        public byte AttackRate, DecayRate, SustainLevel, ReleaseRate, Waveform;
    }

    private sealed class Channel
    {
        public int FNumber;
        public int Block;
        public int LatchedKeyScaleNumber;
        public int Feedback;
        public int Connection;
        public int Algorithm;
    }

    private readonly Operator[] _op = new Operator[OperatorCount];
    private readonly Channel[] _chan = new Channel[ChannelCount];

    private bool _rhythmMode;
    private bool _noteSelect;
    private bool _waveSelectEnable;
    private int _tremoloDepth;
    private int _vibratoDepth;
    private int _tremoloPosition;
    private uint _tremoloLevel;
    private ushort _sampleCounter;
    private ushort _hiHatPhase;
    private ushort _cymbalPhase;
    private uint _noise = 1;
    private ulong _chipSamples;

    public Opl2Chip()
    {
        for (int i = 0; i < OperatorCount; i++) _op[i] = new Operator();
        for (int i = 0; i < ChannelCount; i++) _chan[i] = new Channel();
        RefreshRouting();
    }

    // ---------------------------------------------------------------- registers

    /// <summary>Writes an OPL2 register (0x00-0xFF). Writes outside that range, to the OPL3-only registers and to unused
    /// addresses are ignored.</summary>
    public void WriteReg(int reg, byte value)
    {
        if ((uint)reg > 0xFF) return;
        int addr = reg;

        if (addr < 0x20)
        {
            switch (addr)
            {
                case 0x01: _waveSelectEnable = ((value >> 5) & 1) != 0; break;
                case 0x08: _noteSelect = ((value >> 6) & 1) != 0; break;
            }
        }
        else if (addr < 0xA0 || addr >= 0xE0)
        {
            int row = (addr & 0x1F) >> 3;
            int column = addr & 7;
            if (row < 3 && column < 6) WriteOperator(_op[row * 6 + column], addr & 0xE0, value);
        }
        else if (addr == 0xBD)
        {
            WriteRhythm(value);
        }
        else if (addr < 0xD0 && (addr & 0x0F) < ChannelCount)
        {
            int ch = addr & 0x0F;
            int group = addr & 0xF0;
            if (group == 0xC0) WriteConnection(ch, value);
            else WriteFrequency(ch, group == 0xB0, value);
        }
    }

    private static void WriteOperator(Operator op, int group, byte val)
    {
        switch (group)
        {
            case 0x20:
                op.Tremolo = (byte)(val >> 7);
                op.Vibrato = (byte)((val >> 6) & 1);
                op.SustainHold = (byte)((val >> 5) & 1);
                op.KeyScaleRate = (byte)((val >> 4) & 1);
                op.Multiple = (byte)(val & 15);
                break;
            case 0x40:
                op.KeyScaleLevel = (byte)(val >> 6);
                op.TotalLevel = (byte)(val & 63);
                break;
            case 0x60:
                op.AttackRate = (byte)(val >> 4);
                op.DecayRate = (byte)(val & 15);
                break;
            case 0x80:
                op.SustainLevel = (byte)(val >> 4);
                op.ReleaseRate = (byte)(val & 15);
                break;
            default:    // 0xE0: only waveforms 0-3 exist on the OPL2
                op.Waveform = (byte)(val & 3);
                break;
        }
    }

    private void WriteRhythm(byte val)
    {
        _tremoloDepth = val >> 7;
        _vibratoDepth = (val >> 6) & 1;
        _rhythmMode = ((val >> 5) & 1) != 0;

        for (int i = 0; i < 6; i++)
        {
            Operator op = _op[RhythmFirstSlot + i];
            int key = _rhythmMode ? (val >> Opl2Tables.RhythmKeyBit[i]) & 1 : 0;
            op.Key = (byte)((op.Key & 1) | (key << 1));
        }
        RefreshRouting();
    }

    private void WriteConnection(int ch, byte val)
    {
        Channel chan = _chan[ch];
        chan.Feedback = (val >> 1) & 7;
        chan.Connection = val & 1;
        RefreshRouting();
    }

    private void WriteFrequency(int ch, bool high, byte val)
    {
        Channel chan = _chan[ch];

        if (high)
        {
            chan.FNumber = (chan.FNumber & 0xFF) | ((val & 3) << 8);
            chan.Block = (val >> 2) & 7;
        }
        else
        {
            chan.FNumber = (chan.FNumber & 0x300) | val;
        }

        int noteBit = (chan.FNumber >> (_noteSelect ? 8 : 9)) & 1;
        chan.LatchedKeyScaleNumber = 2 * chan.Block + noteBit;

        if (high)
        {
            int key = (val >> 5) & 1;
            int first = (ch / 3) * 6 + ch % 3;
            _op[first].Key = (byte)((_op[first].Key & 2) | key);
            _op[first + 3].Key = (byte)((_op[first + 3].Key & 2) | key);
        }
    }

    private void RefreshRouting()
    {
        for (int ch = 0; ch < ChannelCount; ch++)
        {
            Channel chan = _chan[ch];
            if (_rhythmMode && ch >= BassDrumChannel)
                chan.Algorithm = ch != BassDrumChannel ? AlgPercussion : chan.Connection != 0 ? AlgKickDirect : AlgKickFm;
            else
                chan.Algorithm = chan.Connection != 0 ? AlgAdditive : AlgFm;
        }
    }

    // ---------------------------------------------------------------- arithmetic helpers

    private static int FloorShift(int value, int bits) => value >= 0 ? value >> bits : ~(~value >> bits);

    private static short Saturate(int sum) => (short)(sum > short.MaxValue ? short.MaxValue : sum < short.MinValue ? short.MinValue : sum);

    private static int VoicePosition(int slot) => slot % 6 < 3 ? 0 : 1;      // 0 = modulator, 1 = carrier

    private static uint KeyScaleAttenuation(Channel chan)
    {
        int attenuation = 4 * Opl2Tables.KeyScaleRom[chan.FNumber >> 6] - 32 * (8 - chan.Block);
        return attenuation > 0 ? (uint)attenuation : 0u;
    }

    private static uint KeyScaleLevel(Operator op, Channel pitch)
    {
        uint full = KeyScaleAttenuation(pitch);
        return op.KeyScaleLevel switch
        {
            1 => full / 2,
            2 => full / 4,
            3 => full,
            _ => 0,
        };
    }

    // ---------------------------------------------------------------- envelope generator

    private readonly record struct EnvelopeTime(bool Odd, ulong Count);

    private EnvelopeTime CurrentEnvelopeTime()
    {
        ulong pairs = _chipSamples >> 1;
        return new EnvelopeTime((_chipSamples & 1) != 0, pairs < 2 ? 0 : (pairs - 2) % EnvelopePeriod + 1);
    }

    private static bool SlowStepDue(ulong count, uint group, uint fraction)
    {
        ulong period = 1UL << (int)(RateFast / 4 - group);

        if (count % period == period / 2) return true;
        if ((fraction & 2) != 0 && count % (2 * period) == period) return true;
        return (fraction & 1) != 0 && count % (4 * period) == 2 * period;
    }

    private static uint EnvelopeSpeed(uint registerRate, uint actualRate, EnvelopeTime time)
    {
        uint fraction = actualRate & 3;

        if (registerRate == 0) return 0;
        if (actualRate >= RateInstant) return 4;
        if (actualRate >= RateFast)
        {
            uint pairPosition = (uint)(time.Count & 3);
            uint spread = ((pairPosition & 1) << 1) | (pairPosition >> 1);
            uint pairUnits = (spread < fraction ? 2u : 1u) << (int)((actualRate - RateFast) >> 2);
            return (pairUnits >> 1) | (time.Odd ? pairUnits & 1 : 0u);
        }
        if (time.Odd && SlowStepDue(time.Count, actualRate >> 2, fraction)) return 1;
        return 0;
    }

    /// <summary>Advances the envelope; returns true when the operator was just keyed on (its phase restarts).</summary>
    private static bool UpdateEnvelope(Operator op, Channel pitch, EnvelopeTime time)
    {
        unchecked
        {
            bool keyActive = op.Key != 0;
            int stage = op.Stage;
            bool keyOn = keyActive && stage == StageRelease;
            uint level = op.Envelope;
            uint rate = op.ReleaseRate;

            if (keyOn || stage == StageAttack) rate = op.AttackRate;
            else if (stage == StageDecay) rate = op.DecayRate;
            else if (stage == StageSustain && op.SustainHold != 0) rate = 0;

            uint keyScale = (uint)pitch.LatchedKeyScaleNumber;
            uint rateOffset = op.KeyScaleRate != 0 ? keyScale : keyScale >> 2;
            uint actualRate = 4 * rate + rateOffset;
            bool instant = actualRate >= RateInstant;
            uint speed = EnvelopeSpeed(rate, actualRate, time);
            uint sustainBand = op.SustainLevel == 15 ? 31u : op.SustainLevel;
            bool offZone = level >= EnvelopeOffZone;

            if (keyOn)
            {
                if (instant) level = 0;
                stage = StageAttack;
            }
            else if (stage == StageAttack)
            {
                if (level == 0) stage = StageDecay;
                else if (keyActive && !instant) level -= (speed * (level + 1) + 7) >> 3;
            }
            else if (stage == StageDecay && (level >> 4) == sustainBand)
            {
                if (offZone) level = EnvelopeSilent;
                stage = StageSustain;
            }
            else if (offZone)
            {
                level = EnvelopeSilent;
            }
            else
            {
                level += speed;
            }

            if (!keyActive) stage = StageRelease;

            op.Envelope = (ushort)level;
            op.Stage = stage;
            return keyOn;
        }
    }

    // ---------------------------------------------------------------- phase generator

    private uint PhaseIncrement(Operator op, Channel pitch)
    {
        unchecked
        {
            int fNumber = pitch.FNumber;

            if (op.Vibrato != 0)
            {
                int fNumberHigh = fNumber >> 7;
                int depthShift = _vibratoDepth != 0 ? 0 : 1;
                int position = (_sampleCounter >> 10) & 7;
                int halves = Opl2Tables.VibratoHalves[position];
                int magnitude = ((fNumberHigh * halves) >> 1) >> depthShift;
                fNumber += Opl2Tables.VibratoNegative[position] ? -magnitude : magnitude;
            }

            uint baseIncrement = ((uint)fNumber << pitch.Block) >> 1;
            return (baseIncrement * Opl2Tables.MultiplierTimes2[op.Multiple]) >> 1;
        }
    }

    private uint CymbalBit()
    {
        uint hat = _hiHatPhase;
        uint cymbal = _cymbalPhase;
        return (((hat >> 2) ^ (hat >> 7)) | ((hat >> 3) ^ (cymbal >> 5)) | ((cymbal >> 3) ^ (cymbal >> 5))) & 1;
    }

    private uint RhythmPhase(int slot, uint phase, uint noiseBit)
    {
        if (slot == HiHatSlot)
        {
            uint cymbalBit = CymbalBit();
            return (cymbalBit << 9) | ((cymbalBit ^ noiseBit) != 0 ? HiHatPhaseNoisy : HiHatPhaseQuiet);
        }
        if (slot == SnareSlot)
        {
            uint hatBit = ((uint)_hiHatPhase >> 8) & 1;
            return (hatBit << 9) | ((hatBit ^ noiseBit) << 8);
        }
        if (slot == CymbalSlot)
        {
            _cymbalPhase = (ushort)phase;
            return (CymbalBit() << 9) | CymbalPhase;
        }
        return phase;
    }

    // ---------------------------------------------------------------- waveform and output

    private static int OperatorOutput(uint phase, uint waveform, uint attenuation)
    {
        bool secondHalf = (phase & 0x200) != 0;
        bool secondQuarter = (phase & 0x100) != 0;
        uint quarterPosition = phase & 0xFF;
        uint sine = Opl2Tables.LogSin[secondQuarter ? 0xFF - quarterPosition : quarterPosition];
        uint waveAttenuation;
        bool negative = false, silent = false;

        switch (waveform)
        {
            case 0:
                waveAttenuation = sine;
                negative = secondHalf;
                break;
            case 1:
                waveAttenuation = sine;
                silent = secondHalf;
                break;
            case 2:
                waveAttenuation = sine;
                break;
            default:
                waveAttenuation = Opl2Tables.LogSin[quarterPosition];
                silent = secondQuarter;
                break;
        }

        if (silent) return 0;

        uint level = waveAttenuation + 8 * attenuation;
        int magnitude = 0;
        if (level < AudibleLevelLimit)
        {
            uint mantissa = ExponentImplicitOne + Opl2Tables.Exponent[0xFF - (level & 0xFF)];
            magnitude = (int)((2 * mantissa) >> (int)(level >> 8));
        }
        return negative ? -magnitude - 1 : magnitude;
    }

    private int Modulation(int slot)
    {
        Channel owner = _chan[Opl2Tables.OperatorOwner[slot]];
        Algorithm algorithm = Algorithms[owner.Algorithm];
        int position = VoicePosition(slot);

        if (position == 0 && algorithm.SelfFeedback)
        {
            Operator op = _op[slot];
            if (owner.Feedback == 0) return 0;
            return FloorShift(op.Out + op.PrevOut, 9 - owner.Feedback);
        }
        if (((algorithm.ChainMask >> position) & 1) != 0) return _op[slot - 3].Out;
        return 0;
    }

    private void TurnOperator(int slot, EnvelopeTime time)
    {
        unchecked
        {
            Operator op = _op[slot];
            Channel pitch = _chan[Opl2Tables.OperatorOwner[slot]];

            uint attenuation = op.Envelope + 4u * op.TotalLevel + KeyScaleLevel(op, pitch);
            if (op.Tremolo != 0) attenuation += _tremoloLevel;

            bool restart = UpdateEnvelope(op, pitch, time);

            uint phase = (op.Phase >> 9) & 0xFFFF;
            uint increment = PhaseIncrement(op, pitch);
            op.Phase = restart ? increment : op.Phase + increment;

            uint noiseBit = _noise & 1;
            ClockNoise();

            if (slot == HiHatSlot) _hiHatPhase = (ushort)phase;
            if (_rhythmMode) phase = RhythmPhase(slot, phase, noiseBit);

            int modulation = Modulation(slot);
            uint finalPhase = (uint)((int)phase + modulation) & 0x3FF;

            op.PrevOut = op.Out;
            uint waveform = _waveSelectEnable ? op.Waveform : 0u;
            op.Out = OperatorOutput(finalPhase, waveform, attenuation);
        }
    }

    private void ClockNoise() => _noise = (_noise >> 1) | (((_noise ^ (_noise >> 14)) & 1) << 22);

    // ---------------------------------------------------------------- mixing and sample clock

    private int Mix()
    {
        int sum = 0;
        for (int ch = 0; ch < ChannelCount; ch++)
        {
            Algorithm algorithm = Algorithms[_chan[ch].Algorithm];
            int baseSlot = (ch / 3) * 6 + ch % 3;
            int voice = 0;
            for (int position = 0; position < 2; position++)
                if (((algorithm.CarrierMask >> position) & 1) != 0) voice += _op[baseSlot + 3 * position].Out;
            // Opal: floor(voice * gain * pan / 256) with pan = 256, which is exactly voice * gain.
            sum += voice * algorithm.Gain;
        }
        return sum;
    }

    private void CloseSample()
    {
        unchecked
        {
            _sampleCounter++;
            if ((_sampleCounter & 63) == 0) _tremoloPosition = (int)((_tremoloPosition + 1) % TremoloSteps);
            uint position = (uint)_tremoloPosition;
            uint triangle = position < TremoloPeak ? position : TremoloSteps - position;
            _tremoloLevel = triangle >> (_tremoloDepth != 0 ? 2 : 4);
            _chipSamples++;
        }
    }

    /// <summary>Generates the next mono sample at <see cref="NativeRate"/>, saturated to 16 bits.</summary>
    public short NextSample()
    {
        EnvelopeTime time = CurrentEnvelopeTime();
        int leftSum = 0;

        for (int slot = 0; slot < OperatorCount; slot++)
        {
            TurnOperator(slot, time);
            if (slot == LeftSumSlot) leftSum = Mix();
        }
        for (int i = 0; i < IdleBankSlots; i++) ClockNoise();

        CloseSample();
        return Saturate(leftSum);
    }

    // ---- resampling to the 48 kHz output rate ----
    //
    // 49716 / 48000 = 4143 / 4000 (gcd 12): each output sample advances the read position by 4143/4000 of a native
    // sample. The position is kept as the native sample pair (_resPrev, _resNext) plus a phase _resPhase in
    // [0, 4000) counted in 1/4000ths of a native sample. Output = linear interpolation between the pair, in
    // integers, rounded half up. The first output sample is exactly the chip's first native sample (phase 0, no
    // lead-in); the first two native samples are generated on the first call. All of this state lives on the
    // chip, so chunk sizes never change the output. Do not mix NextSample() calls with RenderMono48k() on one chip.

    private const int OutputRate = 48000;
    private const int RatioDivisor = 12;                                    // gcd(49716, 48000)
    private const int PhaseUnits = OutputRate / RatioDivisor;               // 4000
    private const int PhaseStep = NativeRate / RatioDivisor;                // 4143

    private bool _resPrimed;
    private int _resPrev, _resNext;
    private int _resPhase;
    private long _resAdvance;

    /// <summary>Number of native samples the resampler has stepped past (the read position, in whole native samples).</summary>
    internal long ResamplerAdvance => _resAdvance;

    /// <summary>Fills <paramref name="mono"/> with mono samples at 48,000 Hz resampled from the native stream (linear interpolation, integer arithmetic only); returns the count. Seamless across calls.</summary>
    public int RenderMono48k(Span<short> mono)
    {
        if (!_resPrimed)
        {
            _resPrev = NextSample();
            _resNext = NextSample();
            _resPrimed = true;
        }

        int prev = _resPrev, next = _resNext, phase = _resPhase;
        for (int i = 0; i < mono.Length; i++)
        {
            // value = prev + (next - prev) * phase / 4000, rounded half up; |diff * phase| < 65536 * 4000 so int is enough.
            // The offset of 65536 * 4000 keeps the dividend positive so that '/' is a floor division.
            int scaled = (next - prev) * phase + PhaseUnits / 2 + 65536 * PhaseUnits;
            mono[i] = (short)(prev + scaled / PhaseUnits - 65536);

            phase += PhaseStep;
            while (phase >= PhaseUnits)
            {
                phase -= PhaseUnits;
                prev = next;
                next = NextSample();
                _resAdvance++;
            }
        }
        _resPrev = prev; _resNext = next; _resPhase = phase;
        return mono.Length;
    }
}

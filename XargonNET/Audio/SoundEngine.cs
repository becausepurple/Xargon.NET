using XargonNET.Objects;

namespace XargonNET.Audio;

/// <summary>
/// The digitised sound effects: one voice and the original <c>snd_play</c> priority rule (music.c),
/// rendered on demand as interleaved 16-bit stereo at <see cref="OutputRate"/>. <see cref="Play"/>
/// (game thread) and <see cref="Render"/> (audio thread) share one lock; <see cref="Render"/> is the
/// single pull point and does not allocate.
/// </summary>
public sealed class SoundEngine : ISoundHost, IAudioSource
{
    public const int OutputRate = 48000;
    /// <summary>Every sample plays at this rate: the DOS code uses DSP speed byte 96, 1,000,000 / (256 - 96).</summary>
    public const int SampleRate = 6250;

    // Output frame f sits at source position f * SampleRate / OutputRate. Reduced (6250/48000 = 25/192), that is
    // f * PosNum / PosDen, so the phase is exact integer arithmetic and a sample lasts exactly
    // len * OutputRate / SampleRate frames.
    internal const int PosNum = 25, PosDen = 192;

    private readonly SampleBank _bank;
    private readonly object _lock = new();
    private byte[]? _voice;     // current sample (read only: owned by the bank), null when idle
    private int _frame;         // next output frame of the voice
    private int _frames;        // total output frames of the voice
    private int _oldPriority;   // oldpri: set whenever a request passes the test, never reset

    public SoundEngine(SampleBank bank) => _bank = bank;

    /// <summary>NOISE (soundf): gates only new requests; a sample already playing finishes.</summary>
    public bool Noise { get => _noise; set => _noise = value; }
    private volatile bool _noise = true; // read outside the lock by Play's gate

    public bool IsPlaying
    {
        get { lock (_lock) return _voice is not null; }
    }

    /// <summary>snd_play(priority, num): starts when idle or <c>priority &gt;= oldpri</c>; an empty slot keeps the current voice but still sets oldpri.</summary>
    public void Play(int priority, int sound)
    {
        if (!Noise || sound < 1 || sound > Snd.Max) return;
        lock (_lock)
        {
            if (_voice is not null && priority < _oldPriority) return;
            _oldPriority = priority;
            if (!_bank.TryGet(sound, out var pcm)) return;
            _voice = pcm;
            _frame = 0;
            _frames = (int)((long)pcm.Length * OutputRate / SampleRate);
        }
    }

    /// <summary>Fills the span with L,R frames (a mono voice is duplicated; silence where nothing plays) and returns the frame count.</summary>
    public int Render(Span<short> interleavedStereo)
    {
        int frames = interleavedStereo.Length / 2;
        lock (_lock)
        {
            int i = 0;
            if (_voice is { } pcm)
            {
                int end = Math.Min(frames, _frames - _frame);
                for (; i < end; i++, _frame++)
                {
                    short v = Sample(pcm, _frame);
                    interleavedStereo[2 * i] = v;
                    interleavedStereo[2 * i + 1] = v;
                }
                if (_frame >= _frames) _voice = null;
            }
            interleavedStereo[(2 * i)..].Clear();
        }
        return frames;
    }

    // Linear interpolation between neighbouring bytes; past the last byte the final value is held.
    private static short Sample(byte[] pcm, int frame)
    {
        long pos = (long)frame * PosNum;
        int index = (int)(pos / PosDen), rem = (int)(pos % PosDen);
        int a = (pcm[index] - 128) * 256;
        if (index + 1 >= pcm.Length) return (short)a;
        int b = (pcm[index + 1] - 128) * 256;
        return (short)(a + (b - a) * rem / PosDen);
    }
}

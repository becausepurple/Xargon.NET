namespace XargonNET.Audio;

/// <summary>
/// Sits in front of <see cref="AudioOutput"/>: the effects source renders straight into the output span (so with
/// no music the output is untouched), and an optional music source is rendered into a scratch buffer, attenuated by
/// <see cref="MusicGainNumerator"/> / 2^<see cref="MusicGainShift"/> and added with saturation. Both sources can be
/// swapped from any thread while the audio thread renders; Render reads each reference once.
/// </summary>
public sealed class AudioMixer : IAudioSource
{
    /// <summary>Music is scaled by <c>MusicGainNumerator / 2^MusicGainShift</c> (1/2).</summary>
    public const int MusicGainNumerator = 1, MusicGainShift = 1;

    private IAudioSource _effects;
    private IAudioSource? _music;
    private short[] _scratch = [];

    public AudioMixer(IAudioSource effects) => _effects = effects;

    public IAudioSource Effects
    {
        get => Volatile.Read(ref _effects);
        set => Volatile.Write(ref _effects, value);
    }

    public IAudioSource? Music
    {
        get => Volatile.Read(ref _music);
        set => Volatile.Write(ref _music, value);
    }

    /// <summary>Length of the scratch buffer (grows only when a larger span than ever seen arrives).</summary>
    internal int ScratchLength => _scratch.Length;

    /// <summary>The scratch array itself, so tests can check it is reused.</summary>
    internal short[] Scratch => _scratch;

    public int Render(Span<short> interleavedStereo)
    {
        var effects = Volatile.Read(ref _effects);
        var music = Volatile.Read(ref _music);
        int frames = effects.Render(interleavedStereo);
        if (music is null) return frames;

        int length = interleavedStereo.Length;
        if (_scratch.Length < length) _scratch = new short[length]; // first call / larger span only; the callback chunks at a fixed size
        var scratch = _scratch.AsSpan(0, length);
        int musicFrames;
        try
        {
            musicFrames = Math.Min(music.Render(scratch), length / 2);
        }
        catch
        {
            // A faulty music source is dropped; the effects keep playing.
            Interlocked.CompareExchange(ref _music, null, music);
            return frames;
        }
        int samples = musicFrames * 2;
        for (int i = 0; i < samples; i++)
        {
            int sum = interleavedStereo[i] + ((scratch[i] * MusicGainNumerator) >> MusicGainShift);
            interleavedStereo[i] = (short)Math.Clamp(sum, short.MinValue, short.MaxValue);
        }
        return frames;
    }
}

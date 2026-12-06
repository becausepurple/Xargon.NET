namespace XargonNET.Audio;

/// <summary>A pull source of interleaved 16-bit stereo audio at <see cref="SoundEngine.OutputRate"/>.</summary>
public interface IAudioSource
{
    /// <summary>Fills the span with L,R frames (zeroing any trailing odd sample) and returns the frame count. Called on the audio thread: must not allocate.</summary>
    int Render(Span<short> interleavedStereo);
}

using System.Runtime.InteropServices;
using SDL3;

namespace XargonNET.Audio;

/// <summary>
/// One SDL3 playback stream (signed 16-bit, 2 channels, <see cref="SoundEngine.OutputRate"/> Hz) fed by
/// SDL's "get" callback: whenever the stream wants data the callback pulls it from the current
/// <see cref="SoundEngine"/> via <see cref="SoundEngine.Render"/> into one pre-allocated pinned buffer, so
/// the callback allocates nothing. The engine can be swapped at any time (the game rebuilds it on an
/// episode change) while the device keeps running.
/// </summary>
public sealed class AudioOutput : IDisposable
{
    private const int ChunkFrames = 1024;   // bounds each Render call (about 21 ms)
    private const int MaxBytesPerCallback = 48000 * 2 * 2; // never queue more than ~1 s in one callback

    private readonly short[] _buffer = GC.AllocateArray<short>(ChunkFrames * 2, pinned: true);
    private readonly IntPtr _bufferPtr;
    // Instance field: roots the delegate for as long as SDL can call it (the stream is destroyed before this object is released).
    private readonly SDL.AudioStreamCallback _callback;
    private volatile SoundEngine _engine;
    private IntPtr _stream;
    private bool _audioInitialised;

    private AudioOutput(SoundEngine engine)
    {
        _engine = engine;
        _bufferPtr = Marshal.UnsafeAddrOfPinnedArrayElement(_buffer, 0);
        _callback = OnNeedData;
    }

    /// <summary>The engine the callback renders from. Safe to replace while playing (Render has its own lock).</summary>
    public SoundEngine Engine
    {
        get => _engine;
        set => _engine = value;
    }

    /// <summary>Opens and starts the default playback device; returns null (never throws) when audio is unavailable.</summary>
    public static AudioOutput? TryOpen(SoundEngine engine)
    {
        AudioOutput? o = null;
        try
        {
            o = new AudioOutput(engine);
            if (!SDL.InitSubSystem(SDL.InitFlags.Audio))
            {
                Console.WriteLine($"Audio unavailable: {SDL.GetError()}");
                return null;
            }
            o._audioInitialised = true;
            var spec = new SDL.AudioSpec
            {
                Format = SDL.AudioFormat.AudioS16LE,
                Channels = 2,
                Freq = SoundEngine.OutputRate,
            };
            o._stream = SDL.OpenAudioDeviceStream(SDL.AudioDeviceDefaultPlayback, in spec, o._callback, IntPtr.Zero);
            if (o._stream == IntPtr.Zero || !SDL.ResumeAudioStreamDevice(o._stream))
            {
                Console.WriteLine($"Audio unavailable: {SDL.GetError()}");
                o.Dispose();
                return null;
            }
            return o;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Audio unavailable: {ex.Message}");
            o?.Dispose();
            return null;
        }
    }

    private void OnNeedData(IntPtr userdata, IntPtr stream, int additionalAmount, int totalAmount)
    {
        try
        {
            var engine = _engine;
            int remaining = Math.Min(additionalAmount, MaxBytesPerCallback);
            while (remaining > 0)
            {
                int frames = Math.Min(ChunkFrames, (remaining + 3) / 4);
                engine.Render(_buffer.AsSpan(0, frames * 2));
                int bytes = frames * 4;
                if (!SDL.PutAudioStreamData(stream, _bufferPtr, bytes)) return;
                remaining -= bytes;
            }
        }
        catch
        {
            // never let an exception cross into native code; the stream just underruns to silence
        }
    }

    public void Dispose()
    {
        // Destroy the stream first (it waits for an in-flight callback), then the subsystem; only then may the buffer/delegate go.
        var s = _stream;
        _stream = IntPtr.Zero;
        if (s != IntPtr.Zero) SDL.DestroyAudioStream(s);
        if (_audioInitialised)
        {
            _audioInitialised = false;
            SDL.QuitSubSystem(SDL.InitFlags.Audio);
        }
    }
}

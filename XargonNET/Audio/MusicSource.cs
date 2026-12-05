namespace XargonNET.Audio;

/// <summary>
/// Plays a <see cref="CmfSong"/> through an <see cref="Opl2Chip"/> as 48 kHz stereo (the mono chip output on both
/// channels). Event times are exact: the output-sample time of a tick is
/// floor(tick * 48000 * 60 / (Tempo * TicksPerQuarter)), computed from the tick each time in 64-bit integers (no
/// accumulated rounding; 96 ticks per second = 500 samples per tick for every real song). An event is applied before
/// the output sample at its time is generated.
/// <para>
/// Per output sample k the source does: (1) <see cref="CmfPlayer.CommitPendingKeyOns"/>, (2) apply the events due
/// at k, (3) generate sample k. That contract is kept without going sample by sample: the song is rendered in runs
/// between "boundaries" (the next event time or the end of the song), and a run that follows a boundary at which a
/// key-on was left pending is one sample long, so the commit happens exactly one sample later.
/// </para>
/// <para>
/// End of the song: all notes are released. Looping restarts at once at the end tick: the player is
/// <see cref="CmfPlayer.Reset"/> (no new chip, no allocation; the chip keeps running so release tails ring out) and the
/// event index goes back to 0. The loop length in samples is computed once, floor(EndTick * time), and the origin
/// of loop n is n * that length, so nothing drifts however many loops are played. Not looping: a silent release tail
/// of <see cref="TailSamples"/> (2 s) is rendered, then <see cref="Finished"/> is true and the output is zero.
/// </para>
/// All public members are safe to call from any thread; one lock serialises them with <see cref="Render"/>, which
/// allocates nothing.
/// </summary>
public sealed class MusicSource : IAudioSource
{
    /// <summary>Samples of release tail rendered after the end of a non-looping song (2 seconds).</summary>
    public const int TailSamples = 2 * SoundEngine.OutputRate;

    private const int BlockSamples = 512;
    private const long SamplesPerMinute = 60L * SoundEngine.OutputRate; // 2,880,000

    private readonly CmfSong _song;
    private readonly bool _loop;
    private readonly long _den;          // Tempo * TicksPerQuarter
    private readonly long _loopLength;   // song length in output samples, at least 1
    private readonly bool _unplayable;   // ticks beyond what the exact arithmetic can take (hostile song): silent and finished
    private readonly short[] _mono = new short[BlockSamples];
    private readonly object _lock = new();

    private Opl2Chip _chip = null!;
    private CmfPlayer _player = null!;
    private int _eventIndex;
    private long _eventTime;      // absolute sample time of Events[_eventIndex]
    private long _origin;         // absolute sample time of the start of the current loop
    private long _loopCount;
    private long _cur;            // absolute index of the next output sample to generate
    private bool _ended;          // non-looping song reached its end tick
    private long _tailEnd;
    private volatile bool _finished;
    private volatile bool _stopped;

    public MusicSource(CmfSong song, bool loop = true)
    {
        _song = song;
        _loop = loop;
        // A tempo of 0 is not playable; 120 is the CMF default tempo.
        _den = (long)(song.Tempo > 0 ? song.Tempo : 120) * Math.Max(1, song.TicksPerQuarter);
        // CmfSong.TryParse rejects songs longer than 24 hours, but a CmfSong built some other way might not be
        // bounded: beyond the limit the sample arithmetic could overflow, so such a song plays as silence.
        long max = CmfSong.MaxTickFor(song.Tempo, song.TicksPerQuarter);
        _unplayable = song.EndTick < 0 || song.EndTick > max || song.Events.Any(e => e.Tick < 0 || e.Tick > max);
        _loopLength = _unplayable ? 1 : Math.Max(1, EndSample(song.EndTick));
        StartOver();
    }

    /// <summary>True once a non-looping song reached its end tick and its release tail was rendered.</summary>
    public bool Finished => _finished;

    /// <summary>The song this source plays.</summary>
    public CmfSong Song => _song;

    /// <summary>True after <see cref="Stop"/> until <see cref="Restart"/>.</summary>
    public bool IsStopped => _stopped;

    /// <summary>Not stopped and not finished (a looping source is playing until stopped).</summary>
    public bool IsPlaying => !_stopped && !_finished;

    // ---- test hooks ----

    /// <summary>Output-sample time of a tick of the song: floor(tick * 2,880,000 / (Tempo * TicksPerQuarter)), exact.</summary>
    internal static long EventSample(CmfSong song, long tick) =>
        Scale(tick, (long)(song.Tempo > 0 ? song.Tempo : 120) * Math.Max(1, song.TicksPerQuarter));

    internal long LoopLengthSamples => _loopLength;
    internal long LoopOriginSample(long loop) => loop * _loopLength;
    internal long LoopCount { get { lock (_lock) return _loopCount; } }
    /// <summary>Output samples generated since the last start (not counting zero output after Stop or Finished).</summary>
    internal long Position { get { lock (_lock) return _cur; } }

    // floor(tick * 2,880,000 / den) without overflow: tick = q * den + r, so the result is q * 2,880,000 + floor(r * 2,880,000 / den)
    // and r * 2,880,000 < den * 2,880,000 <= 65535 * 65535 * 2.88e6 < 2^63.
    private static long Scale(long tick, long den) => tick / den * SamplesPerMinute + tick % den * SamplesPerMinute / den;

    private long EndSample(long tick) => Scale(tick, _den == 0 ? 1 : _den);

    private long TimeOf(long tick) => _origin + Scale(tick, _den);

    // ---- control ----

    /// <summary>Starts the song again from its first event on a fresh chip (so the output is identical to a first play).
    /// It ALLOCATES a new <see cref="Opl2Chip"/> and <see cref="CmfPlayer"/>, so it must not be called from the audio
    /// thread (call it from the game thread; it waits for the lock only while a Render call is running).</summary>
    public void Restart()
    {
        lock (_lock) StartOver();
    }

    /// <summary>Releases every note; further <see cref="Render"/> calls return silence until <see cref="Restart"/>.</summary>
    public void Stop()
    {
        lock (_lock)
        {
            if (_stopped) return;
            _player.ReleaseAll();
            _stopped = true;
        }
    }

    private void StartOver()
    {
        // A new chip (not an in-place reset: the chip has none) so nothing of the previous play rings on. This is a
        // control call, never made while the song loops on the audio thread.
        _chip = new Opl2Chip();
        _player = new CmfPlayer(_chip, _song);
        _player.Reset();
        _origin = 0;
        _loopCount = 0;
        _cur = 0;
        _ended = false;
        _tailEnd = 0;
        _stopped = false;
        _finished = _unplayable;
        _eventIndex = 0;
        _eventTime = _song.Events.Count > 0 && !_unplayable ? TimeOfEvent(_song.Events[0].Tick) : long.MaxValue;
    }

    // Time of an event in the current loop. The events of a restarted loop (the loop-point Reset keyed every voice
    // off and cleared the drum bits) wait one sample, so the chip sees the key off before a note or drum struck
    // again at tick 0 keys on: they are applied at origin + 1 instead of at the origin. Later events and the loop
    // length itself keep their exact times.
    private long TimeOfEvent(long tick) => Math.Max(TimeOf(tick), _loopCount > 0 ? _origin + 1 : 0);

    // ---- rendering ----

    public int Render(Span<short> interleavedStereo)
    {
        int frames = interleavedStereo.Length / 2;
        if ((interleavedStereo.Length & 1) != 0) interleavedStereo[^1] = 0;
        lock (_lock)
        {
            int done = 0;
            while (done < frames && !_stopped && !_finished)
            {
                // (1) anything left pending by the previous boundary has had at least one chip sample by now
                _player.CommitPendingKeyOns();
                // (2) events due at _cur, then the end of the song
                Advance();
                // (3) generate up to the next boundary; one sample only when a key-on was left pending
                long limit = _ended ? _tailEnd : Math.Min(_eventTime, _origin + _loopLength);
                long run = Math.Min(limit - _cur, frames - done);
                if (_player.HasPendingKeyOns) run = 1;
                var dst = interleavedStereo.Slice(done * 2, (int)run * 2);
                RenderRun(dst);
                done += (int)run;
                _cur += run;
                if (_ended && _cur >= _tailEnd) _finished = true;
            }
            interleavedStereo.Slice(done * 2, frames * 2 - done * 2).Clear();
        }
        return frames;
    }

    // Applies the events due at the current sample and handles the end tick (release, or restart for a loop).
    private void Advance()
    {
        var events = _song.Events;
        while (true)
        {
            while (_eventIndex < events.Count && _eventTime <= _cur)
            {
                _player.Apply(events[_eventIndex]);
                _eventIndex++;
                _eventTime = _eventIndex < events.Count ? TimeOfEvent(events[_eventIndex].Tick) : long.MaxValue;
            }
            if (_ended || _cur < _origin + _loopLength) return;
            if (!_loop)
            {
                _player.ReleaseAll();
                _ended = true;
                _tailEnd = _cur + TailSamples;
                return;
            }
            // Loop: restart at this very sample. Reset forgets the player's state and keys everything off; the chip
            // itself carries on, so the release tails ring out naturally.
            _player.Reset();
            _loopCount++;
            _origin += _loopLength;
            _eventIndex = 0;
            _eventTime = events.Count > 0 ? TimeOfEvent(events[0].Tick) : long.MaxValue;
        }
    }

    private void RenderRun(Span<short> dst)
    {
        int frames = dst.Length / 2;
        for (int pos = 0; pos < frames; pos += BlockSamples)
        {
            int n = Math.Min(BlockSamples, frames - pos);
            _chip.RenderMono48k(_mono.AsSpan(0, n));
            for (int i = 0; i < n; i++)
            {
                short v = _mono[i];
                dst[(pos + i) * 2] = v;
                dst[(pos + i) * 2 + 1] = v;
            }
        }
    }
}

namespace XargonNET.Audio;

/// <summary>
/// The original's song rules (xargon.c level-change handling, <c>dolevelsong</c>, <c>sb_playtune</c>/<c>sb_shutup</c>)
/// over the CMF player: no fades, a change is stop, load, play, loop forever. SDL-free; a single game-thread class.
/// A missing or unplayable song is silence; nothing here ever throws.
/// </summary>
public sealed class MusicDirector
{
    private readonly Action<IAudioSource?> _sink;
    private readonly Func<string, string, int, IAudioSource?> _open;
    private string _assetsDir = "";
    private int _episode = 1;
    private int _playingEpisode = 1;

    public MusicDirector(Action<IAudioSource?> sink, Func<string, string, int, IAudioSource?>? open = null)
    {
        _sink = sink;
        _open = open ?? DefaultOpen;
    }

    private static IAudioSource? DefaultOpen(string assetsDir, string name, int episode)
    {
        var song = SongLibrary.TryLoad(assetsDir, name, episode);
        return song is null ? null : new MusicSource(song, loop: true);
    }

    /// <summary>Sets the assets folder and episode used to find songs; starts and stops nothing.</summary>
    public void Configure(string assetsDir, int episode)
    {
        _assetsDir = assetsDir;
        _episode = episode;
    }

    public bool Enabled { get; private set; } = true;

    /// <summary>Last requested song name (the C's <c>oursong</c>), kept when disabled or not restarted.</summary>
    public string? Requested { get; private set; }

    /// <summary>Name of the song whose source is attached, else null.</summary>
    public string? Playing { get; private set; }

    public void SetEnabled(bool on)
    {
        if (on == Enabled) return;
        Enabled = on;
        if (!on) Detach();
        else if (Requested is not null) Start(Requested, _playingEpisode);
    }

    public void PlayIntro() => Request("0", _episode, restart: true);

    public void Apply(string marker, int level)
    {
        if (!IsSongMarker(marker)) return;
        char kind = marker[0];
        if (kind == '&') return;
        var parsed = SongLibrary.ParseMarkerName(marker);
        if (parsed is null)
        {
            Detach();
            return;
        }
        bool restart = kind == '*' || (kind == '#' && level is >= 1 and <= 32);
        Request(parsed.Value.Name, parsed.Value.Episode ?? _episode, restart);
    }

    public void Stop() => Detach();

    public static bool IsSongMarker(string? s) => !string.IsNullOrEmpty(s) && s[0] is '*' or '#' or '&';

    private void Request(string name, int episode, bool restart)
    {
        Requested = name;
        _playingEpisode = episode;
        if (restart && Enabled) Start(name, episode);
    }

    private void Start(string name, int episode)
    {
        IAudioSource? source = null;
        try { source = _open(_assetsDir, name, episode); }
        catch (Exception) { source = null; }
        bool sent = Send(source);
        Playing = source is not null && sent ? name : null;
    }

    private void Detach()
    {
        Playing = null;
        Send(null);
    }

    private bool Send(IAudioSource? source)
    {
        try { _sink(source); return true; }
        catch (Exception) { return false; }
    }
}

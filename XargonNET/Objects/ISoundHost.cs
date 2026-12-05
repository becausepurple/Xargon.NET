namespace XargonNET.Objects;

/// <summary>
/// The sound-effect seam used by game code (the C <c>snd_play(priority, num)</c>). The default
/// implementation (<see cref="NullSoundHost"/>) does nothing, which keeps headless/unit code free of
/// audio; <c>GameApp</c> installs the real <c>SoundEngine</c>.
/// </summary>
public interface ISoundHost
{
    /// <summary>snd_play(priority, num): request sample <paramref name="sound"/> (a <c>Snd</c> id) at the given priority.</summary>
    void Play(int priority, int sound);
}

/// <summary>A no-op sound host: play requests are ignored (tests, headless runs).</summary>
public sealed class NullSoundHost : ISoundHost
{
    public static readonly NullSoundHost Instance = new();
    public void Play(int priority, int sound) { }
}

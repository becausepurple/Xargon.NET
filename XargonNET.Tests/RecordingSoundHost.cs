using XargonNET.Objects;

namespace XargonNET.Tests;

/// <summary>An <see cref="ISoundHost"/> that records every request, in call order.</summary>
public sealed class RecordingSoundHost : ISoundHost
{
    public List<(int Priority, int Sound)> Calls { get; } = [];
    public void Play(int priority, int sound) => Calls.Add((priority, sound));
}

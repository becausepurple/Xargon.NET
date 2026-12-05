using System.Reflection;
using Xunit;
using XargonNET.Assets;
using XargonNET.Audio;

namespace XargonNET.Tests;

/// <summary>Task 10: every sound id the port plays (as asserted by the five wiring test files) has a sample in every episode's AUDIO.XRn.</summary>
public class SoundAuditTests
{
    /// <summary>
    /// (episode, id) pairs accepted as absent from the real data. Empty: the real banks of episodes 1-3 hold a sample
    /// for every id the port plays. Add an entry only with a comment saying why the gap is acceptable.
    /// </summary>
    private static readonly HashSet<(int Ep, int Id)> AcceptedGaps = [];

    /// <summary>
    /// Snd ids no wiring test asserts. Empty: all 49 ids are asserted. A new Snd id (or a lost assertion) must be
    /// added to a wiring test or listed here with the reason it is never played.
    /// </summary>
    private static readonly int[] ExpectedUnasserted = [];

    private static SortedSet<int> Used() =>
    [
        .. SoundWiringPlayerTests.UsedSoundIds,
        .. SoundWiringPickupTests.UsedSoundIds,
        .. SoundWiringHazardTests.UsedSoundIds,
        .. SoundWiringEnemyTests.UsedSoundIds,
        .. SoundWiringUiTests.UsedSoundIds,
    ];

    /// <summary>Every public const int on Snd except Max (1..49), independent of the hand-maintained UsedSoundIds.</summary>
    private static int[] AllSndIds() =>
        typeof(Snd).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.IsLiteral && f.FieldType == typeof(int) && f.Name != nameof(Snd.Max))
            .Select(f => (int)f.GetRawConstantValue()!).OrderBy(i => i).ToArray();

    [Fact]
    public void SndConstantsAreExactlyOneThroughMax() =>
        Assert.Equal(Enumerable.Range(1, Snd.Max), AllSndIds());

    private static string Name(int id) =>
        typeof(Snd).GetFields(BindingFlags.Public | BindingFlags.Static)
            .FirstOrDefault(f => f.IsLiteral && f.Name != nameof(Snd.Max) && (int)f.GetRawConstantValue()! == id)?.Name ?? "?";

    [Fact]
    public void UsedSoundIdsAreSaneAndPlentiful()
    {
        var used = Used();
        Assert.NotEmpty(used);
        Assert.All(used, id => Assert.InRange(id, 1, Snd.Max));
        Assert.True(used.Count >= 40, $"only {used.Count} distinct ids are covered by the wiring tests");
    }

    [Fact]
    public void EveryAssertedIdAccountedFor()
    {
        var all = Enumerable.Range(1, Snd.Max).Except(Used()).ToArray();
        Assert.True(all.SequenceEqual(ExpectedUnasserted),
            $"ids not asserted by any wiring test: [{string.Join(", ", all.Select(i => $"{i}={Name(i)}"))}]");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void EveryUsedSoundHasASampleInEveryEpisode(int ep) => AssertBankHasAll(ep, Used().Concat(AllSndIds()).Distinct());

    private static void AssertBankHasAll(int ep, IEnumerable<int> ids)
    {
        var bank = SampleBank.Load(Path.Combine(AssetSet.FindAssetsDir(), $"AUDIO.XR{ep}"));
        Assert.True(bank.Count > 0, $"AUDIO.XR{ep} did not load");
        var missing = ids.Where(id => !AcceptedGaps.Contains((ep, id)) && !(bank.TryGet(id, out var pcm) && pcm.Length > 0)).ToArray();
        Assert.True(missing.Length == 0,
            "missing samples: " + string.Join(", ", missing.Select(id => $"(episode {ep}, id {id}, Snd.{Name(id)})")));
    }
}

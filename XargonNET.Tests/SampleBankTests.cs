using System.Buffers.Binary;
using Xunit;
using XargonNET.Assets;
using XargonNET.Audio;

namespace XargonNET.Tests;

public class SampleBankTests
{
    private static SampleBank Real(int ep) =>
        SampleBank.Load(Path.Combine(AssetSet.FindAssetsDir(), $"AUDIO.XR{ep}"));

    // Builds a file with the 640-byte header: vocposn[50] int32 @0, voclen[50] int16 @200, vocrate[50] int16 @300.
    private static byte[] Build(int total, params (int Slot, int Pos, short Len)[] slots)
    {
        var f = new byte[total];
        foreach (var (slot, pos, len) in slots)
        {
            BinaryPrimitives.WriteInt32LittleEndian(f.AsSpan(4 * slot, 4), pos);
            BinaryPrimitives.WriteInt16LittleEndian(f.AsSpan(200 + 2 * slot, 2), len);
            BinaryPrimitives.WriteInt16LittleEndian(f.AsSpan(300 + 2 * slot, 2), 6993);
        }
        return f;
    }

    [Fact]
    public void SoundIdsMatchHeader()
    {
        Assert.Equal(1, Snd.Menu);
        Assert.Equal(32, Snd.HitWall);
        Assert.Equal(49, Snd.Bonus2);
        Assert.Equal(49, Snd.Max);
    }

    [Fact]
    public void Episode1BankHasAll49Samples()
    {
        var b = Real(1);
        Assert.Equal(49, b.Count);
        Assert.True(b.TryGet(1, out var pcm));
        Assert.Equal(1528, pcm.Length);
        Assert.False(b.TryGet(0, out _));
        Assert.False(b.TryGet(50, out _));
        Assert.False(b.TryGet(-1, out _));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void OtherEpisodesLoad(int ep) => Assert.True(Real(ep).Count > 0);

    [Fact]
    public void SyntheticSlotsReturnExactBytes()
    {
        var f = Build(1000, (1, 700, 3), (2, 800, 2));
        f[700] = 1; f[701] = 2; f[702] = 3; f[800] = 9; f[801] = 8;
        var b = SampleBank.FromBytes(f);
        Assert.Equal(2, b.Count);
        Assert.True(b.TryGet(1, out var a));
        Assert.Equal(new byte[] { 1, 2, 3 }, a);
        Assert.True(b.TryGet(2, out var c));
        Assert.Equal(new byte[] { 9, 8 }, c);
        Assert.False(b.TryGet(3, out _));
    }

    [Fact]
    public void SlotPastEndIsAbsentOthersStillWork()
    {
        var b = SampleBank.FromBytes(Build(1000, (1, 700, 3), (2, 999, 5), (3, -4, 2)));
        Assert.Equal(1, b.Count);
        Assert.True(b.TryGet(1, out _));
        Assert.False(b.TryGet(2, out _));
        Assert.False(b.TryGet(3, out _));
    }

    [Fact]
    public void ShortFileIsEmpty()
    {
        Assert.Equal(0, SampleBank.FromBytes(new byte[100]).Count);
        Assert.Equal(0, SampleBank.FromBytes(new byte[639]).Count);
    }

    [Fact]
    public void MissingPathIsEmpty()
    {
        var b = SampleBank.Load(Path.Combine(Path.GetTempPath(), "no-such-audio.xr9"));
        Assert.Equal(0, b.Count);
        Assert.False(b.TryGet(1, out _));
        Assert.Equal(0, SampleBank.Empty.Count);
    }
}

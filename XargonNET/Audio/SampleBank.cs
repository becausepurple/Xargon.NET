using System.Buffers.Binary;

namespace XargonNET.Audio;

/// <summary>
/// The sound samples in an episode's AUDIO.XRn (music.c): vocposn int32[50] at offset 0,
/// voclen int16[50] at 200, vocrate int16[50] at 300 (little endian). Slots 1..49 are used.
/// </summary>
public sealed class SampleBank
{
    public const int Slots = 50;
    private const int LenOffset = 200, RateOffset = 300, HeaderSize = 640;

    private readonly byte[]?[] _pcm = new byte[]?[Slots];
    private readonly int[] _rate = new int[Slots];

    public static SampleBank Empty { get; } = new();

    public int Count { get; private set; }

    public static SampleBank FromBytes(byte[] file)
    {
        if (file.Length < HeaderSize) return Empty;
        var bank = new SampleBank();
        for (int n = 1; n <= Snd.Max; n++)
        {
            long pos = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(4 * n, 4));
            int len = BinaryPrimitives.ReadInt16LittleEndian(file.AsSpan(LenOffset + 2 * n, 2));
            if (len <= 0 || pos < 0 || pos + len > file.Length) continue;
            bank._rate[n] = BinaryPrimitives.ReadInt16LittleEndian(file.AsSpan(RateOffset + 2 * n, 2));
            bank._pcm[n] = file.AsSpan((int)pos, len).ToArray();
            bank.Count++;
        }
        return bank;
    }

    public static SampleBank Load(string path)
    {
        try { return FromBytes(File.ReadAllBytes(path)); }
        catch (Exception) { return Empty; }
    }

    public bool TryGet(int id, out byte[] pcm)
    {
        var data = id < 1 || id > Snd.Max ? null : _pcm[id];
        pcm = data ?? [];
        return data is not null;
    }

    /// <summary>The playback rate recorded in the file header for a present slot (informational; playback uses a fixed rate), else 0.</summary>
    public int StoredRate(int id) => id < 1 || id > Snd.Max || _pcm[id] is null ? 0 : _rate[id];
}

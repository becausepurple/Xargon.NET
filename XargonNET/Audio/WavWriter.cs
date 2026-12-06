using System.Buffers.Binary;

namespace XargonNET.Audio;

/// <summary>Writes canonical 44-byte-header PCM WAV files (16-bit stereo); every field is written little-endian explicitly.</summary>
public static class WavWriter
{
    private const int HeaderSize = 44;

    /// <summary>The whole WAV file for interleaved L/R 16-bit samples.</summary>
    public static byte[] EncodeStereo16(ReadOnlySpan<short> interleaved, int sampleRate)
    {
        long dataLong = (long)interleaved.Length * 2;
        if (dataLong > uint.MaxValue - 36 || dataLong > int.MaxValue - HeaderSize)
            throw new ArgumentException("Too much audio for a WAV file.", nameof(interleaved));
        if (sampleRate <= 0 || (long)sampleRate * 4 > uint.MaxValue) throw new ArgumentOutOfRangeException(nameof(sampleRate));
        int data = (int)dataLong;
        var b = new byte[HeaderSize + data];
        var s = b.AsSpan();
        "RIFF"u8.CopyTo(s);
        BinaryPrimitives.WriteUInt32LittleEndian(s[4..], (uint)(36 + data));
        "WAVEfmt "u8.CopyTo(s[8..]);
        BinaryPrimitives.WriteUInt32LittleEndian(s[16..], 16);
        BinaryPrimitives.WriteUInt16LittleEndian(s[20..], 1);                    // PCM
        BinaryPrimitives.WriteUInt16LittleEndian(s[22..], 2);                    // channels
        BinaryPrimitives.WriteUInt32LittleEndian(s[24..], (uint)sampleRate);
        BinaryPrimitives.WriteUInt32LittleEndian(s[28..], (uint)sampleRate * 4); // byte rate
        BinaryPrimitives.WriteUInt16LittleEndian(s[32..], 4);                    // block align
        BinaryPrimitives.WriteUInt16LittleEndian(s[34..], 16);                   // bits per sample
        "data"u8.CopyTo(s[36..]);
        BinaryPrimitives.WriteUInt32LittleEndian(s[40..], (uint)data);
        for (int i = 0; i < interleaved.Length; i++)
            BinaryPrimitives.WriteInt16LittleEndian(s[(HeaderSize + i * 2)..], interleaved[i]);
        return b;
    }

    /// <summary>Writes (or overwrites) the file. IO exceptions propagate to the caller.</summary>
    public static void WriteStereo16(string path, ReadOnlySpan<short> interleaved, int sampleRate) =>
        File.WriteAllBytes(path, EncodeStereo16(interleaved, sampleRate));
}

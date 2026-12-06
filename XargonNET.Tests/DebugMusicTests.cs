using Xunit;
using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using XargonNET.Assets;
using XargonNET.Audio;
using XargonNET.Engine;

namespace XargonNET.Tests;

public class DebugMusicTests : IDisposable
{
    private readonly string _tmp = Path.Combine(Path.GetTempPath(), "xargon_dm_" + Guid.NewGuid().ToString("N"));

    public DebugMusicTests() => Directory.CreateDirectory(_tmp);

    public void Dispose()
    {
        try { Directory.Delete(_tmp, true); } catch (IOException) { }
    }

    private static string Real() => AssetSet.FindAssetsDir();

    // ---- WavWriter ----

    [Fact]
    public void WavHeaderIsCanonical()
    {
        short[] s = { 0, 1, -1, short.MaxValue, short.MinValue, 0x1234 };
        byte[] b = WavWriter.EncodeStereo16(s, 48000);
        Assert.Equal(44 + s.Length * 2, b.Length);
        Assert.Equal("RIFF", Encoding.ASCII.GetString(b, 0, 4));
        Assert.Equal((uint)(b.Length - 8), BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(4)));
        Assert.Equal("WAVEfmt ", Encoding.ASCII.GetString(b, 8, 8));
        Assert.Equal(16u, BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(16)));
        Assert.Equal(1, BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(20)));      // PCM
        Assert.Equal(2, BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(22)));      // stereo
        Assert.Equal(48000u, BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(24)));
        Assert.Equal(48000u * 4, BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(28)));
        Assert.Equal(4, BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(32)));
        Assert.Equal(16, BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(34)));
        Assert.Equal("data", Encoding.ASCII.GetString(b, 36, 4));
        Assert.Equal((uint)(s.Length * 2), BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(40)));
        for (int i = 0; i < s.Length; i++)
            Assert.Equal(s[i], BinaryPrimitives.ReadInt16LittleEndian(b.AsSpan(44 + i * 2)));
        Assert.Equal(0x34, b[44 + 5 * 2]); // little endian byte order explicit
        Assert.Equal(0x12, b[44 + 5 * 2 + 1]);
    }

    [Fact]
    public void WriteStereo16WritesTheEncodedBytesAndOverwrites()
    {
        string p = Path.Combine(_tmp, "a.wav");
        File.WriteAllBytes(p, new byte[1000]);
        short[] s = { 5, -5, 7, -7 };
        WavWriter.WriteStereo16(p, s, 44100);
        Assert.Equal(WavWriter.EncodeStereo16(s, 44100), File.ReadAllBytes(p));
    }

    // ---- lookup ----

    [Fact]
    public void SongPathLookup()
    {
        File.WriteAllBytes(Path.Combine(_tmp, "song_1.xr1"), new byte[1]);
        File.WriteAllBytes(Path.Combine(_tmp, "SONG_D.XR0"), new byte[1]);
        File.WriteAllBytes(Path.Combine(_tmp, "SONG_1.XR0"), new byte[1]);
        Assert.Equal("song_1.xr1", Path.GetFileName(DebugMusic.SongPath(_tmp, "1", 1)));          // case-insensitive
        Assert.Equal("SONG_1.XR0", Path.GetFileName(DebugMusic.SongPath(_tmp, "1", 2)));          // fallback
        Assert.Equal("SONG_D.XR0", Path.GetFileName(DebugMusic.SongPath(_tmp, "d", 1)));
        Assert.Equal("SONG_D.XR0", Path.GetFileName(DebugMusic.SongPath(_tmp, "D", 3)));
        Assert.Null(DebugMusic.SongPath(_tmp, "99", 1));
    }

    [Theory]
    [InlineData("../x")]
    [InlineData("a.b")]
    [InlineData("")]
    [InlineData("a/b")]
    [InlineData("a\\b")]
    [InlineData("..")]
    [InlineData("C:")]
    public void SongPathRejectsHostileNames(string name)
    {
        File.WriteAllBytes(Path.Combine(_tmp, "SONG_x.XR1"), new byte[1]);
        Assert.Null(DebugMusic.SongPath(_tmp, name, 1));
    }

    // ---- render ----

    private string RenderD(string file)
    {
        string p = Path.Combine(_tmp, file);
        Assert.Equal(0, DebugMusic.RenderWav("D", 1, p, Real));
        return p;
    }

    [Fact]
    public void RenderWavIsDeterministicAndLengthMatchesSongPlusTail()
    {
        byte[] a = File.ReadAllBytes(RenderD("a.wav"));
        byte[] b = File.ReadAllBytes(RenderD("b.wav"));
        Assert.Equal(a, b);

        var song = CmfSong.Load(AssetFolder.Resolve(Real(), "SONG_D.XR0"))!;
        long expected = song.EndTick * 48000L / song.TicksPerSecond + MusicSource.TailSamples;
        Assert.Equal(song.EndTick * 500L, expected - MusicSource.TailSamples); // SONG_D: tempo 100, tpq 58, clock 96
        Assert.Equal(expected, (a.Length - 44) / 4);
        Assert.Equal((uint)(expected * 4), BinaryPrimitives.ReadUInt32LittleEndian(a.AsSpan(40)));

        string hash = Convert.ToHexString(SHA256.HashData(a.AsSpan(44, 48000 * 4)));
        Assert.Equal("098EBDFD08BF5B4047E5D5A3A5755181AA7F75D93D5660BCABA90455896AE614", hash);
    }

    // ---- invalid arguments ----

    [Fact]
    public void InvalidArgumentsExitNonZero()
    {
        string ok = Path.Combine(_tmp, "x.wav");
        Assert.Equal(1, DebugMusic.RenderWav("NOPE", 1, ok, Real));
        Assert.Equal(1, DebugMusic.RenderWav("D", 9, ok, Real));
        Assert.Equal(1, DebugMusic.RenderWav("D", 0, ok, Real));
        Assert.Equal(1, DebugMusic.RenderWav("../D", 1, ok, Real));
        Assert.Equal(1, DebugMusic.RenderWav("D", 1, Path.Combine(_tmp, "missing_dir", "x.wav"), Real));
        Assert.Equal(1, DebugMusic.RenderWav("D", 1, _tmp, Real)); // a directory
        Assert.Equal(1, DebugMusic.RenderWav("D", 1, "", Real));
        Assert.Equal(1, DebugMusic.RenderWav("D", 1, ok, () => throw new DirectoryNotFoundException("none")));
        Assert.False(File.Exists(ok));
        Assert.Equal(1, DebugMusic.Play("NOPE", 1, null, Real));
        Assert.Equal(1, DebugMusic.Play("D", 9, null, Real));
        Assert.Equal(1, DebugMusic.Play("D", 1, 0, Real));
        Assert.Equal(1, DebugMusic.Play("D", 1, -3, Real));
        Assert.Equal(1, DebugMusic.Play("D", 1, double.NaN, Real));
        Assert.Equal(1, DebugMusic.Play("D", 1, 3601, Real));
    }

    [Fact]
    public void UnreadableSongExitsOne()
    {
        File.WriteAllBytes(Path.Combine(_tmp, "SONG_7.XR1"), new byte[] { 1, 2, 3 });
        Assert.Equal(1, DebugMusic.RenderWav("7", 1, Path.Combine(_tmp, "o.wav"), () => _tmp));
        Assert.Equal(1, DebugMusic.Play("7", 1, null, () => _tmp));
    }

    // ---- argument parsing ----

    [Theory]
    [InlineData(new[] { "--music-wav", "1", "song1.wav" }, "1", 1, "song1.wav")]
    [InlineData(new[] { "--music-wav", "D", "2", "o.wav" }, "D", 2, "o.wav")]
    [InlineData(new[] { "--music-wav", "1", "1", "o.wav" }, "1", 1, "o.wav")]
    [InlineData(new[] { "--music-wav", "32", "3", "o.wav" }, "32", 3, "o.wav")]
    [InlineData(new[] { "--music-wav", "1", "2" }, "1", 1, "2")]       // no third argument: FILE is "2"
    [InlineData(new[] { "--music-wav", "1", "4", "o.wav" }, "", 0, "")] // 4 is not an episode and a third argument exists
    public void WavArgsEpisodeFileAmbiguity(string[] args, string name, int ep, string file)
    {
        bool ok = DebugMusic.TryParseWavArgs(args, out string n, out int e, out string f, out string error);
        if (name.Length == 0) { Assert.False(ok); Assert.NotEmpty(error); return; }
        Assert.True(ok, error);
        Assert.Equal((name, ep, file), (n, e, f));
    }

    [Theory]
    [InlineData("--music-wav")]
    [InlineData("--music-wav 1")]
    [InlineData("--music-wav 1 a b c")]
    public void WavArgsRejectBadShapes(string line)
    {
        string[] args = line.Split(" ");
        Assert.False(DebugMusic.TryParseWavArgs(args, out _, out _, out _, out string error));
        Assert.NotEmpty(error);
    }

    [Theory]
    [InlineData(new[] { "--music", "D" }, "D", 1, null)]
    [InlineData(new[] { "--music", "D", "2" }, "D", 2, null)]
    [InlineData(new[] { "--music", "D", "--seconds", "2.5" }, "D", 1, 2.5)]
    [InlineData(new[] { "--music", "1", "3", "--seconds", "10" }, "1", 3, 10.0)]
    public void MusicArgsParse(string[] args, string name, int ep, double? seconds)
    {
        Assert.True(DebugMusic.TryParseMusicArgs(args, out string n, out int e, out double? s, out string error), error);
        Assert.Equal((name, ep, seconds), (n, e, s));
    }

    [Theory]
    [InlineData("--music")]
    [InlineData("--music D x")]
    [InlineData("--music D --seconds")]
    [InlineData("--music D --seconds abc")]
    [InlineData("--music D --seconds 0")]
    [InlineData("--music D --seconds -1")]
    [InlineData("--music D --seconds 3601")]
    [InlineData("--music D --seconds NaN")]
    [InlineData("--music D --seconds 1 extra")]
    public void MusicArgsRejectBad(string line)
    {
        string[] args = line.Split(" ");
        Assert.False(DebugMusic.TryParseMusicArgs(args, out _, out _, out _, out string error));
        Assert.NotEmpty(error);
    }

    [Fact]
    public void MusicArgsUseInvariantCulture()
    {
        var old = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            Assert.True(DebugMusic.TryParseMusicArgs(new[] { "--music", "D", "--seconds", "2.5" }, out _, out _, out double? s, out _));
            Assert.Equal(2.5, s);
        }
        finally { CultureInfo.CurrentCulture = old; }
    }
}

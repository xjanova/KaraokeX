using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace KaraokeX.Core.Play;

/// <summary>Writes 16-bit stereo sound to disk while it plays.</summary>
public sealed class WavWriter : IDisposable
{
    private readonly FileStream _file;
    private readonly byte[] _buf = new byte[8192];
    private readonly int _rate;
    private uint _dither = 22222;
    private long _bytes;

    public WavWriter(string path, int rate)
    {
        _rate = rate;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        _file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read, 1 << 16);
        Header();
    }

    private void Header()
    {
        Span<byte> h = stackalloc byte[44];
        "RIFF"u8.CopyTo(h);
        BinaryPrimitives.WriteUInt32LittleEndian(h[4..], (uint)Math.Min(uint.MaxValue, 36 + _bytes));
        "WAVEfmt "u8.CopyTo(h[8..]);
        BinaryPrimitives.WriteInt32LittleEndian(h[16..], 16);
        BinaryPrimitives.WriteInt16LittleEndian(h[20..], 1);
        BinaryPrimitives.WriteInt16LittleEndian(h[22..], 2);
        BinaryPrimitives.WriteInt32LittleEndian(h[24..], _rate);
        BinaryPrimitives.WriteInt32LittleEndian(h[28..], _rate * 4);
        BinaryPrimitives.WriteInt16LittleEndian(h[32..], 4);
        BinaryPrimitives.WriteInt16LittleEndian(h[34..], 16);
        "data"u8.CopyTo(h[36..]);
        BinaryPrimitives.WriteUInt32LittleEndian(h[40..], (uint)Math.Min(uint.MaxValue - 36, _bytes));
        _file.Position = 0;
        _file.Write(h);
        _file.Position = _file.Length;
    }

    public void Write(ReadOnlySpan<float> left, ReadOnlySpan<float> right)
    {
        var at = 0;
        for (var i = 0; i < left.Length; i++)
        {
            Put(left[i], ref at);
            Put(right[i], ref at);
            if (at == _buf.Length) { _file.Write(_buf); at = 0; }
        }
        if (at > 0) _file.Write(_buf, 0, at);
        _bytes += left.Length * 4L;
    }

    private void Put(float v, ref int at)
    {
        _dither = _dither * 196314165 + 907633515;
        var s = v * 32767f + _dither / (float)uint.MaxValue - 0.5f;
        BinaryPrimitives.WriteInt16LittleEndian(_buf.AsSpan(at), (short)Math.Clamp(MathF.Round(s), -32768, 32767));
        at += 2;
    }

    public void Dispose()
    {
        try { Header(); } finally { _file.Dispose(); }
    }
}

/// <summary>Reads small PCM or float WAV files, for sound effects and for playing a recording back.</summary>
public static class WavReader
{
    /// <exception cref="InvalidDataException">Not a WAV file this program can read.</exception>
    public static (float[] Left, float[] Right, int Rate) Read(string path)
    {
        var b = File.ReadAllBytes(path);
        if (b.Length < 44 || !b.AsSpan().StartsWith("RIFF"u8) || !b.AsSpan(8).StartsWith("WAVE"u8)) throw new InvalidDataException("Not a WAV file.");
        int format = 0, channels = 0, rate = 0, bits = 0, p = 12;
        while (p + 8 <= b.Length)
        {
            var id = b.AsSpan(p, 4);
            var len = (int)Math.Min(int.MaxValue, BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(p + 4)));
            var at = p + 8;
            len = Math.Min(len, b.Length - at);
            if (id.SequenceEqual("fmt "u8) && len >= 16)
            {
                format = BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(at));
                channels = BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(at + 2));
                rate = BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(at + 4));
                bits = BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(at + 14));
                if (format == 0xFFFE && len >= 26) format = BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(at + 24));
            }
            else if (id.SequenceEqual("data"u8)) return Decode(b.AsSpan(at, len), format, channels, rate, bits);
            p = at + len + (len & 1);
        }
        throw new InvalidDataException("The WAV file has no sound.");
    }

    private static (float[], float[], int) Decode(ReadOnlySpan<byte> d, int format, int channels, int rate, int bits)
    {
        var size = bits / 8;
        if (channels is < 1 or > 8 || rate is < 4000 or > 384000 || size is < 1 or > 4 || format is not (1 or 3) || (format == 3 && size != 4))
            throw new InvalidDataException("This kind of WAV file is not supported.");
        var frames = d.Length / (size * channels);
        float[] l = new float[frames], r = new float[frames];
        for (var i = 0; i < frames; i++)
        {
            var f = d.Slice(i * size * channels, size * channels);
            l[i] = Sample(f, size, format);
            r[i] = channels > 1 ? Sample(f[size..], size, format) : l[i];
        }
        return (l, r, rate);
    }

    private static float Sample(ReadOnlySpan<byte> s, int size, int format) => size switch
    {
        1 => (s[0] - 128) / 128f,
        2 => BinaryPrimitives.ReadInt16LittleEndian(s) / 32768f,
        3 => (s[0] << 8 | s[1] << 16 | s[2] << 24) / 2147483648f,
        _ when format == 3 => MemoryMarshal.Read<float>(s),
        _ => BinaryPrimitives.ReadInt32LittleEndian(s) / 2147483648f,
    };
}

using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace KaraokeX.Core.Formats;

/// <summary>
/// One eXtreme Karaoke song file. The whole file is XORed with an 8-byte key; inside are five zlib
/// streams in order: signature, song info, MIDI, lyric text, lyric cursor.
/// </summary>
public static class EmkFile
{
    private const ulong Key = 0x4399EAE99C4CF2AF; // AF F2 4C 9C E9 EA 99 43, little endian

    /// <summary>Unpacks the song. The bytes are unmasked in place.</summary>
    /// <exception cref="InvalidDataException">The file holds no playable song.</exception>
    public static SongData Parse(byte[] data)
    {
        Unmask(data);

        var blocks = new List<byte[]>(5);
        var i = 0;
        while (i + 6 < data.Length && blocks.Count < 8)
        {
            var hit = data.AsSpan(i).IndexOf((byte)0x78);
            if (hit < 0) break;
            i += hit;
            var block = ZlibDecoder.TryDecode(data, i, out var used);
            if (block is null) { i++; continue; }
            blocks.Add(block);
            i += used;
        }

        var m = blocks.FindIndex(IsMidi);
        if (m < 0) throw new InvalidDataException("The file has no MIDI data.");

        return new SongData
        {
            Info = m > 0 ? ParseInfo(blocks[m - 1]) : new Dictionary<string, string>(),
            Midi = SongData.Unwrap(blocks[m]),
            LyricText = m + 1 < blocks.Count ? SongData.Thai.GetString(blocks[m + 1]) : "",
            Cursor = m + 2 < blocks.Count ? SongData.ToCursor(blocks[m + 2]) : [],
        };
    }

    private static void Unmask(byte[] data)
    {
        var words = MemoryMarshal.Cast<byte, ulong>(data.AsSpan());
        for (var i = 0; i < words.Length; i++) words[i] ^= Key;
        for (var i = words.Length * 8; i < data.Length; i++) data[i] ^= (byte)(Key >> (i % 8 * 8));
    }

    /// <summary>About 6% of the library has the letters "MThd" overwritten as copy protection.</summary>
    private static bool IsMidi(byte[] b) => b.Length > 22 && (SongData.HeaderAt(b) >= 0 || BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(4)) == 6);

    private static Dictionary<string, string> ParseInfo(byte[] b)
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in SongData.Thai.GetString(b).Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            var eq = line.IndexOf('=');
            if (eq > 0) d[line[..eq].Trim()] = line[(eq + 1)..].Trim();
        }
        return d;
    }
}

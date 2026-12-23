using System.Runtime.InteropServices;
using System.Text;

namespace KaraokeX.Core.Formats;

/// <summary>
/// What a song file holds, whatever its kind: the music, and the words with their timing. A song is one
/// .emk or MIDI file, or the three files of a NCN song, whose names are then joined with "|".
/// </summary>
public sealed class SongData
{
    public const char Join = '|';
    public static readonly Encoding Thai = InitThai();
    private static readonly Encoding Strict8 = new UTF8Encoding(false, true);

    public IReadOnlyDictionary<string, string> Info { get; init; } = new Dictionary<string, string>();
    public required byte[] Midi { get; init; }
    /// <summary>Rows of words; the first four are title, artist, key and an empty one.</summary>
    public string LyricText { get; init; } = "";
    /// <summary>One number per character of the words: when it is sung.</summary>
    public ushort[] Cursor { get; init; } = [];

    private static Encoding InitThai()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return Encoding.GetEncoding(874);
    }

    public static bool IsMidiName(string file) => Path.GetExtension(file).ToLowerInvariant() is ".mid" or ".midi" or ".kar" or ".rmi";
    public static bool IsEmkName(string file) => Path.GetExtension(file).Equals(".emk", StringComparison.OrdinalIgnoreCase);

    public static SongData Load(string file) => Read(file, [.. file.Split(Join).Select(File.ReadAllBytes)]);

    /// <param name="name">Decides the kind of song.</param>
    /// <param name="parts">The bytes of each file. They may be changed.</param>
    /// <exception cref="InvalidDataException">There is no playable song inside.</exception>
    public static SongData Read(string name, byte[][] parts)
    {
        if (parts.Length == 3) return new SongData { Midi = Unwrap(parts[0]), LyricText = Decode(parts[1]), Cursor = ToCursor(parts[2]) };
        return IsMidiName(name) ? new SongData { Midi = Unwrap(parts[0]) } : EmkFile.Parse(parts[0]);
    }

    /// <summary>Some files carry a RIFF wrapper or a few stray bytes in front of the MIDI data.</summary>
    internal static int HeaderAt(byte[] b) => b.Length < 22 ? -1 : b.AsSpan(0, Math.Min(b.Length - 14, 64)).IndexOf("MThd"u8);

    internal static byte[] Unwrap(byte[] b)
    {
        var at = HeaderAt(b);
        if (at < 0 && b.Length > 22 && b.AsSpan(4, 4).SequenceEqual((ReadOnlySpan<byte>)[0, 0, 0, 6])) "MThd"u8.CopyTo(b); // overwritten as copy protection
        return at > 0 ? b[at..] : b;
    }

    internal static ushort[] ToCursor(byte[] b)
    {
        var c = MemoryMarshal.Cast<byte, ushort>(b.AsSpan(0, b.Length & ~1));
        var n = c.Length;
        while (n > 0 && c[n - 1] == 0xFFFF) n--;
        return c[..n].ToArray();
    }

    /// <summary>Thai Windows text, or UTF-8 when it is valid UTF-8 with more than plain letters.</summary>
    internal static string Decode(byte[] b)
    {
        if (b.AsSpan().ContainsAnyInRange((byte)0x80, (byte)0xFF))
            try { return Strict8.GetString(b).TrimStart('\uFEFF'); } catch (DecoderFallbackException) { }
        return Thai.GetString(b);
    }
}

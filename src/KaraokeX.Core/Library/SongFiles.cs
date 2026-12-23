using KaraokeX.Core.Formats;

namespace KaraokeX.Core.Library;

/// <summary>Recognises song files in ordinary folders.</summary>
public static class SongFiles
{
    public static bool IsPart(string file) => Path.GetExtension(file).ToLowerInvariant() is ".emk" or ".mid" or ".midi" or ".kar" or ".rmi" or ".lyr" or ".cur";

    /// <summary>
    /// Puts files together into songs. A NCN song is three files (music, words, cursor) with one name, either side
    /// by side or in three folders (Song\A, Lyrics\A, Cursor\A).
    /// </summary>
    public static List<string> Group(IEnumerable<string> files)
    {
        var songs = new List<string>();
        var music = new List<string>();
        var lyr = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var cur = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in files)
        {
            var kind = Path.GetExtension(f).ToLowerInvariant();
            if (kind == ".emk") songs.Add(f);
            else if (SongData.IsMidiName(f)) music.Add(f);
            else if (kind is ".lyr" or ".cur")
            {
                var map = kind == ".lyr" ? lyr : cur;
                var name = Path.GetFileNameWithoutExtension(f);
                if (!map.TryGetValue(name, out var list)) map[name] = list = [];
                list.Add(f);
            }
        }
        foreach (var m in music)
        {
            var name = Path.GetFileNameWithoutExtension(m);
            songs.Add(lyr.TryGetValue(name, out var l) && cur.TryGetValue(name, out var c) ? $"{m}{SongData.Join}{Nearest(m, l)}{SongData.Join}{Nearest(m, c)}" : m);
        }
        return songs;
    }

    /// <summary>With several sets of songs in one folder, the words must come from the same set as the music.</summary>
    private static string Nearest(string file, List<string> list)
    {
        if (list.Count == 1) return list[0];
        static int Shared(string a, string b) { var i = 0; while (i < a.Length && i < b.Length && char.ToLowerInvariant(a[i]) == char.ToLowerInvariant(b[i])) i++; return i; }
        return list.MaxBy(x => Shared(x, file))!;
    }

    /// <summary>The words and cursor that belong to a MIDI file on disk, if they are where NCN programs put them.</summary>
    public static string WithWords(string midi)
    {
        var dir = Path.GetDirectoryName(midi)!;
        var name = Path.GetFileNameWithoutExtension(midi);
        var up = Path.GetDirectoryName(Path.GetDirectoryName(dir) ?? "") ?? "";
        string? Find(string folder, string kind) => new[] { Path.Combine(dir, name + kind), Path.Combine(up, folder, Path.GetFileName(dir), name + kind), Path.Combine(Path.GetDirectoryName(dir) ?? "", folder, name + kind) }.FirstOrDefault(File.Exists);
        return Find("Lyrics", ".lyr") is { } l && Find("Cursor", ".cur") is { } c ? $"{midi}{SongData.Join}{l}{SongData.Join}{c}" : midi;
    }

    /// <summary>Reads a song's name out of the file. Null when it is not a song.</summary>
    public static Song? Describe(string path, string file, long stamp)
    {
        var name = Path.GetFileNameWithoutExtension(file.Split(SongData.Join)[0]).Trim();
        string title = "", artist = "", key = "", first = "";
        var tempo = 0;
        try
        {
            var data = SongData.Load(path);
            if (data.Info.Count > 0)
            {
                title = data.Info.GetValueOrDefault("TITLE", "");
                artist = data.Info.GetValueOrDefault("ARTIST", "");
                key = data.Info.GetValueOrDefault("KEY", "");
                first = data.Info.GetValueOrDefault("LYRIC_TITLE", "");
                _ = int.TryParse(data.Info.GetValueOrDefault("TEMPO"), out tempo);
            }
            else if (data.LyricText.Length > 0)
            {
                var rows = data.LyricText.Split('\n', 12);
                title = rows[0];
                artist = rows.ElementAtOrDefault(1) ?? "";
                key = rows.ElementAtOrDefault(2) ?? "";
                first = rows.Skip(4).Take(7).FirstOrDefault(r => r.Trim().Length > 2) ?? "";
            }
            else
            {
                var midi = MidiSong.Parse(data.Midi);
                if (midi.Duration <= 0) return null;
                var words = KarText.Read(midi);
                (title, artist, first) = (words.HeaderTitle, words.HeaderArtist, words.Lines.FirstOrDefault()?.Text ?? "");
                tempo = (int)midi.MainBpm();
            }
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { return null; }

        title = Clean(title);
        artist = Clean(artist);
        if (title.Length == 0)
        {
            // "Artist - Title" is how most MIDI files are named
            var at = name.IndexOf(" - ", StringComparison.Ordinal);
            title = Clean(at > 0 ? name[(at + 3)..] : name.Replace('_', ' '));
            if (at > 0 && artist.Length == 0) artist = Clean(name[..at]);
            if (title.Length == 0) title = name;
        }
        // a short name is the song's code; for long ones a short code is made up that stays the same
        var code = name.Length is > 0 and <= 14 && !file.EndsWith(".kar", StringComparison.OrdinalIgnoreCase) ? name : "M" + (Hash(file) & 0xFFFFFF).ToString("X6");
        return new Song { Code = code, Title = title, Artist = artist, Key = Clean(key), Tempo = tempo, FirstLyric = Clean(first), File = file, Stamp = stamp };
    }

    public static uint Hash(string s)
    {
        var h = 2166136261u;
        foreach (var c in s) h = (h ^ char.ToLowerInvariant(c)) * 16777619;
        return h;
    }

    internal static string Clean(string s)
    {
        var sb = new System.Text.StringBuilder(Math.Min(s.Length, 200));
        foreach (var c in s)
        {
            if (sb.Length >= 200) break;
            if (c is '\uFFFD' or < ' ' or (>= '\u0080' and < '\u00A0')) { if (sb.Length > 0 && sb[^1] != ' ') sb.Append(' '); continue; }
            if (c == ' ' && (sb.Length == 0 || sb[^1] == ' ')) continue;
            sb.Append(c);
        }
        return sb.ToString().Trim();
    }
}

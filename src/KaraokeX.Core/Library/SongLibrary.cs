using System.Buffers.Binary;
using System.Text;
using KaraokeX.Core.Formats;

namespace KaraokeX.Core.Library;

public sealed class Song
{
    public required string Code { get; set; }
    public required string Title { get; init; }
    public required string Artist { get; init; }
    public string Key { get; init; } = "";
    public int Tempo { get; init; }
    public string FirstLyric { get; init; } = "";
    /// <summary>Path below its folder; the three files of a NCN song are joined with "|".</summary>
    public required string File { get; init; }

    internal string Norm = "", NormArtist = "", LooseText = "", LooseLyric = "", GroupKey = "";
    internal int Id;
    /// <summary>Size and date of the files; 0 for songs from the old program's own list.</summary>
    internal long Stamp { get; init; }
    internal SongFolder Folder = null!;
    internal SongFacts Facts;

    public int Index => Id;
    public SongFacts Analysis => Facts;
}

/// <summary>What the background check found inside a song file. All zero means not checked yet.</summary>
public struct SongFacts
{
    public byte Checked;      // 1 = read fine, 2 = cannot be played
    public byte HasMelody;    // 1 = a guide melody exists, so pitch can be scored
    public byte Quality;      // 0..100
    public byte Instruments;  // channels in use
    public ushort Seconds;
    public ushort Lines;
}

public sealed record SearchHit(Song Song, int Versions);

public enum SearchField { All, Title, Artist, Code, Lyric }

/// <summary>A folder that songs come from. A folder of the old program brings its own song list along.</summary>
public sealed class SongFolder
{
    public required string Path { get; init; }
    public bool Extreme { get; init; }
    /// <summary>Not there right now: the drive is unplugged or the folder was moved.</summary>
    public bool Missing { get; init; }
    public int Count { get; internal set; }
}

/// <summary>
/// The song list, made of any number of folders. The old program's SONG.DBF is read once, other files are asked
/// for their names; a compact copy of both makes the next start fast. Searches are answered from memory.
/// </summary>
public sealed class SongLibrary
{
    private const string Magic = "KXSONGS5";
    /// <summary>Goes up when the check itself changes, so that every song is looked at again.</summary>
    private const string FactsMagic = "KXFACTS3";
    private const string EmkFolder = @"Songs\MIDI\EMK";
    /// <summary>Where the old program keeps songs that are not in its .emk folder.</summary>
    private static readonly string[] OtherFolders = [@"Songs\MIDI\NCN", @"Songs\MIDI\KMID"];

    public List<SongFolder> Folders { get; } = [];
    public Song[] Songs { get; private set; } = [];
    private Dictionary<string, Song> _byCode = [];
    private readonly string _cacheDir;

    private SongLibrary(string cacheDir) => _cacheDir = cacheDir;

    /// <summary>A folder of the old program.</summary>
    public static bool IsExtreme(string folder) => Directory.Exists(Path.Combine(folder, EmkFolder));

    /// <summary>Walks up from <paramref name="start"/> to the old program's folder.</summary>
    public static string? FindExtreme(string start)
    {
        for (var d = new DirectoryInfo(start); d is not null; d = d.Parent)
            if (IsExtreme(d.FullName)) return d.FullName;
        return null;
    }

    /// <summary>Looks for the old program near the top of every drive.</summary>
    public static List<string> FindOnThisPc()
    {
        var found = new List<string>();
        var look = new EnumerationOptions { IgnoreInaccessible = true };
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (drive.DriveType is not (DriveType.Fixed or DriveType.Removable) || !drive.IsReady) continue;
                if (IsExtreme(drive.RootDirectory.FullName)) found.Add(drive.RootDirectory.FullName);
                foreach (var a in Directory.EnumerateDirectories(drive.RootDirectory.FullName, "*", look))
                {
                    if (Path.GetFileName(a).Equals("Windows", StringComparison.OrdinalIgnoreCase)) continue;
                    if (IsExtreme(a)) { found.Add(a); continue; }
                    // one level deeper only where it is likely: slow drives must not be searched from end to end
                    var name = Path.GetFileName(a).ToLowerInvariant();
                    if (!((string[])["karaoke", "extreme", "คาราโอเกะ", "เพลง", "song", "music", "program", "download"]).Any(name.Contains)) continue;
                    foreach (var b in Directory.EnumerateDirectories(a, "*", look)) if (IsExtreme(b)) found.Add(b);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return found;
    }

    public static SongLibrary Open(IEnumerable<string> folders, string cacheDir, Action<string>? progress = null)
    {
        Directory.CreateDirectory(cacheDir);
        var lib = new SongLibrary(cacheDir);
        var all = new List<Song>();
        foreach (var path in folders)
        {
            var f = new SongFolder { Path = path, Extreme = IsExtreme(path), Missing = !Directory.Exists(path) };
            lib.Folders.Add(f);
            if (f.Missing) continue;
            if (f.Extreme) lib.AddExtreme(f, all, progress);
            lib.AddFiles(f, f.Extreme ? OtherFolders : [""], all, progress);
        }
        progress?.Invoke("เตรียมการค้นหา");
        lib.BuildIndex(all);
        lib.ReadFacts();
        return lib;
    }

    // ---------------------------------------------------------------- folders of the old program

    private void AddExtreme(SongFolder folder, List<Song> all, Action<string>? progress)
    {
        var stamp = Stamp(folder.Path);
        var cache = CachePath(folder, "list");
        var songs = ReadCache(cache, folder, stamp);
        if (songs is null)
        {
            progress?.Invoke("อ่านรายชื่อเพลง");
            songs = Import(folder.Path, progress);
            WriteCache(cache, folder, stamp, songs);
        }
        foreach (var s in songs) s.Folder = folder;
        all.AddRange(songs);
    }

    /// <summary>Changes when the database or any song folder changes.</summary>
    private static string Stamp(string root)
    {
        var sb = new StringBuilder();
        var dbf = new FileInfo(Path.Combine(root, "Data", "SONG.DBF"));
        if (dbf.Exists) sb.Append('|').Append(dbf.Length).Append('|').Append(dbf.LastWriteTimeUtc.Ticks);
        foreach (var d in new DirectoryInfo(Path.Combine(root, EmkFolder)).EnumerateDirectories().OrderBy(x => x.Name, StringComparer.Ordinal))
            sb.Append('|').Append(d.Name).Append(d.LastWriteTimeUtc.Ticks);
        return sb.ToString();
    }

    private static List<Song> Import(string root, Action<string>? progress)
    {
        var files = new Dictionary<string, string>(110_000, StringComparer.OrdinalIgnoreCase);
        foreach (var f in Directory.EnumerateFiles(Path.Combine(root, EmkFolder), "*.emk", SearchOption.AllDirectories))
            files.TryAdd(Path.GetFileNameWithoutExtension(f).Trim(), Path.GetRelativePath(root, f));

        var songs = new List<Song>(files.Count);
        var dbf = Path.Combine(root, "Data", "SONG.DBF");
        if (File.Exists(dbf))
        {
            foreach (var s in ReadDbf(dbf, files))
            {
                songs.Add(s);
                if (songs.Count % 20000 == 0) progress?.Invoke($"อ่านรายชื่อเพลง {songs.Count:N0} เพลง");
            }
        }

        // files the database does not know: read the name from the song itself
        var rest = new Song?[files.Count];
        Parallel.ForEach(files.Values.Select((rel, i) => (rel, i)), new ParallelOptions { MaxDegreeOfParallelism = 4 }, x => rest[x.i] = SongFiles.Describe(Path.Combine(root, x.rel), x.rel, 0));
        songs.AddRange(rest.OfType<Song>());
        return songs;
    }

    private static IEnumerable<Song> ReadDbf(string path, Dictionary<string, string> files)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 20, FileOptions.SequentialScan);
        var head = new byte[32];
        fs.ReadExactly(head);
        var rows = BinaryPrimitives.ReadInt32LittleEndian(head.AsSpan(4));
        int headLen = BinaryPrimitives.ReadUInt16LittleEndian(head.AsSpan(8)), rowLen = BinaryPrimitives.ReadUInt16LittleEndian(head.AsSpan(10));
        if (headLen < 65 || rowLen < 2) yield break;
        var defs = new byte[headLen - 32];
        fs.ReadExactly(defs);
        var fields = new Dictionary<string, (int At, int Len)>(StringComparer.OrdinalIgnoreCase);
        var at = 1;
        for (var i = 0; i + 32 <= defs.Length && defs[i] != 0x0D; i += 32)
        {
            var name = Encoding.ASCII.GetString(defs, i, 11);
            var zero = name.IndexOf('\0');
            fields[zero < 0 ? name : name[..zero]] = (at, defs[i + 16]);
            at += defs[i + 16];
        }

        var row = new byte[rowLen];
        string Text(string field) =>
            fields.TryGetValue(field, out var f) && f.At + f.Len <= rowLen ? SongFiles.Clean(SongData.Thai.GetString(row, f.At, f.Len)) : "";

        for (var n = 0; n < rows; n++)
        {
            if (fs.ReadAtLeast(row, rowLen, false) < rowLen) yield break;
            if (row[0] == (byte)'*') continue;
            var code = Text("CODE");
            // each file is used once; what is left over afterwards is read from the files themselves
            if (code.Length == 0 || !files.Remove(code, out var rel)) continue;
            yield return new Song
            {
                Code = code,
                Title = Text("TITLE") is { Length: > 0 } t ? t : code,
                Artist = Text("ARTIST"),
                Key = Text("KEY"),
                Tempo = int.TryParse(Text("TEMPO"), out var tempo) ? tempo : 0,
                FirstLyric = Text("LYR_TITLE"),
                File = rel,
            };
        }
    }

    // ---------------------------------------------------------------- ordinary folders

    /// <summary>Finds the song files of a folder. Only new and changed files are opened.</summary>
    private void AddFiles(SongFolder folder, string[] below, List<Song> all, Action<string>? progress)
    {
        var files = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        var look = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, MaxRecursionDepth = 16 };
        foreach (var sub in below)
        {
            var start = new DirectoryInfo(Path.Combine(folder.Path, sub));
            if (!start.Exists) continue;
            foreach (var f in start.EnumerateFiles("*", look))
            {
                if (!SongFiles.IsPart(f.Name)) continue;
                files[Path.GetRelativePath(folder.Path, f.FullName)] = f.Length * 31 + f.LastWriteTimeUtc.Ticks;
                if (files.Count % 2000 == 0) progress?.Invoke($"กำลังหาไฟล์เพลง พบ {files.Count:N0} ไฟล์");
            }
        }
        if (files.Count == 0) return;

        var cache = CachePath(folder, "files");
        var known = (ReadCache(cache, folder, "") ?? []).ToDictionary(s => s.File, StringComparer.OrdinalIgnoreCase);
        var groups = SongFiles.Group(files.Keys);
        groups.Sort(StringComparer.OrdinalIgnoreCase);
        var songs = new Song?[groups.Count];
        int read = 0, bad = 0;
        Parallel.For(0, groups.Count, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i =>
        {
            var file = groups[i];
            var parts = file.Split(SongData.Join);
            var stamp = parts.Aggregate(17L, (sum, p) => unchecked(sum * 1000003 + files[p])) | 1; // never 0: that marks songs of the old program
            if (known.TryGetValue(file, out var old) && old.Stamp == stamp) { songs[i] = old; return; }
            songs[i] = SongFiles.Describe(string.Join(SongData.Join, parts.Select(p => Path.Combine(folder.Path, p))), file, stamp);
            if (songs[i] is null) Interlocked.Increment(ref bad);
            if (Interlocked.Increment(ref read) % 200 == 0) progress?.Invoke($"กำลังอ่านชื่อเพลงใหม่ {read:N0} เพลง");
        });
        var list = songs.OfType<Song>().ToList();
        if (read - bad > 0 || list.Count != known.Count) WriteCache(cache, folder, "", list);
        foreach (var s in list) s.Folder = folder;
        all.AddRange(list);
    }

    // ---------------------------------------------------------------- cache

    private string FactsPath => Path.Combine(_cacheDir, "facts.bin");
    private string CachePath(SongFolder f, string kind) => Path.Combine(_cacheDir, $"{SongFiles.Hash(f.Path):x8}.{kind}");

    private static List<Song>? ReadCache(string path, SongFolder folder, string stamp)
    {
        try
        {
            if (!File.Exists(path)) return null;
            using var r = new BinaryReader(new MemoryStream(File.ReadAllBytes(path)));
            if (r.ReadString() != Magic || !r.ReadString().Equals(folder.Path, StringComparison.OrdinalIgnoreCase) || r.ReadString() != stamp) return null;
            var n = r.ReadInt32();
            var songs = new List<Song>(n);
            for (var i = 0; i < n; i++)
                songs.Add(new Song
                {
                    Code = r.ReadString(), Title = r.ReadString(), Artist = r.ReadString(), Key = r.ReadString(),
                    Tempo = r.ReadInt32(), FirstLyric = r.ReadString(), File = r.ReadString(), Stamp = r.ReadInt64(),
                });
            return songs;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException or ArgumentException or OverflowException or OutOfMemoryException) { return null; }
    }

    private static void WriteCache(string path, SongFolder folder, string stamp, List<Song> songs)
    {
        using var ms = new MemoryStream(1 << 20);
        using (var w = new BinaryWriter(ms, Encoding.UTF8, true))
        {
            w.Write(Magic); w.Write(folder.Path); w.Write(stamp); w.Write(songs.Count);
            foreach (var s in songs)
            {
                w.Write(s.Code); w.Write(s.Title); w.Write(s.Artist); w.Write(s.Key);
                w.Write(s.Tempo); w.Write(s.FirstLyric); w.Write(s.File); w.Write(s.Stamp);
            }
        }
        SafeFile.Write(path, ms.GetBuffer().AsSpan(0, (int)ms.Length));
    }

    /// <summary>What a check found belongs to this very file: after a change it is checked again.</summary>
    private static string FactKey(Song s) => s.Stamp == 0 ? s.Code : $"{s.File}#{s.Stamp:x}";

    private void ReadFacts()
    {
        try
        {
            if (!File.Exists(FactsPath)) return;
            var byKey = new Dictionary<string, Song>(Songs.Length, StringComparer.OrdinalIgnoreCase);
            foreach (var s in Songs) byKey.TryAdd(FactKey(s), s);
            using var r = new BinaryReader(new MemoryStream(File.ReadAllBytes(FactsPath)));
            if (r.ReadString() != FactsMagic) return;
            for (var n = r.ReadInt32(); n > 0; n--)
            {
                var code = r.ReadString();
                var f = new SongFacts
                {
                    Checked = r.ReadByte(), HasMelody = r.ReadByte(), Quality = r.ReadByte(), Instruments = r.ReadByte(),
                    Seconds = r.ReadUInt16(), Lines = r.ReadUInt16(),
                };
                if (byKey.TryGetValue(code, out var s)) s.Facts = f;
            }
        }
        catch (Exception e) when (e is IOException or FormatException) { }
    }

    /// <summary>Stores what a check of the song file found. Call <see cref="SaveFacts"/> to keep it.</summary>
    public void SetFacts(Song song, SongFacts facts) => song.Facts = facts;

    public void SaveFacts()
    {
        using var ms = new MemoryStream(4 << 20);
        using (var w = new BinaryWriter(ms, Encoding.UTF8, true))
        {
            w.Write(FactsMagic);
            w.Write(Songs.Count(s => s.Facts.Checked != 0));
            foreach (var s in Songs)
            {
                var f = s.Facts;
                if (f.Checked == 0) continue;
                w.Write(FactKey(s)); w.Write(f.Checked); w.Write(f.HasMelody); w.Write(f.Quality); w.Write(f.Instruments);
                w.Write(f.Seconds); w.Write(f.Lines);
            }
        }
        SafeFile.Write(FactsPath, ms.GetBuffer().AsSpan(0, (int)ms.Length));
    }

    // ---------------------------------------------------------------- search

    private void BuildIndex(List<Song> all)
    {
        // a code names one song: the same song from a second folder is left out, another song gets a new code
        _byCode = new Dictionary<string, Song>(all.Count, StringComparer.OrdinalIgnoreCase);
        var songs = new List<Song>(all.Count);
        foreach (var s in all)
        {
            var code = s.Code;
            for (var n = 2; !_byCode.TryAdd(code, s); n++)
            {
                var other = _byCode[code];
                if (other.Title == s.Title && other.Artist == s.Artist) { code = ""; break; }
                code = $"{s.Code}~{n}";
            }
            if (code.Length == 0) continue;
            s.Code = code;
            s.Folder.Count++;
            songs.Add(s);
        }
        Songs = [.. songs];
        Parallel.ForEach(System.Collections.Concurrent.Partitioner.Create(0, Math.Max(1, Songs.Length)), range =>
        {
            for (var i = range.Item1; i < Math.Min(range.Item2, Songs.Length); i++)
            {
                var s = Songs[i];
                s.Id = i;
                s.Norm = ThaiText.Normalize(s.Title);
                s.NormArtist = ThaiText.Normalize(s.Artist);
                s.LooseText = ThaiText.Loose(s.Norm) + "\n" + ThaiText.Loose(s.NormArtist);
                s.LooseLyric = ThaiText.Loose(ThaiText.Normalize(s.FirstLyric));
                s.GroupKey = ThaiText.SongKey(s.Title, s.Artist);
            }
        });
    }

    public Song? ByCode(string code) => _byCode.GetValueOrDefault(code.Trim());

    /// <summary>
    /// Finds songs. Words are matched against title and artist together ("คิดถึง ยอดรัก" works), the
    /// best match comes first, and recordings of the same song are folded into one row.
    /// </summary>
    public List<SearchHit> Search(string query, SearchField field = SearchField.All, int limit = 200, bool fold = true, Func<Song, bool>? filter = null)
    {
        var words = query.Split([' ', '\t', '/', ','], StringSplitOptions.RemoveEmptyEntries)
            .Select(ThaiText.Normalize).Where(w => w.Length > 0).Distinct().Take(6).ToArray();
        var whole = ThaiText.Normalize(query);
        if (words.Length == 0 && filter is null) return [];
        var loose = words.Select(ThaiText.Loose).ToArray();
        var wholeLoose = ThaiText.Loose(whole);

        var found = new List<(int Score, Song Song)>(512);
        Parallel.ForEach(System.Collections.Concurrent.Partitioner.Create(0, Math.Max(1, Songs.Length), 8192), () => new List<(int, Song)>(64), (range, _, mine) =>
        {
            for (var i = range.Item1; i < Math.Min(range.Item2, Songs.Length); i++)
            {
                var s = Songs[i];
                if (s.Facts.Checked == 2 || filter is not null && !filter(s)) continue;
                var score = words.Length == 0 ? 1 : Score(s, words, loose, whole, wholeLoose, field);
                if (score > 0) mine.Add((score, s));
            }
            return mine;
        }, mine => { lock (found) found.AddRange(mine); });
        return Best(found, limit, fold);
    }

    /// <summary>Sorts what was found, best first, and folds recordings of the same song into one row.</summary>
    private static List<SearchHit> Best(List<(int Score, Song Song)> found, int limit, bool fold)
    {
        found.Sort((a, b) =>
        {
            var c = b.Score.CompareTo(a.Score);
            if (c != 0) return c;
            c = b.Song.Facts.Quality.CompareTo(a.Song.Facts.Quality);
            if (c != 0) return c;
            c = string.CompareOrdinal(a.Song.Norm, b.Song.Norm);
            return c != 0 ? c : a.Song.Id.CompareTo(b.Song.Id);
        });

        if (!fold) return [.. found.Take(limit).Select(x => new SearchHit(x.Song, 1))];

        var rows = new List<Song>(limit);
        var seen = new Dictionary<string, (int Row, int Count)>(StringComparer.Ordinal);
        foreach (var (_, s) in found)
        {
            if (seen.TryGetValue(s.GroupKey, out var g))
            {
                seen[s.GroupKey] = (g.Row, g.Count + 1);
                if (g.Row < rows.Count && s.Facts.Quality > rows[g.Row].Facts.Quality) rows[g.Row] = s;
            }
            else if (rows.Count < limit)
            {
                seen[s.GroupKey] = (rows.Count, 1);
                rows.Add(s);
            }
        }
        return [.. rows.Select(s => new SearchHit(s, seen[s.GroupKey].Count))];
    }

    /// <summary>
    /// For words that find nothing or almost nothing as they were typed: the keyboard was in the other language, "เพลง" stands in
    /// front, title and singer are written in one piece, or something is misspelt. Said is what was looked for instead, empty for a likeness.
    /// </summary>
    public (string Said, List<SearchHit> Hits) Nearest(string query, SearchField field = SearchField.All, int limit = 30, Func<Song, bool>? filter = null)
    {
        query = query.Trim();
        if (field == SearchField.Code || ThaiText.Normalize(query).Length < 2) return ("", []);
        var other = ThaiText.OtherKeyboard(query);
        if (other != query && ThaiText.Normalize(other).Length > 1 && Search(other, field, limit, true, filter) is { Count: > 0 } switched) return (other, switched);
        foreach (var lead in (string[])["เพลงของ", "เพลง"])
            if (query.StartsWith(lead, StringComparison.Ordinal) && query[lead.Length..].Trim() is { Length: > 1 } rest && Search(rest, field, limit, true, filter) is { Count: > 0 } named) return (rest, named);

        var words = query.Split([' ', '\t', '/', ','], StringSplitOptions.RemoveEmptyEntries).Select(w => ThaiText.Loose(ThaiText.Normalize(w))).Where(w => w.Length > 0).Distinct().Take(6).ToArray();
        if (words.Length == 0) return ("", []);
        var near = words.Select(w => new Near(w)).ToArray();
        var length = words.Sum(w => w.Length);
        var found = new List<(int Score, Song Song)>();
        Parallel.ForEach(System.Collections.Concurrent.Partitioner.Create(0, Math.Max(1, Songs.Length), 8192), () => new List<(int, Song)>(), (range, _, mine) =>
        {
            for (var i = range.Item1; i < Math.Min(range.Item2, Songs.Length); i++)
            {
                var s = Songs[i];
                if (s.Facts.Checked == 2 || filter is not null && !filter(s)) continue;
                var split = s.LooseText.IndexOf('\n');
                var title = field == SearchField.Artist ? default : s.LooseText.AsSpan(0, split);
                var artist = field == SearchField.Title ? default : s.LooseText.AsSpan(split + 1);
                if (field == SearchField.Lyric) { title = s.LooseLyric; artist = default; }
                if (words.Length == 1 && (InOnePiece(words[0], title, artist) || InOnePiece(words[0], artist, title))) { mine.Add((1000 - Math.Min(90, title.Length), s)); continue; }
                var wrong = 0;
                foreach (var n in near)
                {
                    var e = Math.Min(n.Errors(title), n.Errors(artist));
                    if (e > n.Most) { wrong = -1; break; }
                    wrong += e;
                }
                if (wrong >= 0) mine.Add((900 - wrong * 100 - Math.Min(90, Math.Abs(title.Length - length)), s));
            }
            return mine;
        }, mine => { lock (found) found.AddRange(mine); });
        if (found.Count == 0) return ("", []);
        var enough = found.Max(f => f.Score) - 150; // clearly worse guesses only hide the good ones
        found.RemoveAll(f => f.Score < enough);
        return ("", Best(found, limit, true));
    }

    /// <summary>The words begin in one text and go on in the other: "คิดถึงยอดรัก".</summary>
    private static bool InOnePiece(ReadOnlySpan<char> words, ReadOnlySpan<char> first, ReadOnlySpan<char> then)
    {
        const int least = 3;
        if (words.Length < 2 * least || !first.Contains(words[..least], StringComparison.Ordinal) || !then.Contains(words[^least..], StringComparison.Ordinal)) return false;
        for (var i = least; i <= words.Length - least; i++)
        {
            if (!first.Contains(words[..i], StringComparison.Ordinal)) return false;
            if (!ThaiText.IsCombining(words[i]) && then.Contains(words[i..], StringComparison.Ordinal)) return true;
        }
        return false;
    }

    /// <summary>Counts how many letters are wrong, missing or too many where a word fits best into a text.</summary>
    private readonly struct Near
    {
        private readonly string _word;
        public int Most { get; }
        public Near(string word)
        {
            _word = string.Concat(word.Take(40).Select(ThaiText.Sound));
            Most = _word.Length < 4 ? 0 : _word.Length < 8 ? 1 : 2;
        }

        public int Errors(ReadOnlySpan<char> text)
        {
            var m = _word.Length;
            if (text.Length < m - Most) return 99;
            Span<int> row = stackalloc int[m + 1];
            for (var j = 0; j <= m; j++) row[j] = j;
            var best = row[m];
            foreach (var raw in text)
            {
                var c = ThaiText.Sound(raw);
                var corner = 0; // the word may begin anywhere in the text
                for (var j = 1; j <= m; j++)
                {
                    var cost = Math.Min(corner + (_word[j - 1] == c ? 0 : 1), Math.Min(row[j], row[j - 1]) + 1);
                    corner = row[j];
                    row[j] = cost;
                }
                best = Math.Min(best, row[m]);
                if (best == 0) break;
            }
            return best;
        }
    }

    private static bool Sung(Song s, string[] loose)
    {
        foreach (var w in loose) if (!s.LooseLyric.Contains(w, StringComparison.Ordinal)) return false;
        return true;
    }

    private static int Score(Song s, string[] words, string[] loose, string whole, string wholeLoose, SearchField field)
    {
        if (field is SearchField.All or SearchField.Code)
        {
            if (whole.Length > 0 && s.Code.Equals(whole, StringComparison.OrdinalIgnoreCase)) return 1000;
            if (field == SearchField.Code) return s.Code.StartsWith(whole, StringComparison.OrdinalIgnoreCase) ? 500 - Math.Min(99, s.Code.Length) : 0;
        }
        if (field == SearchField.Lyric)
            return Sung(s, loose) ? 100 : 0;

        var useTitle = field != SearchField.Artist;
        var useArtist = field != SearchField.Title;
        if (useTitle)
        {
            if (s.Norm == whole) return 900;
            if (whole.Length > 1 && s.Norm.StartsWith(whole, StringComparison.Ordinal)) return 800 - Math.Min(90, s.Norm.Length - whole.Length);
        }
        if (useArtist && whole.Length > 1)
        {
            if (s.NormArtist == whole) return 700;
            if (s.NormArtist.StartsWith(whole, StringComparison.Ordinal)) return 650 - Math.Min(40, s.NormArtist.Length - whole.Length);
        }
        if (useTitle && whole.Length > 1 && s.Norm.Contains(whole, StringComparison.Ordinal)) return 600 - Math.Min(90, s.Norm.Length - whole.Length);
        if (useArtist && whole.Length > 1 && s.NormArtist.Contains(whole, StringComparison.Ordinal)) return 480;

        // every word must appear somewhere, spelled exactly or without tone marks
        var split = s.LooseText.IndexOf('\n');
        var title = s.LooseText.AsSpan(0, split);
        var artist = s.LooseText.AsSpan(split + 1);
        var exact = 0;
        for (var i = 0; i < words.Length; i++)
        {
            var inTitle = useTitle && title.Contains(loose[i], StringComparison.Ordinal);
            var inArtist = useArtist && artist.Contains(loose[i], StringComparison.Ordinal);
            // somebody may know only the first words of the song; short ones would find half of the list
            if (!inTitle && !inArtist) return field == SearchField.All && wholeLoose.Length > 3 && Sung(s, loose) ? 50 : 0;
            if (useTitle && s.Norm.Contains(words[i], StringComparison.Ordinal) || useArtist && s.NormArtist.Contains(words[i], StringComparison.Ordinal)) exact++;
        }
        var startsLoose = useTitle && title.StartsWith(wholeLoose, StringComparison.Ordinal);
        return 200 + exact * 40 + (startsLoose ? 150 : 0) - Math.Min(90, s.Norm.Length);
    }

    /// <summary>Every recording of the same song, best first.</summary>
    public List<Song> Versions(Song song) =>
        [.. Songs.Where(s => s.GroupKey == song.GroupKey).OrderByDescending(s => s.Facts.Quality).ThenBy(s => s.Id)];

    /// <summary>What <see cref="SongData.Load"/> takes: one path, or three joined ones for a NCN song.</summary>
    public string FullPath(Song s) => string.Join(SongData.Join, s.File.Split(SongData.Join).Select(p => Path.Combine(s.Folder.Path, p)));
}

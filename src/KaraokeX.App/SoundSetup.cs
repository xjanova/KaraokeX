using KaraokeX.App.Audio;
using KaraokeX.Core.Formats;
using KaraokeX.Core.Play;
using KaraokeX.Core.Synth;

namespace KaraokeX.App;

/// <summary>Opens SoundFonts, applies the sound map and makes short tryouts of instruments.</summary>
internal sealed class SoundSetup : IDisposable
{
    private readonly Dictionary<string, SoundFont> _open = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _bad = new(StringComparer.OrdinalIgnoreCase);
    private readonly Lock _gate = new();

    public SoundFont? Open(string path)
    {
        lock (_gate)
        {
            if (_open.TryGetValue(path, out var f)) return f;
            try
            {
                f = new SoundFont(path);
                _open[path] = f;
                _bad.Remove(path);
                return f;
            }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
            {
                Log.Write($"soundfont {Path.GetFileName(path)}: {e.Message}");
                _bad[path] = e is FileNotFoundException or DirectoryNotFoundException ? "ไม่พบไฟล์นี้แล้ว" : "ไฟล์นี้ไม่ใช่ SoundFont ที่ใช้ได้";
                return null;
            }
        }
    }

    public string? Problem(string path) { lock (_gate) return _bad.GetValueOrDefault(path); }

    /// <summary>Adds the fonts of the old program to the list. They wait behind our own font; only a build without it plays with them at once, best all-round font first.</summary>
    public static void FindFonts(SoundSettings s, string root)
    {
        var folder = Path.Combine(root, "SoundFont");
        if (!Directory.Exists(folder)) return;
        var known = s.Fonts.Select(f => f.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var first = s.Fonts.All(f => IsOwn(f.Path)) && !File.Exists(OwnPath(OwnNames[0]));
        var at = 0;
        var sizes = new HashSet<long>();
        foreach (var f in s.Fonts) if (File.Exists(f.Path)) sizes.Add(new FileInfo(f.Path).Length);
        foreach (var file in new DirectoryInfo(folder).EnumerateFiles("*.sf2").OrderBy(f => Rank(f.Name)).ThenBy(f => f.Name))
        {
            if (known.Contains(file.FullName) || !sizes.Add(file.Length)) continue; // the library holds one font twice
            var entry = new FontEntry { Path = file.FullName, On = first && Rank(file.Name) < 2 };
            if (first) s.Fonts.Insert(at++, entry); else s.Fonts.Add(entry); // the font that came with the program fills the gaps behind them
        }
        if (first && s.Fonts.Count > 0 && !s.Fonts.Any(f => f.On)) s.Fonts[0].On = true;
    }

    // the prize-winning font has every GM instrument; the GS font behind it adds the variations it lacks
    private static int Rank(string name) => name.Contains("ประกวด") ? 0 : name.StartsWith("Kongmusic", StringComparison.OrdinalIgnoreCase) ? 1 : name.StartsWith("Nong", StringComparison.OrdinalIgnoreCase) ? 2 : 3;

    // ---------------------------------------------------------------- the fonts that come with the program

    /// <summary>Our own font first. The older one stays for those who like it, but off: two whole fonts at once would mix two bands.</summary>
    private static readonly string[] OwnNames = ["XMAN-Karaoke-GM.sf2", "GeneralUser-GS.sf2"];
    private static bool Is(string path, string name) => path.EndsWith(@"\sounds\" + name, StringComparison.OrdinalIgnoreCase);
    private static string OwnPath(string name) => Path.Combine(AppContext.BaseDirectory, "sounds", name);
    private static bool IsOwn(string path) => OwnNames.Any(name => Is(path, name));

    /// <summary>Keeps the program's own fonts in the list, each for itself, also after the program's folder was moved.</summary>
    public static void AddOwn(SoundSettings s)
    {
        foreach (var name in OwnNames)
        {
            var path = OwnPath(name);
            if (!File.Exists(path)) continue; // ours is too big for GitHub: a build from the code alone has only the older one
            var kept = false;
            for (var i = 0; i < s.Fonts.Count; i++)
            {
                if (!Is(s.Fonts[i].Path, name)) continue;
                if (kept) { s.Fonts.RemoveAt(i--); continue; }
                s.Fonts[i].Path = path;
                kept = true;
            }
            foreach (var m in s.Instruments.Values.Concat(s.Drums.Values)) if (Is(m.Font, name)) m.Font = path;
            if (kept) continue;
            var none = !s.Fonts.Any(f => f.On);
            s.Fonts.Insert(none ? 0 : s.Fonts.Count, new FontEntry { Path = path, On = none });
        }
    }

    /// <summary>Our font takes the place of the older one where that is the main font. Who chose another font keeps it.</summary>
    /// <returns>False while our font is not here, so that it can be done later.</returns>
    public static bool OfferOwn(SoundSettings s)
    {
        if (s.Fonts.Find(f => Is(f.Path, OwnNames[0])) is not { } ours || !File.Exists(ours.Path)) return false;
        if (s.Fonts.Find(f => f.On) is { } main && Is(main.Path, OwnNames[1]))
        {
            s.Fonts.Remove(ours);
            s.Fonts.Insert(s.Fonts.IndexOf(main), ours);
            ours.On = true;
            main.On = false;
        }
        return true;
    }

    /// <summary>Earlier versions switched the old program's fonts on by themselves. Where that is still so, ours leads now; a choice somebody made stays.</summary>
    /// <returns>False while our font is not here, so that it can be done later.</returns>
    public static bool LeadOverOld(SoundSettings s)
    {
        if (s.Fonts.Find(f => Is(f.Path, OwnNames[0])) is not { } ours || !File.Exists(ours.Path)) return false;
        var on = s.Fonts.FindAll(f => f.On);
        static bool Automatic(FontEntry f) => Path.GetFileName(Path.GetDirectoryName(f.Path)) == "SoundFont" && Rank(Path.GetFileName(f.Path)) < 2;
        if (on.Count == 0 || !on.All(Automatic)) return true;
        foreach (var f in on) f.On = false;
        s.Fonts.Remove(ours);
        s.Fonts.Insert(0, ours);
        ours.On = true;
        return true;
    }

    /// <summary>Switches the fonts that came with the program off, for another one that has every sound itself.</summary>
    public static void RestOwn(SoundSettings s) { foreach (var f in s.Fonts) if (IsOwn(f.Path)) f.On = false; }

    /// <summary>Looks for SoundFonts on every drive, nearest folders first, for a limited time.</summary>
    public static List<string> FindOnThisPc(TimeSpan limit)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var found = new System.Collections.Concurrent.ConcurrentBag<FileInfo>();
        var skip = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Windows", "$Recycle.Bin", "System Volume Information", "node_modules", ".git", "WinSxS", "Recovery" };
        var look = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.System | FileAttributes.ReparsePoint };
        // one search for each drive: a slow one must not use up the time of the others
        Parallel.ForEach(DriveInfo.GetDrives().Where(d => d.DriveType is DriveType.Fixed or DriveType.Removable), drive =>
        {
            try { if (!drive.IsReady) return; } catch (IOException) { return; }
            var next = new Queue<(DirectoryInfo Folder, int Depth)>([(drive.RootDirectory, 0)]);
            while (next.Count > 0 && clock.Elapsed < limit && found.Count < 200)
            {
                var (folder, depth) = next.Dequeue();
                try
                {
                    foreach (var f in folder.EnumerateFiles("*.sf2", look)) if (IsFont(f)) found.Add(f);
                    if (depth < 7) foreach (var d in folder.EnumerateDirectories("*", look)) if (!skip.Contains(d.Name)) next.Enqueue((d, depth + 1));
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
        });
        return [.. found.Where(f => !IsOwn(f.FullName)).OrderBy(f => f.FullName.Length).DistinctBy(f => f.Length).OrderBy(f => f.Name).Select(f => f.FullName).Take(60)];
    }

    private static bool IsFont(FileInfo f)
    {
        try
        {
            using var s = f.OpenRead();
            Span<byte> head = stackalloc byte[12];
            return s.ReadAtLeast(head, 12, false) == 12 && head[..4].SequenceEqual("RIFF"u8) && head[8..].SequenceEqual("sfbk"u8);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    public SoundBank Build(SoundSettings s)
    {
        var fonts = new List<SoundFont>();
        foreach (var f in s.Fonts) if (f.On && Open(f.Path) is { } font) fonts.Add(font);
        // never silent: a wrong selection falls back to any font that opens
        if (fonts.Count == 0) foreach (var f in s.Fonts) if (Open(f.Path) is { } font) { fonts.Add(font); break; }

        var bank = new SoundBank { Fonts = [.. fonts], MelodicGain = [.. s.MelodicGain], DrumGain = [.. s.DrumGain] };
        foreach (var (program, m) in s.Instruments) if (program is >= 0 and < 128) bank.Instruments[program] = Route(m, false);
        foreach (var (key, m) in s.Drums) if (key is >= 0 and < 128) bank.Drums[key] = Route(m, true);
        return bank;
    }

    private SoundRoute Route(MapEntry m, bool drum)
    {
        SfPreset? preset = null;
        if (m.Font.Length > 0 && Open(m.Font) is { } font) preset = font.Find(drum ? 128 : m.Bank, m.Program) ?? (drum ? font.Presets.FirstOrDefault(p => p.Bank == 128) : font.Find(0, m.Program));
        return new SoundRoute { Preset = preset, Key = drum ? m.Key : -1, Transpose = drum ? 0 : m.Transpose, Mute = m.Mute, Note = new NoteRoute(m.Gain, m.Pan, m.Cents, m.Reverb, m.Chorus) };
    }

    public static IEnumerable<(bool Drum, int Bank, int Program, int Key)> UsedNotes(MidiSong midi)
    {
        int[] bank = new int[16], program = new int[16];
        var seen = new HashSet<int>();
        foreach (var e in midi.Events)
        {
            if (e.Kind == 0xC0) program[e.Channel] = e.D1;
            else if (e.Kind == 0xB0 && e.D1 == 0) bank[e.Channel] = e.D2;
            else if (e.IsNoteOn && seen.Add((e.Channel == 9 ? 1 << 21 : 0) | bank[e.Channel] << 14 | program[e.Channel] << 7 | e.D1))
                yield return (e.Channel == 9, bank[e.Channel], program[e.Channel], e.D1);
        }
    }

    /// <summary>A short phrase that suits the instrument.</summary>
    public static Clip Preview(SoundBank bank, bool drum, int number, float cents)
    {
        if (drum) return Clip.FromNotes(bank, AudioEngine.Rate, true, 0, [(0.02, 0.4, number, 105), (0.42, 0.2, number, 70), (0.62, 0.2, number, 80), (0.82, 0.5, number, 118)], 1.9);
        var low = number is >= 32 and < 40 or 43 or 58;
        var root = low ? 36 : number is >= 72 and < 80 ? 72 : 60;
        (double, double, int, int)[] notes = low
            ? [(0.02, 0.35, root, 105), (0.4, 0.2, root + 7, 95), (0.62, 0.2, root + 10, 95), (0.85, 0.7, root + 12, 108)]
            : [(0.02, 0.3, root, 96), (0.32, 0.3, root + 4, 96), (0.62, 0.3, root + 7, 100), (0.95, 1.1, root, 96), (0.95, 1.1, root + 4, 92), (0.95, 1.1, root + 7, 92), (0.95, 1.1, root + 12, 100)];
        return Clip.FromNotes(bank, AudioEngine.Rate, false, number, notes, 2.8, cents);
    }

    public void Dispose() { lock (_gate) { foreach (var f in _open.Values) f.Dispose(); _open.Clear(); } }
}

/// <summary>Names shown in the sound map.</summary>
internal static class SoundNames
{
    public static readonly string[] Programs =
    [
        "Grand Piano", "Bright Piano", "Electric Grand", "Honky-tonk", "E.Piano 1", "E.Piano 2", "Harpsichord", "Clavinet",
        "Celesta", "Glockenspiel", "Music Box", "Vibraphone", "Marimba", "Xylophone", "Tubular Bells", "Dulcimer (ขิม)",
        "Drawbar Organ", "Percussive Organ", "Rock Organ", "Church Organ", "Reed Organ", "Accordion", "Harmonica", "Tango Accordion",
        "Nylon Guitar", "Steel Guitar", "Jazz Guitar", "Clean Guitar", "Muted Guitar", "Overdrive Guitar", "Distortion Guitar", "Guitar Harmonics",
        "Acoustic Bass", "Finger Bass", "Pick Bass", "Fretless Bass", "Slap Bass 1", "Slap Bass 2", "Synth Bass 1", "Synth Bass 2",
        "Violin", "Viola", "Cello", "Contrabass", "Tremolo Strings", "Pizzicato", "Harp", "Timpani",
        "Strings 1", "Strings 2", "Synth Strings 1", "Synth Strings 2", "Choir Aahs", "Voice Oohs", "Synth Voice", "Orchestra Hit",
        "Trumpet", "Trombone", "Tuba", "Muted Trumpet", "French Horn", "Brass Section", "Synth Brass 1", "Synth Brass 2",
        "Soprano Sax", "Alto Sax", "Tenor Sax", "Baritone Sax", "Oboe", "English Horn", "Bassoon", "Clarinet",
        "Piccolo", "Flute", "Recorder (ขลุ่ย)", "Pan Flute", "Blown Bottle", "Shakuhachi", "Whistle", "Ocarina",
        "Lead Square", "Lead Saw", "Lead Calliope", "Lead Chiff", "Lead Charang", "Lead Voice", "Lead Fifths", "Lead Bass",
        "Pad New Age", "Pad Warm", "Pad Polysynth", "Pad Choir", "Pad Bowed", "Pad Metallic", "Pad Halo", "Pad Sweep",
        "FX Rain", "FX Soundtrack", "FX Crystal", "FX Atmosphere", "FX Brightness", "FX Goblins", "FX Echoes", "FX Sci-fi",
        "Sitar (พิณ)", "Banjo", "Shamisen", "Koto", "Kalimba", "Bagpipe (แคน)", "Fiddle (ซอ)", "Shanai (ปี่)",
        "Tinkle Bell", "Agogo", "Steel Drums", "Woodblock", "Taiko (กลองทัด)", "Melodic Tom", "Synth Drum", "Reverse Cymbal",
        "Guitar Fret Noise", "Breath Noise", "Seashore", "Bird Tweet", "Telephone", "Helicopter", "Applause", "Gunshot",
    ];

    public static readonly Dictionary<int, string> Drums = new()
    {
        [27] = "High Q", [28] = "Slap", [29] = "สแครช 1", [30] = "สแครช 2", [31] = "ไม้กลอง", [32] = "Square Click", [33] = "เมโทรนอม", [34] = "กระดิ่งเมโทรนอม",
        [35] = "กระเดื่อง 2", [36] = "กระเดื่อง 1", [37] = "เคาะขอบสแนร์", [38] = "สแนร์ 1", [39] = "ตบมือ", [40] = "สแนร์ 2",
        [41] = "ฟลอร์ทอมต่ำ", [42] = "ไฮแฮตปิด", [43] = "ฟลอร์ทอมสูง", [44] = "ไฮแฮตเหยียบ", [45] = "ทอมต่ำ", [46] = "ไฮแฮตเปิด", [47] = "ทอมกลางต่ำ", [48] = "ทอมกลางสูง",
        [49] = "ฉาบแครช 1", [50] = "ทอมสูง", [51] = "ฉาบไรด์ 1", [52] = "ฉาบไชน่า", [53] = "ไรด์เบล", [54] = "แทมบูรีน", [55] = "ฉาบสแปลช", [56] = "คาวเบล", [57] = "ฉาบแครช 2",
        [58] = "ไวบราสแลป", [59] = "ฉาบไรด์ 2", [60] = "บองโกสูง", [61] = "บองโกต่ำ", [62] = "คองกาสูง (อุด)", [63] = "คองกาสูง (เปิด)", [64] = "คองกาต่ำ",
        [65] = "ทิมบาเลสูง", [66] = "ทิมบาเลต่ำ", [67] = "อะโกโกสูง", [68] = "อะโกโกต่ำ", [69] = "คาบาซา", [70] = "มาราคัส", [71] = "นกหวีดสั้น", [72] = "นกหวีดยาว",
        [73] = "กุยโรสั้น", [74] = "กุยโรยาว", [75] = "เคลฟ (กรับ)", [76] = "วูดบล็อกสูง", [77] = "วูดบล็อกต่ำ", [78] = "กวีกาอุด", [79] = "กวีกาเปิด",
        [80] = "ฉิ่ง (อุด)", [81] = "ฉิ่ง (เปิด)", [82] = "เชกเกอร์", [83] = "กระพรวน", [84] = "กระดิ่งลม", [85] = "กรับพวง", [86] = "กลองใหญ่อุด", [87] = "กลองใหญ่เปิด",
    };
}

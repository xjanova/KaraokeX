using System.Text;

namespace KaraokeX.Core.Formats;

/// <summary>
/// Words stored inside a MIDI file: .kar files (text events; "/" starts a line, "\" a verse) and MIDI files
/// with lyric events (line breaks as carriage returns, or none at all).
/// </summary>
public static class KarText
{
    private const int LongestLine = 42;

    private static readonly Encoding Western = GetWestern();
    private static Encoding GetWestern() { _ = SongData.Thai; return Encoding.GetEncoding(1252); }

    private readonly record struct Syllable(double Start, string Text);

    public static LyricTrack Read(MidiSong midi)
    {
        var events = midi.Texts.Where(t => t.Type is 1 or 5).ToList();
        var coding = Guess(events);
        // "@T" rows: the title first, then the artist
        var titles = events.Where(t => Row(t, 'T')).Select(t => coding.GetString(t.Data.AsSpan(2)).Trim()).Where(t => t.Length > 0).ToList();

        // the words are in the track with the most text; lyric events are preferred over plain text
        var words = events.Where(t => t.Data[0] != '@').GroupBy(t => (t.Track, t.Type))
            .Select(g => (List: g.ToList(), Places: g.Select(t => t.Tick).Where(t => t > 0).Distinct().Count() * (g.Key.Type == 5 ? 1.3 : 1)))
            .Where(g => g.Places >= 12).OrderByDescending(g => g.Places).FirstOrDefault().List;
        var title = titles.ElementAtOrDefault(0) ?? "";
        var artist = titles.ElementAtOrDefault(1) ?? "";
        return LyricTrack.Of(words is null ? [] : Lines(words, coding, midi), title, artist);
    }

    private static bool Row(MidiText t, char kind) => t.Data.Length > 2 && t.Data[0] == '@' && t.Data[1] == kind;

    private static Encoding Guess(List<MidiText> texts)
    {
        int high = 0, letters = 0;
        var valid = true;
        foreach (var t in texts)
        {
            foreach (var b in t.Data) if (b >= 0x80) high++; else if (char.IsAsciiLetter((char)b)) letters++;
            if (valid && !System.Text.Unicode.Utf8.IsValid(t.Data)) valid = false;
        }
        return high == 0 || valid ? Encoding.UTF8 : high > letters ? SongData.Thai : Western;
    }

    private static List<LyricLine> Lines(List<MidiText> words, Encoding coding, MidiSong midi)
    {
        var rows = new List<List<Syllable>> { new() };
        void Break() { if (rows[^1].Count > 0) rows.Add([]); }
        foreach (var w in words)
        {
            var text = coding.GetString(w.Data).Replace('\0', ' ').Replace('\t', ' ');
            var from = 0;
            while (from < text.Length && text[from] is '/' or '\\' or '\r' or '\n') { Break(); from++; }
            var to = text.Length;
            while (to > from && text[to - 1] is '\r' or '\n') to--;
            var pieces = text[from..to].Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
            for (var i = 0; i < pieces.Length; i++)
            {
                if (i > 0) Break();
                rows[^1].Add(new Syllable(midi.TickToTime(w.Tick), pieces[i]));
            }
            if (to < text.Length) Break();
        }

        // a file without line breaks is cut at the pauses
        var cut = new List<List<Syllable>>();
        foreach (var r in rows)
        {
            if (rows.Count > 3 || r.Count < 12) { cut.Add(r); continue; }
            var line = new List<Syllable>();
            foreach (var s in r)
            {
                if (line.Count > 0 && s.Start - line[^1].Start > 1.4 && MayBreak(line[^1].Text, s.Text)) { cut.Add(line); line = []; }
                line.Add(s);
            }
            cut.Add(line);
        }

        var result = new List<LyricLine>();
        var flat = cut.SelectMany(r => Shorten(r)).Where(r => r.Count > 0).ToList();
        for (var i = 0; i < flat.Count; i++) result.Add(Line(flat[i], i + 1 < flat.Count ? flat[i + 1][0].Start : double.MaxValue));
        return result;
    }

    /// <summary>Halves a line that is too long for the screen, at a long pause or a space near its middle.</summary>
    private static IEnumerable<List<Syllable>> Shorten(List<Syllable> r)
    {
        var length = r.Sum(s => s.Text.Length);
        if (length <= LongestLine || r.Count < 4) return [r];
        var best = -1;
        double top = double.NegativeInfinity;
        var before = 0;
        for (var i = 1; i < r.Count; i++)
        {
            before += r[i - 1].Text.Length;
            if (!MayBreak(r[i - 1].Text, r[i].Text)) continue;
            var space = r[i - 1].Text.EndsWith(' ') || r[i].Text.StartsWith(' ');
            var value = Math.Min(2, r[i].Start - r[i - 1].Start) + (space ? 1 : 0) - Math.Abs(before / (double)length - 0.5) * 6;
            if (value > top) { top = value; best = i; }
        }
        return best < 0 ? [r] : Shorten(r[..best]).Concat(Shorten(r[best..]));
    }

    /// <summary>A Thai line cannot start with a mark or a vowel that belongs to the letter before it, nor end with a leading vowel.</summary>
    private static bool MayBreak(string before, string after) =>
        before.Length == 0 || after.Length == 0 || !(after[0] is >= '\u0E30' and <= '\u0E3A' or >= '\u0E45' and <= '\u0E4E') && before[^1] is not (>= '\u0E40' and <= '\u0E44');

    private static LyricLine Line(List<Syllable> r, double next)
    {
        var text = new StringBuilder();
        var times = new List<double>();
        for (var i = 0; i < r.Count; i++)
        {
            var s = r[i];
            var end = Math.Max(s.Start, Math.Min(s.Start + 1.5, i + 1 < r.Count ? r[i + 1].Start : Math.Min(next, s.Start + 0.8)));
            for (var c = 0; c < s.Text.Length; c++) times.Add(s.Start + (end - s.Start) * c / s.Text.Length);
            text.Append(s.Text);
            if (i == r.Count - 1) times.Add(end);
        }
        return new LyricLine(text.ToString(), [.. times]);
    }
}

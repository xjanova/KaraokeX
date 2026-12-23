namespace KaraokeX.Core.Formats;

/// <summary>One lyric line. <see cref="Times"/> has one start time per character plus the end of the line.</summary>
public sealed record LyricLine(string Text, double[] Times)
{
    public double Start => Times[0];
    public double End => Times[^1];
}

/// <summary>
/// Lyrics with a time for every character. The cursor holds one number per character, in units of
/// 1/24 of a quarter note, plus filler numbers at the end of each line. Most songs use one filler,
/// about one in ten uses two, and hand-edited songs drift, so the layout is worked out per song.
/// </summary>
public sealed class LyricTrack
{
    /// <summary>Title, artist, key and an empty line come before the words.</summary>
    private const int HeaderLines = 4;
    private const int MaxDrift = 6;

    public List<LyricLine> Lines { get; } = [];
    /// <summary>0..1: how well line starts fall on pauses. Low means the timing of this file is doubtful.</summary>
    public double Confidence { get; private set; }
    /// <summary>What had to be mended in the timing, for the library check.</summary>
    public string Mended { get; private set; } = "";
    public string HeaderTitle { get; private init; } = "";
    public string HeaderArtist { get; private init; } = "";
    public string HeaderKey { get; private init; } = "";

    /// <summary>Lines whose times are already known.</summary>
    public static LyricTrack Of(IEnumerable<LyricLine> lines, string title, string artist)
    {
        var track = new LyricTrack { HeaderTitle = title, HeaderArtist = artist };
        foreach (var l in lines) Add(track.Lines, l.Text, l.Times);
        track.Confidence = track.Lines.Count > 0 ? 1 : 0;
        LimitLineEnds(track.Lines);
        return track;
    }

    public static LyricTrack Build(string text, ushort[] cursor, MidiSong midi)
    {
        var rows = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var track = new LyricTrack
        {
            HeaderTitle = rows.Length > 0 ? rows[0].Trim() : "",
            HeaderArtist = rows.Length > 1 ? rows[1].Trim() : "",
            HeaderKey = rows.Length > 2 ? rows[2].Trim() : "",
        };
        if (rows.Length <= HeaderLines || cursor.Length == 0) return track;
        var body = rows[HeaderLines..];

        (int Fill, int Blank)[] rules = [(1, 1), (1, 2), (1, 0), (2, 2), (2, 1), (2, 0), (0, 0)];
        int[]? best = null;
        double bestScore = -1;
        foreach (var (fill, blank) in rules)
        {
            var starts = Layout(body, fill, blank);
            var score = Align(body, starts, cursor);
            // the first rule is the normal one: another needs a clear win
            var margin = best is null ? 0 : 0.08;
            if (score > bestScore + margin) { bestScore = score; best = starts; }
        }
        track.Confidence = Math.Clamp(bestScore, 0, 1);

        track.Place(body, best!, cursor, midi, midi.Division / 24.0);
        if (HalfUnits(track.Lines, midi))
        {
            track.Lines.Clear();
            track.Place(body, best!, cursor, midi, midi.Division / 48.0);
            track.Mended = "half units";
        }
        track.Mend(midi.Duration);
        LimitLineEnds(track.Lines);
        return track;
    }

    private void Place(string[] body, int[] starts, ushort[] cursor, MidiSong midi, double unit)
    {
        for (var i = 0; i < body.Length; i++)
        {
            var line = body[i];
            var at = starts[i];
            if (string.IsNullOrWhiteSpace(line) || at < 0 || at >= cursor.Length) continue;
            var ticks = Monotonic(cursor, at, line.Length);
            var times = new double[ticks.Length];
            for (var c = 0; c < ticks.Length; c++) times[c] = midi.TickToTime(ticks[c] * unit);
            Add(Lines, line, times);
        }
    }

    /// <summary>A few songs count twelve steps in a quarter note: their words would run twice as long as the music.</summary>
    private static bool HalfUnits(List<LyricLine> lines, MidiSong midi)
    {
        if (lines.Count < 8) return false;
        // the last lines are often rubbish, so the one nine tenths into the words decides, and three quarters must agree
        var starts = lines.Select(l => l.Start).Order().ToArray();
        double late = starts[(int)(starts.Length * 0.9)], before = starts[starts.Length * 3 / 4];
        if (late < midi.Duration * 1.15 || before < midi.Duration) return false;
        var half = midi.TickToTime(midi.TimeToTick(late) / 2);
        return half > midi.Duration * 0.6 && half < midi.Duration;
    }

    /// <summary>Lines without a usable time get one: words that are roughly in place beat words that never come.</summary>
    private void Mend(double duration)
    {
        if (Lines.Count >= 4 && Lines.Max(l => l.Start) - Lines.Min(l => l.Start) < 5)
        {
            // no timing in the file at all
            Mended = "no times";
            Confidence = 0;
            Spread(0, duration * 0.07, duration * 0.95, 8);
            return;
        }
        var end = duration + 1;
        var lost = Lines.Where(l => l.Start >= end).ToList();
        if (lost.Count > 0)
        {
            Lines.RemoveAll(l => l.Start >= end);
            lost.RemoveAll(l => l.Text.Count(char.IsLetter) < 2);
            if (lost.Count > 0)
            {
                Mended = "words after the end";
                Confidence *= 1 - Math.Min(1, 2.0 * lost.Count / (Lines.Count + lost.Count));
                var from = Lines.Count == 0 ? duration * 0.07 : Lines.Max(l => Math.Min(l.End, l.Start + 0.25 * l.Text.Length));
                var at = Lines.Count;
                Lines.AddRange(lost.Take((int)Math.Max(0, (duration - from) / 0.8)));
                Spread(at, from, duration, 5);
            }
        }
        foreach (var l in Lines)
            for (var c = 1; c < l.Times.Length; c++)
                if (l.Times[c] > end) l.Times[c] = Math.Max(l.Times[c - 1], Math.Min(end, l.Times[c - 1] + 0.25));
    }

    /// <summary>Gives the lines from <paramref name="first"/> on equal shares of the time, none longer than <paramref name="most"/>.</summary>
    private void Spread(int first, double from, double to, double most)
    {
        var n = Lines.Count - first;
        if (n <= 0 || to <= from) return;
        var step = Math.Min(most, (to - from) / n);
        for (var i = 0; i < n; i++)
        {
            var t = Lines[first + i].Times;
            for (var c = 0; c < t.Length; c++) t[c] = from + step * (i + 0.92 * c / Math.Max(1, t.Length - 1));
        }
    }

    private static int[] Layout(string[] body, int fill, int blank)
    {
        var starts = new int[body.Length];
        var at = 0;
        for (var i = 0; i < body.Length; i++)
        {
            starts[i] = at;
            at += body[i].Length == 0 ? blank : body[i].Length + fill;
        }
        return starts;
    }

    /// <summary>
    /// Moves each line start by a few places so that it lands right after a pause in the cursor.
    /// Dynamic programming over (line, drift); a change of drift costs more than one missed pause.
    /// </summary>
    /// <returns>The share of lines that start after a pause.</returns>
    private static double Align(string[] body, int[] starts, ushort[] cursor)
    {
        const int width = MaxDrift * 2 + 1;
        var lines = new List<int>();
        for (var i = 0; i < body.Length; i++) if (body[i].Length > 0) lines.Add(i);
        if (lines.Count < 2) return 0.5;

        var cost = new double[width];
        var from = new sbyte[lines.Count, width];
        for (var d = 0; d < width; d++) cost[d] = -Math.Abs(d - MaxDrift) * 0.4;
        var next = new double[width];
        for (var n = 1; n < lines.Count; n++)
        {
            for (var d = 0; d < width; d++)
            {
                var gain = PauseBefore(cursor, starts[lines[n]] + d - MaxDrift, body[lines[n]].Length);
                double top = double.NegativeInfinity;
                sbyte arg = 0;
                for (var q = 0; q < width; q++)
                {
                    var step = Math.Abs(q - d);
                    var v = cost[q] - (step == 0 ? 0 : 1.2 + 0.35 * step);
                    if (v > top) { top = v; arg = (sbyte)q; }
                }
                next[d] = top + gain;
                from[n, d] = arg;
            }
            (cost, next) = (next, cost);
        }

        var at = 0;
        for (var d = 1; d < width; d++) if (cost[d] > cost[at]) at = d;
        double hits = 0;
        for (var n = lines.Count - 1; n >= 1; n--)
        {
            hits += PauseBefore(cursor, starts[lines[n]] + at - MaxDrift, body[lines[n]].Length);
            starts[lines[n]] += at - MaxDrift;
            at = from[n, at];
        }
        starts[lines[0]] += at - MaxDrift;
        return hits / (lines.Count - 1);
    }

    /// <summary>1 when there is a clear jump in time just before this place, 0 when the values run on evenly.</summary>
    private static double PauseBefore(ushort[] c, int at, int length)
    {
        if (at < 1 || at + 1 >= c.Length) return 0;
        // the filler numbers sit inside the pause, so look at the jump across the last two places
        var jump = c[at] - c[Math.Max(0, at - 2)];
        var span = Math.Min(length, c.Length - at) - 1;
        if (span < 1) return jump >= 8 ? 1 : 0;
        var inside = Math.Max(1.0, (c[at + span] - c[at]) / (double)span);
        var after = c[at + 1] - c[at];
        var clear = Math.Clamp((jump - Math.Max(6, 2 * inside)) / Math.Max(6, 2 * inside), 0, 1);
        // when the jump comes right after this place instead, the line starts one place later
        if (after > jump * 1.5 && after > 12) clear *= 0.5;
        return clear;
    }

    /// <summary>Cursor values for one line, forced to run forward; stray values take their neighbour's place.</summary>
    private static double[] Monotonic(ushort[] c, int at, int length)
    {
        var t = new double[length + 1];
        for (var i = 0; i <= length; i++) t[i] = c[Math.Min(at + i, c.Length - 1)];
        // one wild value in the middle would freeze the wipe: replace it before the running maximum
        for (var i = 1; i < length; i++)
        {
            var low = Math.Min(t[i - 1], t[i + 1]);
            var high = Math.Max(t[i - 1], t[i + 1]);
            if (high - low < 200 && (t[i] < low - 48 || t[i] > high + 48)) t[i] = low;
        }
        for (var i = 1; i <= length; i++) if (t[i] < t[i - 1]) t[i] = t[i - 1];
        if (t[length] - t[length - 1] > 24 * 8) t[length] = t[length - 1] + 24;
        return t;
    }

    private static void Add(List<LyricLine> lines, string text, double[] times)
    {
        int from = 0, to = text.Length;
        while (from < to && text[from] == ' ') from++;
        while (to > from && text[to - 1] == ' ') to--;
        if (from == to) return;
        var t = times[from..(to + 1)];
        lines.Add(new LyricLine(text[from..to], t));
    }

    private static void LimitLineEnds(List<LyricLine> lines)
    {
        lines.Sort((a, b) => a.Start.CompareTo(b.Start));
        for (var i = 0; i + 1 < lines.Count; i++)
        {
            var t = lines[i].Times;
            var limit = lines[i + 1].Start;
            for (var c = t.Length - 1; c > 0 && t[c] > limit; c--) t[c] = Math.Max(limit, t[0]);
        }
    }
}

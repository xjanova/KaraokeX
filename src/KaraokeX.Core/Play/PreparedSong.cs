using KaraokeX.Core.Formats;
using KaraokeX.Core.Library;

namespace KaraokeX.Core.Play;

/// <summary>One note of the tune the singer should follow.</summary>
public readonly record struct MelodyNote(double Start, double End, int Key)
{
    public double Length => End - Start;
}

/// <summary>A song that has been read, checked and made ready to play, show and score.</summary>
public sealed class PreparedSong
{
    public required MidiSong Midi { get; init; }
    public required LyricTrack Lyrics { get; init; }
    public required List<NoteSpan> Notes { get; init; }
    /// <summary>Channel that carries the tune (0-based), or -1.</summary>
    public int MelodyChannel { get; init; } = -1;
    /// <summary>The tune, one note at a time, only where there are words to sing.</summary>
    public List<MelodyNote> Melody { get; init; } = [];
    public IReadOnlyDictionary<string, string> Info { get; init; } = new Dictionary<string, string>();
    public double Duration => Midi.Duration;
    public double FirstVocal { get; init; }
    public double LastVocal { get; init; }
    /// <summary>Share of the sung lines that the tune goes along with, 0..1.</summary>
    public double MelodyCover { get; init; }
    /// <summary>A tune that is only there for a solo or the last chorus would leave most of the singing without marks.</summary>
    public bool CanScorePitch => Melody.Count >= 20 && MelodyCover >= 0.5;

    public static PreparedSong Load(string file) => Prepare(SongData.Load(file));

    public static PreparedSong Prepare(SongData file)
    {
        var midi = MidiSong.Parse(file.Midi);
        if (midi.Duration <= 0) throw new InvalidDataException("The song has no notes.");
        var lyrics = file.Cursor.Length > 0 ? LyricTrack.Build(file.LyricText, file.Cursor, midi) : KarText.Read(midi);
        var notes = midi.Notes();
        var sung = SungSpans(lyrics);
        var channel = FindMelody(notes, lyrics, sung);
        var melody = channel < 0 ? [] : BuildMelody(notes, channel, sung);
        // a tune that starts late must not hide the words before it
        var first = Math.Min(melody.Count > 0 ? melody[0].Start : double.MaxValue, sung.Count > 0 ? sung[0].Start : double.MaxValue);
        if (first == double.MaxValue) first = 0;
        var last = melody.Count == 0 && sung.Count == 0 ? midi.Duration : Math.Max(melody.Count > 0 ? melody[^1].End : 0, sung.Count > 0 ? sung[^1].End : 0);
        return new PreparedSong
        {
            Midi = midi, Lyrics = lyrics, Notes = notes, Info = file.Info,
            MelodyChannel = channel, Melody = melody, MelodyCover = Cover(melody, sung), FirstVocal = first, LastVocal = last,
        };
    }

    // ---------------------------------------------------------------- finding the tune

    /// <summary>Lines that are really sung. Credits and "ดนตรี....." have timing too but nobody sings them.</summary>
    private static List<(double Start, double End)> SungSpans(LyricTrack lyrics)
    {
        var list = new List<(double, double)>();
        foreach (var l in lyrics.Lines)
        {
            if (IsNotSung(l.Text)) continue;
            list.Add((l.Start, Math.Max(l.End, l.Start + 0.2)));
        }
        return list;
    }

    public static bool IsNotSung(string text)
    {
        var letters = 0;
        foreach (var c in text) if (char.IsLetter(c)) letters++;
        if (letters < 2) return true;
        var t = text.Replace(" ", "");
        if (t.Contains("ดนตรี", StringComparison.Ordinal) && letters <= 14) return true;
        return t.Contains("midi", StringComparison.OrdinalIgnoreCase) || t.Contains("karaoke", StringComparison.OrdinalIgnoreCase)
            || t.Contains("คำร้อง", StringComparison.Ordinal) || t.Contains("ทำนอง:", StringComparison.Ordinal) || t.Contains("ทำนอง/", StringComparison.Ordinal);
    }

    private static int FindMelody(List<NoteSpan> notes, LyricTrack lyrics, List<(double Start, double End)> sung)
    {
        // by convention the tune is on channel 9 (index 8)
        var eight = 0;
        foreach (var n in notes) if (n.Channel == 8) eight++;
        if (eight >= 40) return 8;
        if (sung.Count < 4) return eight >= 20 ? 8 : -1;

        var syllables = Syllables(lyrics);
        if (syllables.Count < 30) return eight >= 20 ? 8 : -1;

        // otherwise: the channel whose notes start together with the syllables
        var best = -1;
        double top = 0;
        for (var ch = 0; ch < 16; ch++)
        {
            if (ch == 9) continue;
            var starts = new List<double>();
            double sound = 0, overlap = 0, pitch = 0, end = -1;
            foreach (var n in notes)
            {
                if (n.Channel != ch || !Inside(sung, n.Start, 0.4)) continue;
                starts.Add(n.Start);
                sound += n.End - n.Start;
                if (n.Start < end - 0.05) overlap += Math.Min(end, n.End) - n.Start;
                end = Math.Max(end, n.End);
                pitch += n.Key;
            }
            if (starts.Count < 30) continue;
            pitch /= starts.Count;
            if (pitch is < 45 or > 88) continue;
            var mono = 1 - Math.Clamp(overlap / Math.Max(0.1, sound) * 2.5, 0, 1);
            var hit = Matches(starts, syllables, 0.09);
            var cover = Matches(syllables, starts, 0.12);
            var rate = starts.Count / (double)syllables.Count;
            var density = rate is > 0.45 and < 1.7 ? 1 : 0.6;
            var score = hit * cover * mono * density;
            if (score > top) { top = score; best = ch; }
        }
        return top >= 0.34 ? best : eight >= 20 ? 8 : -1;
    }

    /// <summary>Start times of syllables: places where the lyric cursor waits before it moves on.</summary>
    private static List<double> Syllables(LyricTrack lyrics)
    {
        var list = new List<double>();
        foreach (var l in lyrics.Lines)
        {
            if (IsNotSung(l.Text)) continue;
            var t = l.Times;
            list.Add(t[0]);
            var mean = (t[^1] - t[0]) / Math.Max(1, l.Text.Length);
            for (var i = 1; i < l.Text.Length; i++)
                if (!ThaiText.IsCombining(l.Text[i]) && t[i] - t[i - 1] > Math.Max(0.05, mean * 1.15)) list.Add(t[i]);
        }
        list.Sort();
        return list;
    }

    /// <summary>Share of <paramref name="a"/> that has a partner in <paramref name="b"/> within the window. Both sorted.</summary>
    private static double Matches(List<double> a, List<double> b, double window)
    {
        if (a.Count == 0) return 0;
        int j = 0, hit = 0;
        foreach (var x in a)
        {
            while (j < b.Count && b[j] < x - window) j++;
            if (j < b.Count && b[j] <= x + window) hit++;
        }
        return hit / (double)a.Count;
    }

    private static bool Inside(List<(double Start, double End)> spans, double t, double slack)
    {
        int lo = 0, hi = spans.Count - 1;
        while (lo <= hi)
        {
            var mid = (lo + hi) / 2;
            if (spans[mid].End + slack < t) lo = mid + 1;
            else if (spans[mid].Start - slack > t) hi = mid - 1;
            else return true;
        }
        return false;
    }

    private static List<MelodyNote> BuildMelody(List<NoteSpan> notes, int channel, List<(double Start, double End)> sung)
    {
        var line = new List<MelodyNote>();
        foreach (var n in notes.Where(n => n.Channel == channel).OrderBy(n => n.Start).ThenByDescending(n => n.Key))
        {
            if (sung.Count >= 4 && !Inside(sung, n.Start, 0.7)) continue;
            var note = new MelodyNote(n.Start, Math.Max(n.Start + 0.05, n.End), n.Key);
            if (line.Count > 0)
            {
                var prev = line[^1];
                if (note.Start - prev.Start < 0.03) continue;           // a doubled note: keep the higher one
                if (note.Start < prev.End) line[^1] = prev with { End = note.Start };
            }
            line.Add(note);
        }
        line.RemoveAll(n => n.Length < 0.03);
        return line;
    }

    private static double Cover(List<MelodyNote> melody, List<(double Start, double End)> sung)
    {
        if (melody.Count == 0) return 0;
        if (sung.Count < 4) return 1;
        int at = 0, with = 0;
        foreach (var (start, end) in sung.OrderBy(s => s.Start))
        {
            while (at < melody.Count && melody[at].End < start - 0.3) at++;
            var notes = 0;
            for (var i = at; i < melody.Count && melody[i].Start < end + 0.3 && notes < 2; i++) notes++;
            if (notes >= (end - start < 1 ? 1 : 2)) with++;
        }
        return with / (double)sung.Count;
    }

    // ---------------------------------------------------------------- facts for the song list

    /// <summary>Rates a file so that the best recording of a song is offered first.</summary>
    public SongFacts Facts()
    {
        var channels = new HashSet<int>();
        var drumKeys = new HashSet<int>();
        foreach (var n in Notes) { channels.Add(n.Channel); if (n.Channel == 9) drumKeys.Add(n.Key); }
        var sung = Lyrics.Lines.Count(l => !IsNotSung(l.Text));
        double q = 0;
        q += sung >= 8 ? 20 : sung * 2.5;
        q += 25 * Lyrics.Confidence;
        q += CanScorePitch ? 20 : 0;
        q += Math.Min(15, channels.Count * 1.7);
        q += Math.Min(8, drumKeys.Count);
        q += Duration switch { < 60 => 0, < 120 => 6, < 480 => 12, _ => 4 };
        return new SongFacts
        {
            Checked = 1,
            HasMelody = (byte)(CanScorePitch ? 1 : 0),
            Quality = (byte)Math.Clamp(q, 1, 100),
            Instruments = (byte)channels.Count,
            Seconds = (ushort)Math.Clamp(Duration, 0, ushort.MaxValue),
            Lines = (ushort)Math.Min(ushort.MaxValue, sung),
        };
    }
}

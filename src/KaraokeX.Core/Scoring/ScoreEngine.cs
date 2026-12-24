using KaraokeX.Core.Formats;
using KaraokeX.Core.Play;

namespace KaraokeX.Core.Scoring;

public sealed record ScoreResult
{
    public int Total { get; init; }
    public int Pitch { get; init; }
    public int Timing { get; init; }
    public int Sustain { get; init; }
    public int Vibrato { get; init; }
    public int Stars { get; init; }
    public int BestCombo { get; init; }
    public int NotesHit { get; init; }
    public int NotesTotal { get; init; }
    /// <summary>How much of the song was judged, 0 to 1. What was skipped or cut off is missing.</summary>
    public double Share { get; init; }
    /// <summary>False when the song has no tune to compare with; the score then rests on rhythm and harmony.</summary>
    public bool Exact { get; init; }
    /// <summary>False when the microphone heard nothing.</summary>
    public bool Sang { get; init; }
}

public readonly record struct NoteScore(int Index, float Pitch, float Offset, bool Hit, int Combo);

/// <summary>
/// Compares the voice with the tune, note by note. The octave does not matter, a constant delay of the
/// sound equipment is found and removed, and every part of the score can be explained to the singer.
/// </summary>
public sealed class ScoreEngine
{
    private const double Lead = 0.20, Tail = 0.30;
    private static readonly double[] Shifts = [0, -0.03, 0.03, -0.06, 0.06, -0.09, 0.09, -0.12, 0.12, 0.15, 0.18, 0.21];

    private readonly record struct Frame(double Time, float Pitch);

    private readonly List<MelodyNote> _notes;
    private readonly bool _exact;
    private readonly int[]? _harmony; // per 0.25 s: a 12-bit set of pitch classes
    private readonly List<Frame> _frames = [];
    private int _open;                 // first note that is not judged yet
    private readonly List<double> _offsets = [];
    private double _bias;

    private double _weight, _pitch, _timing, _timingWeight, _sustain, _sustainWeight;
    private int _long, _vibrato, _hit, _combo, _bestCombo;
    private long _voiced;

    /// <summary>What one note added to the sums. Singing a part again replaces its first try.</summary>
    private readonly record struct Share(double Weight, double Pitch, double Timing, double TimingWeight, double Sustain, double SustainWeight, int Long, int Vibrato, int Hit);
    private readonly Dictionary<int, Share> _shares = [];

    private Share Sums() => new(_weight, _pitch, _timing, _timingWeight, _sustain, _sustainWeight, _long, _vibrato, _hit);

    private void Judge(int index, Action<NoteScore>? onNote)
    {
        if (_shares.Remove(index, out var o))
        {
            _weight -= o.Weight; _pitch -= o.Pitch; _timing -= o.Timing; _timingWeight -= o.TimingWeight; _sustain -= o.Sustain; _sustainWeight -= o.SustainWeight;
            _long -= o.Long; _vibrato -= o.Vibrato; _hit -= o.Hit;
        }
        var b = Sums();
        Count(index, onNote);
        var a = Sums();
        _shares[index] = new Share(a.Weight - b.Weight, a.Pitch - b.Pitch, a.Timing - b.Timing, a.TimingWeight - b.TimingWeight, a.Sustain - b.Sustain, a.SustainWeight - b.SustainWeight, a.Long - b.Long, a.Vibrato - b.Vibrato, a.Hit - b.Hit);
    }

    /// <summary>Semitones the user moved the song by.</summary>
    public int KeyShift { get; set; }

    public ScoreEngine(PreparedSong song)
    {
        _exact = song.CanScorePitch;
        if (_exact) _notes = song.Melody;
        else
        {
            // no tune: every lyric line becomes one long "note", judged by harmony and presence
            _notes = [.. song.Lyrics.Lines.Where(l => !PreparedSong.IsNotSung(l.Text) && l.End - l.Start > 0.3)
                .Select(l => new MelodyNote(l.Start, l.End, -1))];
            _harmony = Harmony(song.Notes, song.Duration);
        }
    }

    public bool Exact => _exact;
    public int Combo => _combo;

    private static int[] Harmony(List<NoteSpan> notes, double duration)
    {
        var slots = new int[(int)(duration * 4) + 8];
        foreach (var n in notes)
        {
            if (n.Channel == 9) continue;
            for (var s = (int)(n.Start * 4); s <= (int)(Math.Min(n.End, n.Start + 6) * 4) && s < slots.Length; s++)
                slots[s] |= 1 << n.Key % 12;
        }
        return slots;
    }

    /// <summary>1 = in tune (within 0.4 of a semitone); a whole semitone off keeps only a third.</summary>
    private static double Closeness(double diff)
    {
        diff -= 12 * Math.Round(diff / 12);
        var a = Math.Abs(diff);
        return a <= 0.4 ? 1 : a <= 1 ? 1 - (a - 0.4) * 1.1 : a < 1.7 ? 0.34 * (1.7 - a) / 0.7 : 0;
    }

    /// <summary>Adds what the singer sang at <paramref name="time"/> (song seconds, equipment delay already removed).</summary>
    public void Add(double time, float pitch, Action<NoteScore>? onNote = null)
    {
        _frames.Add(new Frame(time, pitch));
        if (!float.IsNaN(pitch)) _voiced++;
        while (_open < _notes.Count && _notes[_open].End + Tail < time) Judge(_open++, onNote);
        if (_frames.Count > 6000)
        {
            var keepFrom = _open < _notes.Count ? _notes[_open].Start - Lead - 1 : time;
            var n = _frames.FindIndex(f => f.Time >= keepFrom);
            if (n > 0) _frames.RemoveRange(0, n);
        }
    }

    /// <summary>After a jump in the song: what was skipped is not counted.</summary>
    public void Seek(double time)
    {
        _frames.Clear();
        _open = _notes.FindIndex(n => n.Start >= time - 0.05);
        if (_open < 0) _open = _notes.Count;
        _combo = 0;
    }

    private int FrameAt(double time)
    {
        int lo = 0, hi = _frames.Count;
        while (lo < hi)
        {
            var mid = (lo + hi) / 2;
            if (_frames[mid].Time < time) lo = mid + 1; else hi = mid;
        }
        return lo;
    }

    private void Count(int index, Action<NoteScore>? onNote)
    {
        var note = _notes[index];
        var (score, shift, voiced) = _exact ? BestFit(note) : HarmonyFit(note);
        var weight = _exact ? Math.Clamp(note.Length, 0.12, 1.5) : note.Length;
        _weight += weight;
        _pitch += score * weight;

        if (voiced > 0.2)
        {
            if (_exact)
            {
                // the typical offset is the sound equipment, only what differs from it is the singer
                if (score > 0.6)
                {
                    _offsets.Add(shift);
                    if (_offsets.Count >= 8)
                    {
                        var recent = _offsets.TakeLast(60).Order().ToArray();
                        _bias = recent[recent.Length / 2];
                    }
                }
                var late = Math.Abs(shift - _bias);
                _timing += Math.Clamp(1 - (late - 0.045) / 0.2, 0, 1) * Math.Min(1, score / 0.6) * weight;
            }
            else _timing += Math.Clamp(voiced / 0.6, 0, 1) * weight;
        }
        _timingWeight += weight;

        if (_exact && note.Length >= 0.55) Long(note);

        var hit = score >= 0.6;
        if (hit) { _hit++; _combo++; _bestCombo = Math.Max(_bestCombo, _combo); } else _combo = 0;
        onNote?.Invoke(new NoteScore(index, (float)score, (float)(shift - _bias), hit, _combo));
    }

    private (double Score, double Shift, double Voiced) BestFit(in MelodyNote note)
    {
        double best = 0, bestShift = _bias, bestVoiced = 0;
        double target = note.Key + KeyShift;
        // on a long note the first moments are the slide into it
        var skip = note.Length > 0.3 ? 0.06 : 0;
        foreach (var delta in Shifts)
        {
            var shift = _bias + delta;
            var i = FrameAt(note.Start + shift + skip);
            var end = note.End + shift;
            int all = 0, voiced = 0;
            double sum = 0;
            for (; i < _frames.Count && _frames[i].Time < end; i++)
            {
                all++;
                if (float.IsNaN(_frames[i].Pitch)) continue;
                voiced++;
                sum += Closeness(_frames[i].Pitch - target);
            }
            if (all == 0) continue;
            var cover = voiced / (double)all;
            var s = voiced == 0 ? 0 : sum / voiced * Math.Min(1, cover / 0.45);
            // a later shift must be clearly better, otherwise noise decides the timing
            if (s > best + 0.02) { best = s; bestShift = shift; bestVoiced = cover; }
            else if (s > 0 && bestVoiced == 0) bestVoiced = cover;
        }
        return (best, bestShift, bestVoiced);
    }

    private (double Score, double Shift, double Voiced) HarmonyFit(in MelodyNote note)
    {
        int all = 0, voiced = 0;
        double sum = 0;
        for (var i = FrameAt(note.Start); i < _frames.Count && _frames[i].Time < note.End; i++)
        {
            all++;
            var p = _frames[i].Pitch;
            if (float.IsNaN(p)) continue;
            voiced++;
            var slot = _harmony![Math.Clamp((int)(_frames[i].Time * 4), 0, _harmony.Length - 1)];
            var near = 6.0;
            for (var k = 0; k < 12; k++)
            {
                if ((slot >> k & 1) == 0) continue;
                var d = p - (k + KeyShift);
                near = Math.Min(near, Math.Abs(d - 12 * Math.Round(d / 12)));
            }
            sum += slot == 0 ? 0.5 : Math.Clamp(1 - (near - 0.35) / 0.65, 0, 1);
        }
        if (all == 0 || voiced == 0) return (0, 0, 0);
        var cover = voiced / (double)all;
        return (sum / voiced * Math.Min(1, cover / 0.4), 0, cover);
    }

    /// <summary>Long notes: is the tone held to the end, and does it have vibrato?</summary>
    private void Long(in MelodyNote note)
    {
        double target = note.Key + KeyShift;
        int all = 0, held = 0;
        var track = new List<double>();
        for (var i = FrameAt(note.Start + _bias + 0.12); i < _frames.Count && _frames[i].Time < note.End + _bias - 0.06; i++)
        {
            all++;
            var p = _frames[i].Pitch;
            if (float.IsNaN(p)) continue;
            var d = p - target;
            d -= 12 * Math.Round(d / 12);
            if (Math.Abs(d) < 0.8) held++;
            if (Math.Abs(d) < 1.3) track.Add(d);
        }
        if (all == 0) return;
        var w = Math.Min(2, note.Length);
        _sustain += Math.Min(1, held / (all * 0.82)) * w;
        _sustainWeight += w;
        if (note.Length < 0.75) return;
        _long++;
        if (HasVibrato(track)) _vibrato++;
    }

    /// <summary>A regular wave of 3.5 to 8.5 Hz, at least a few cents deep.</summary>
    private static bool HasVibrato(List<double> t)
    {
        if (t.Count < 45) return false;
        const int smooth = 14;
        int crossings = 0, last = 0;
        double power = 0;
        var n = 0;
        for (var i = smooth; i < t.Count - smooth; i++)
        {
            double mean = 0;
            for (var j = -smooth; j <= smooth; j++) mean += t[i + j];
            var v = t[i] - mean / (2 * smooth + 1);
            power += v * v;
            n++;
            var sign = v > 0.03 ? 1 : v < -0.03 ? -1 : 0;
            if (sign != 0 && sign != last) { if (last != 0) crossings++; last = sign; }
        }
        if (n < 20) return false;
        var depth = Math.Sqrt(2 * power / n);
        var hertz = crossings / 2.0 / (n / 100.0);
        return depth is > 0.09 and < 1.4 && hertz is >= 3.2 and <= 9;
    }

    /// <summary>The score so far.</summary>
    public ScoreResult Current() => Build();

    /// <summary>Judges what is left and returns the final score.</summary>
    public ScoreResult Finish(double time)
    {
        while (_open < _notes.Count && _notes[_open].End < time) Judge(_open++, null);
        return Build();
    }

    private ScoreResult Build()
    {
        if (_weight <= 1e-6) return new ScoreResult { Exact = _exact, NotesTotal = _notes.Count };
        var pitch = _pitch / _weight;
        var timing = _timingWeight > 0 ? _timing / _timingWeight : 0;
        var sustain = _sustainWeight > 1e-6 ? _sustain / _sustainWeight : pitch;
        // vibrato is an extra: a clean plain voice still gets a decent mark, but only if it is in tune
        var share = _long > 0 ? _vibrato / (double)_long : 0;
        var vibrato = _long < 3 ? pitch : Math.Min(1, 0.62 + share * 0.95) * Math.Min(1, pitch / 0.75);
        double total;
        if (_exact) total = 0.55 * pitch + 0.20 * timing + 0.15 * sustain + 0.10 * vibrato;
        else
        {
            total = Math.Min(0.92, 0.45 * pitch + 0.55 * timing);
            sustain = timing;
            vibrato = pitch;
        }
        var points = Mark(total);
        return new ScoreResult
        {
            Total = points,
            Pitch = Mark(pitch), Timing = Mark(timing), Sustain = Mark(sustain), Vibrato = Mark(vibrato),
            Stars = points switch { >= 90 => 5, >= 78 => 4, >= 62 => 3, >= 42 => 2, >= 15 => 1, _ => 0 },
            BestCombo = _bestCombo, NotesHit = _hit, NotesTotal = _notes.Count, Share = _shares.Count / (double)_notes.Count,
            Exact = _exact, Sang = _voiced > 50,
        };
    }

    private static int Mark(double v) => (int)Math.Round(100 * Math.Clamp(v, 0, 1));
}

using KaraokeX.Core.Formats;

namespace KaraokeX.Core.Play;

/// <summary>One chord of the accompaniment. Root and Bass are pitch classes (0 = C), Kind points into <see cref="ChordFinder.Kinds"/>,
/// Key is the key around it: 0-11 major, 12-23 minor.</summary>
public readonly record struct Chord(double Start, double End, int Root, int Kind, int Bass, int Key);

/// <summary>Works out the chords from what the instruments play: the files themselves do not name any.</summary>
public static class ChordFinder
{
    public static readonly string[] Kinds = ["", "m", "7", "m7", "maj7", "sus4", "sus2", "dim", "aug", "m7b5"];

    // tones above the root, how much each one counts, and what an unusual kind has to earn before it is believed
    private static readonly (int[] Tone, double[] Weight, double Cost)[] Shape =
    [
        ([0, 4, 7], [1, .95, .6], 0), ([0, 3, 7], [1, .95, .6], 0), ([0, 4, 7, 10], [1, .95, .55, .75], .13), ([0, 3, 7, 10], [1, .95, .55, .7], .14),
        ([0, 4, 7, 11], [1, .95, .55, .7], .16), ([0, 5, 7], [1, .9, .7], .1), ([0, 2, 7], [1, .85, .7], .14), ([0, 3, 6], [1, .9, .9], .08),
        ([0, 4, 8], [1, .9, .9], .12), ([0, 3, 6, 10], [1, .9, .9, .7], .15),
    ];
    private static readonly double[] Major = [6.35, 2.23, 3.48, 2.33, 4.38, 4.09, 2.52, 5.19, 2.39, 3.66, 2.29, 2.88], Minor = [6.33, 2.68, 3.52, 5.38, 2.60, 3.53, 2.54, 4.75, 3.98, 2.69, 3.34, 3.17];
    private static readonly int States = 12 * Shape.Length;

    public static List<Chord> Find(PreparedSong song)
    {
        var beats = song.Midi.Beats();
        var n = beats.Count;
        if (n < 4) return [];
        var time = new double[n + 1];
        for (var i = 0; i < n; i++) time[i] = beats[i].Time;
        time[n] = Math.Max(song.Duration, time[n - 1] + 0.01);

        var tone = new double[n, 12];
        var bass = new double[n, 12];
        var loud = new double[n];
        Gather(song, time, tone, bass, loud);
        var usual = loud.Where(x => x > 0).Order().ToArray();
        if (usual.Length == 0) return [];
        var level = usual[usual.Length / 2] * .35;
        var key = Keys(tone, n);

        // the best way through all beats: staying is free, changing costs least at the start of a bar
        var pace = Math.Clamp(song.Midi.MainBpm() / 110, .8, 1.6);
        var best = new double[States];
        var from = new short[n, States];
        var score = new double[States];
        for (int i = 0, inBar = 0; i < n; i++)
        {
            inBar = beats[i].Bar ? 0 : inBar + 1;
            Rate(tone, bass, i, key[i], score);
            var weight = Math.Min(1, loud[i] / level);
            var top = 0;
            for (var s = 1; s < States; s++) if (best[s] > best[top]) top = s;
            var step = best[top] - (inBar == 0 ? .12 : inBar % 2 == 0 ? .24 : .46) * pace;
            var next = new double[States];
            for (var s = 0; s < States; s++)
            {
                var stay = i == 0 || best[s] >= step;
                from[i, s] = (short)(stay ? s : top);
                next[s] = (i == 0 ? 0 : stay ? best[s] : step) + score[s] * weight;
            }
            best = next;
        }
        var path = new int[n];
        for (var s = 1; s < States; s++) if (best[s] > best[path[n - 1]]) path[n - 1] = s;
        for (var i = n - 1; i > 0; i--) path[i - 1] = from[i, path[i]];

        var list = new List<Chord>();
        for (var i = 0; i < n;)
        {
            var end = i + 1;
            while (end < n && path[end] == path[i]) end++;
            var (root, kind) = (path[i] % 12, path[i] / 12);
            list.Add(new Chord(time[i], time[end], root, kind, LowestTone(bass, i, end, root, kind), key[i]));
            i = end;
        }
        return list;
    }

    /// <summary>How strongly each of the twelve tones sounds in each beat, and what the bass does.</summary>
    private static void Gather(PreparedSong song, double[] time, double[,] tone, double[,] bass, double[] loud)
    {
        var n = loud.Length;
        var weight = new double[16];
        var low = new bool[16];
        for (var ch = 0; ch < 16; ch++)
        {
            if (ch == 9) continue;
            double sound = 0, union = 0, end = -1, pitch = 0;
            int count = 0, basses = 0;
            foreach (var x in song.Notes)
            {
                if (x.Channel != ch) continue;
                count++;
                pitch += x.Key;
                if (x.Program is >= 32 and < 40) basses++;
                sound += x.End - x.Start;
                union += Math.Max(0, x.End - Math.Max(end, x.Start));
                end = Math.Max(end, x.End);
            }
            if (count == 0) continue;
            low[ch] = basses * 2 > count || (pitch / count < 46 && sound < union * 1.25);
            // instruments that play several tones at once carry the harmony, single lines mostly decorate it
            weight[ch] = ch == song.MelodyChannel ? .15 : low[ch] ? .8 : sound > union * 1.45 ? 1 : .4;
        }
        var anyBass = low.Any(x => x);
        var lowest = new int[n];
        Array.Fill(lowest, 999);
        var first = 0;
        foreach (var x in song.Notes.OrderBy(x => x.Start))
        {
            if (x.Channel == 9 || x.Program >= 112 || weight[x.Channel] == 0) continue;
            while (first + 1 < n && time[first + 1] <= x.Start) first++;
            var fades = x.Program is < 16 or (>= 24 and < 32) or (>= 104 and < 109);
            for (var i = first; i < n && time[i] < x.End; i++)
            {
                double a = Math.Max(time[i], x.Start), b = Math.Min(time[i + 1], x.End), beat = time[i + 1] - time[i];
                if (b <= a) continue;
                var w = Math.Min(1, (b - a) / beat) * (.4 + .6 * x.Velocity / 127) * weight[x.Channel];
                if (fades) w *= Math.Exp(-(a - x.Start) / 1.2);
                tone[i, x.Key % 12] += w;
                loud[i] += w;
                if (low[x.Channel]) bass[i, x.Key % 12] += w * (a - time[i] < beat * .35 ? 1.5 : 1);
                else if (!anyBass && x.Key < lowest[i]) { lowest[i] = x.Key; }
            }
        }
        if (!anyBass) for (var i = 0; i < n; i++) if (lowest[i] < 60) bass[i, lowest[i] % 12] = .6;
    }

    /// <summary>The key around each beat, so that a song that moves up a step near the end is followed.</summary>
    private static int[] Keys(double[,] tone, int n)
    {
        var sum = new double[n + 1, 12];
        for (var i = 0; i < n; i++) for (var p = 0; p < 12; p++) sum[i + 1, p] = sum[i, p] + tone[i, p];
        int Best(int a, int b, int now)
        {
            var best = 0;
            var top = double.MinValue;
            for (var k = 0; k < 24; k++)
            {
                double xy = 0, xx = 0, mean = 0;
                for (var p = 0; p < 12; p++) mean += (sum[b, p] - sum[a, p]) / 12;
                for (var p = 0; p < 12; p++)
                {
                    var x = sum[b, p] - sum[a, p] - mean;
                    xy += x * ((k < 12 ? Major : Minor)[(p - k % 12 + 12) % 12] - (k < 12 ? 3.48 : 3.71));
                    xx += x * x;
                }
                var c = xx > 0 ? xy / Math.Sqrt(xx) : 0;
                if (k == now) c *= 1.06; // do not jump between related keys
                if (c > top) { top = c; best = k; }
            }
            return best;
        }
        var keys = new int[n];
        var whole = Best(0, n, -1);
        for (int i = 0, k = whole; i < n; i++) { if (i % 4 == 0) k = Best(Math.Max(0, i - 32), Math.Min(n, i + 32), k); keys[i] = k; }
        return keys;
    }

    private static void Rate(double[,] tone, double[,] bass, int beat, int key, double[] score)
    {
        double all = 1e-9, deep = 1e-9;
        for (var p = 0; p < 12; p++) { all += tone[beat, p]; deep += bass[beat, p]; }
        for (var root = 0; root < 12; root++)
            for (var kind = 0; kind < Shape.Length; kind++)
            {
                var (tones, weights, cost) = Shape[kind];
                double inside = 0, good = 0, under = 0, share = 0;
                for (var i = 0; i < tones.Length; i++)
                {
                    var p = (root + tones[i]) % 12;
                    double e = tone[beat, p] / all, b = bass[beat, p] / deep;
                    inside += e;
                    good += e * weights[i];
                    under += b;
                    share += b * (i == 0 ? 1 : tones[i] == 7 ? .3 : .22);
                }
                score[kind * 12 + root] = good - (1 - inside) - cost + (deep > 1e-6 ? .4 * share - .15 * (1 - under) : 0) + (InKey(root, kind, key) ? .05 : 0);
            }
    }

    private static bool InKey(int root, int kind, int key)
    {
        var step = (root - key % 12 + 12) % 12;
        var minor = kind is 1 or 3;
        var major = kind is 0 or 2 or 4 or 5 or 6;
        return key < 12
            ? (major && step is 0 or 5 or 7 && major) || (minor && step is 2 or 4 or 9 && minor) || (kind is 7 or 9 && step == 11)
            : (minor && step is 0 or 5 or 7 && minor) || (major && step is 3 or 7 or 8 or 10 && major) || (kind is 7 or 9 && step == 2);
    }

    /// <summary>The bass when it clearly rests on another tone of the chord (C/E), otherwise the root.</summary>
    private static int LowestTone(double[,] bass, int a, int b, int root, int kind)
    {
        var sum = new double[12];
        double all = 0;
        for (var i = a; i < b; i++) for (var p = 0; p < 12; p++) { sum[p] += bass[i, p]; all += bass[i, p]; }
        var top = Array.IndexOf(sum, sum.Max());
        return top != root && all > 0 && sum[top] > all * .62 && sum[root] < all * .2 && Shape[kind].Tone.Any(t => (root + t) % 12 == top) ? top : root;
    }

    public static string Name(Chord c, bool flats = false)
    {
        string[] names = flats ? ["C", "Db", "D", "Eb", "E", "F", "Gb", "G", "Ab", "A", "Bb", "B"] : ["C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B"];
        return names[c.Root] + Kinds[c.Kind] + (c.Bass != c.Root ? "/" + names[c.Bass] : "");
    }
}

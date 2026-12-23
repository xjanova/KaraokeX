using KaraokeX.Core.Play;

namespace KaraokeX.App;

/// <summary>For tests: a computed voice that sings the tune of a song, well or badly.</summary>
internal static class TestSinger
{
    public static float[] Make(PreparedSong song, string kind, int rate)
    {
        var x = new float[(int)((song.Duration + 1) * rate)];
        var random = new Random(7);
        double phase = 0, key = 0;
        foreach (var n in song.Melody)
        {
            if (kind == "average" && random.NextDouble() < 0.12) continue;
            var off = kind switch { "good" => (random.NextDouble() - 0.5) * 0.5, "average" => (random.NextDouble() - 0.5) * 2.2, _ => 0 };
            int from = (int)(n.Start * rate), to = Math.Min(x.Length, (int)(n.End * rate));
            if (key == 0) key = n.Key;
            for (var i = Math.Max(0, from); i < to; i++)
            {
                var t = (i - from) / (double)rate;
                key += (n.Key + off - 12 - key) * 0.0009;
                var vibrato = kind != "exact" && t > 0.35 ? 0.35 * Math.Sin(2 * Math.PI * 5.6 * t) : 0;
                phase += 2 * Math.PI * 440 * Math.Pow(2, (key + vibrato - 69) / 12) / rate;
                var env = Math.Min(1, t / 0.03) * Math.Min(1, (to - i) / (0.03 * rate));
                double v = 0;
                for (var h = 1; h <= 6; h++) v += Math.Sin(phase * h) / h;
                x[i] = (float)(v * 0.16 * env);
            }
        }
        return x;
    }
}

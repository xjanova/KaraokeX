using KaraokeX.Core.Synth;

namespace KaraokeX.Core.Play;

/// <summary>Plays two short parts of a song silently to find out how loud it is.</summary>
public static class Loudness
{
    /// <summary>The level every song is brought to.</summary>
    public const double TargetDb = -19.5;

    /// <returns>The gain that brings the song to the common level, between -7 and +18 dB: our own font is soft, so that no short peak is cut.</returns>
    public static float GainFor(PreparedSong song, SoundBank bank, int rate = 48000, CancellationToken stop = default)
    {
        var from = song.FirstVocal;
        var length = Math.Max(1, song.LastVocal - from);
        double[] places = song.Duration < 25 ? [0] : [from + length * 0.22, from + length * 0.62];
        var levels = new double[places.Length];
        Parallel.For(0, places.Length, i => levels[i] = Power(song, bank, rate, places[i], stop));
        var power = levels.Max();
        if (power <= 1e-8 || stop.IsCancellationRequested) return 1;
        return SynthMathGain(Math.Clamp(TargetDb - 10 * Math.Log10(power), -7, 18));
    }

    private static float SynthMathGain(double db) => (float)Math.Pow(10, db / 20);

    private static double Power(PreparedSong song, SoundBank bank, int rate, double at, CancellationToken stop)
    {
        using var synth = new Synthesizer(rate, bank) { GuideChannel = song.MelodyChannel, GuideVolume = 0 };
        var seq = new Sequencer(synth);
        seq.Load(song.Midi);
        seq.Seek(Math.Max(0, at));
        float[] l = new float[Synthesizer.BlockSize], r = new float[Synthesizer.BlockSize];
        var skip = rate / Synthesizer.BlockSize;          // the first second: notes held from before are missing
        var blocks = skip * 6;
        // the ear hears little below 100 Hz: a simple high-pass keeps a loud bass from turning the song down
        var coef = 1 - Math.Exp(-2 * Math.PI * 110 / rate);
        double lowL = 0, lowR = 0, sum = 0;
        long n = 0;
        for (var b = 0; b < blocks && !seq.Finished && !stop.IsCancellationRequested; b++)
        {
            seq.Render(l, r);
            for (var i = 0; i < l.Length; i++)
            {
                lowL += (l[i] - lowL) * coef; lowR += (r[i] - lowR) * coef;
                if (b < skip) continue;
                double a = l[i] - lowL, c = r[i] - lowR;
                sum += a * a + c * c;
                n += 2;
            }
        }
        return n == 0 ? 0 : sum / n;
    }
}

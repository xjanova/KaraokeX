using KaraokeX.Core.Synth;

namespace KaraokeX.Core.Play;

/// <summary>A short stereo sound held in memory.</summary>
public sealed record Clip(float[] Left, float[] Right)
{
    public int Length => Left.Length;

    /// <summary>Reads a WAV file and converts it to the wanted sample rate.</summary>
    public static Clip FromWav(string path, int rate)
    {
        var (l, r, from) = WavReader.Read(path);
        return new Clip(Resample(l, from, rate), Resample(r, from, rate));
    }

    public static float[] Resample(float[] x, int from, int to)
    {
        if (from == to || x.Length < 2) return x;
        var step = from / (double)to;
        if (step > 1)
        {
            // a soft low-pass first, so that high tones do not fold back
            var lp = Dsp.Biquad.Flat;
            lp.LowPass(to * 0.45, 0.7071, from);
            var y = new float[x.Length];
            for (var i = 0; i < x.Length; i++) y[i] = lp.Next(x[i]);
            x = y;
        }
        var result = new float[Math.Max(1, (int)(x.Length / step))];
        for (var i = 0; i < result.Length; i++)
        {
            var p = i * step;
            var k = (int)p;
            var f = (float)(p - k);
            float a = x[Math.Max(0, k - 1)], b = x[Math.Min(k, x.Length - 1)], c = x[Math.Min(k + 1, x.Length - 1)], d = x[Math.Min(k + 2, x.Length - 1)];
            var c1 = 0.5f * (c - a);
            var c2 = a - 2.5f * b + 2 * c - 0.5f * d;
            var c3 = 0.5f * (d - a) + 1.5f * (b - c);
            result[i] = ((c3 * f + c2) * f + c1) * f + b;
        }
        return result;
    }

    /// <summary>Plays a few notes with the current sounds into a clip, for trying out an instrument.</summary>
    public static Clip FromNotes(SoundBank bank, int rate, bool drum, int program, IReadOnlyList<(double At, double Length, int Key, int Velocity)> notes, double seconds, float cents = 0)
    {
        using var synth = new Synthesizer(rate, bank) { MasterCents = cents };
        var ch = drum ? 9 : 0;
        synth.Send((byte)(0xC0 | ch), (byte)Math.Clamp(program, 0, 127), 0);
        const int block = Synthesizer.BlockSize;
        var blocks = (int)(seconds * rate / block);
        float[] l = new float[blocks * block], r = new float[blocks * block];
        for (var b = 0; b < blocks; b++)
        {
            double t = b * block / (double)rate, next = t + block / (double)rate;
            foreach (var n in notes)
            {
                if (n.At + n.Length >= t && n.At + n.Length < next) synth.Send((byte)(0x80 | ch), (byte)n.Key, 0);
                if (n.At >= t && n.At < next) synth.Send((byte)(0x90 | ch), (byte)n.Key, (byte)n.Velocity);
            }
            synth.Render(l.AsSpan(b * block, block), r.AsSpan(b * block, block));
        }
        for (var i = 0; i < l.Length; i++)
        {
            var fade = Math.Min(1f, (l.Length - i) / (rate * 0.15f));
            l[i] *= 2.4f * fade; r[i] *= 2.4f * fade;
        }
        return new Clip(l, r);
    }
}

/// <summary>Sound effects made by calculation: the program needs no extra sound files for them.</summary>
public static class SfxLab
{
    public static readonly string[] Names = ["coin", "gift", "flower", "heart", "crown", "rocket", "elephant", "firework", "boat", "applause", "cheer", "drumroll", "fanfare", "tick", "pop"];

    private sealed class Pen(int rate, double seconds)
    {
        public readonly int Rate = rate;
        public readonly float[] L = new float[(int)(rate * seconds)], R = new float[(int)(rate * seconds)];
        private uint _seed = 1234567;

        public float Noise() { _seed = _seed * 1664525 + 1013904223; return _seed / (float)uint.MaxValue * 2 - 1; }

        public void Put(int i, double v, double pan = 0)
        {
            if ((uint)i >= (uint)L.Length) return;
            L[i] += (float)(v * Math.Min(1, 1 - pan));
            R[i] += (float)(v * Math.Min(1, 1 + pan));
        }

        /// <summary>A struck bell: a few partials that die away one after the other.</summary>
        public void Bell(double at, double hz, double gain, double length, double pan = 0)
        {
            ReadOnlySpan<double> ratio = [1, 2.01, 2.98, 4.17, 5.43], level = [1, 0.55, 0.32, 0.2, 0.12];
            int from = (int)(at * Rate), n = (int)(length * Rate);
            for (var i = 0; i < n; i++)
            {
                var t = i / (double)Rate;
                double v = 0;
                for (var p = 0; p < ratio.Length; p++) if (hz * ratio[p] < Rate * 0.45) v += level[p] * Math.Sin(2 * Math.PI * hz * ratio[p] * t) * Math.Exp(-t * (3 + p * 2.2) / length * 1.6);
                Put(from + i, v * gain * Math.Min(1, t * 900) * Math.Min(1, (n - i) / (0.03 * Rate)), pan);
            }
        }

        /// <summary>A brassy tone.</summary>
        public void Horn(double at, double hz, double gain, double length, double pan = 0, double vibrato = 0, Func<double, double>? bend = null)
        {
            int from = (int)(at * Rate), n = (int)(length * Rate);
            double phase = 0;
            for (var i = 0; i < n; i++)
            {
                var t = i / (double)Rate;
                var f = hz * (bend?.Invoke(t / length) ?? 1) * (1 + vibrato * Math.Sin(2 * Math.PI * 5.5 * t));
                phase += 2 * Math.PI * f / Rate;
                var env = Math.Min(1, t / 0.03) * Math.Min(1, (length - t) / 0.08);
                var bright = 0.45 + 0.55 * env;
                double v = 0, a = 1;
                for (var h = 1; h <= 9; h++) { v += a * Math.Sin(phase * h); a *= 0.72 * bright; }
                Put(from + i, v * 0.4 * gain * env, pan);
            }
        }

        /// <summary>Noise through a moving band-pass.</summary>
        public void Wind(double at, double length, double gain, Func<double, double> hertz, double q, Func<double, double> shape, double panFrom = 0, double panTo = 0)
        {
            int from = (int)(at * Rate), n = (int)(length * Rate);
            double low = 0, band = 0;
            for (var i = 0; i < n; i++)
            {
                var u = i / (double)n;
                var f = 2 * Math.Sin(Math.PI * Math.Min(hertz(u), Rate * 0.16) / Rate);
                low += f * band;
                band += f * (Noise() - low - q * band);
                Put(from + i, band * gain * shape(u), panFrom + (panTo - panFrom) * u);
            }
        }

        public void Boom(double at, double gain, double pan = 0)
        {
            int from = (int)(at * Rate), n = (int)(1.1 * Rate);
            double phase = 0, low = 0;
            for (var i = 0; i < n; i++)
            {
                var t = i / (double)Rate;
                phase += 2 * Math.PI * (38 + 70 * Math.Exp(-t * 16)) / Rate;
                low += (Noise() - low) * (0.02 + 0.25 * Math.Exp(-t * 9));
                Put(from + i, (Math.Sin(phase) * Math.Exp(-t * 4.5) + low * 1.4 * Math.Exp(-t * 6)) * gain * Math.Min(1, t * 500), pan);
            }
        }

        /// <summary>Many separate claps, each with its own place and colour.</summary>
        public void Claps(double at, double length, double perSecond, double gain, Func<double, double> crowd)
        {
            var count = (int)(length * perSecond);
            for (var c = 0; c < count; c++)
            {
                var when = (Noise() * 0.5 + 0.5) * length;
                var share = crowd(when / length);
                if (Noise() * 0.5 + 0.5 > share) continue;
                double hz = 900 + 1300 * (Noise() * 0.5 + 0.5), pan = Noise() * 0.8, low = 0, band = 0, g = gain * (0.35 + 0.65 * Math.Abs(Noise()));
                int from = (int)((at + when) * Rate), n = (int)(0.035 * Rate);
                var f = 2 * Math.Sin(Math.PI * hz / Rate);
                for (var i = 0; i < n; i++)
                {
                    low += f * band;
                    band += f * (Noise() - low - 0.7 * band);
                    Put(from + i, band * g * Math.Exp(-i / (0.006 * Rate)), pan);
                }
            }
        }

        public Clip Done(double peak = 0.6)
        {
            var top = 1e-6f;
            for (var i = 0; i < L.Length; i++) top = Math.Max(top, Math.Max(Math.Abs(L[i]), Math.Abs(R[i])));
            var g = (float)(peak / top);
            var fade = Math.Min(L.Length, Rate / 50);
            for (var i = 0; i < L.Length; i++)
            {
                var e = g * Math.Min(1f, (L.Length - i) / (float)fade);
                L[i] *= e; R[i] *= e;
            }
            return new Clip(L, R);
        }
    }

    public static Clip Make(string name, int rate)
    {
        static double Hz(int key) => 440 * Math.Pow(2, (key - 69) / 12.0);
        switch (name)
        {
            case "coin": { var p = new Pen(rate, 0.7); p.Bell(0, Hz(95), 0.7, 0.25); p.Bell(0.07, Hz(100), 1, 0.6); return p.Done(0.4); }
            case "gift": { var p = new Pen(rate, 1.6); int[] k = [79, 83, 86, 91, 95]; for (var i = 0; i < k.Length; i++) p.Bell(i * 0.075, Hz(k[i]), 0.8, 1.1, (i - 2) * 0.25); return p.Done(0.45); }
            case "flower": { var p = new Pen(rate, 1.4); int[] k = [76, 81, 85, 88]; for (var i = 0; i < k.Length; i++) p.Bell(i * 0.09, Hz(k[i]), 0.7, 1.0, (i % 2 == 0 ? -0.4 : 0.4)); p.Wind(0, 0.6, 0.25, u => 3000 + 3000 * u, 0.6, u => Math.Sin(Math.PI * u)); return p.Done(0.42); }
            case "heart": { var p = new Pen(rate, 0.9); p.Bell(0, Hz(88), 0.8, 0.5, -0.2); p.Bell(0.12, Hz(93), 1, 0.7, 0.2); return p.Done(0.4); }
            case "crown": { var p = new Pen(rate, 2.4); foreach (var (at, key) in ((double, int)[])[(0, 67), (0.13, 72), (0.26, 76), (0.4, 79)]) p.Horn(at, Hz(key), 0.5, at > 0.35 ? 1.3 : 0.3); for (var i = 0; i < 9; i++) p.Bell(0.45 + i * 0.07, Hz(84 + i * 2), 0.35, 0.9, i % 2 == 0 ? -0.6 : 0.6); return p.Done(0.5); }
            case "rocket": { var p = new Pen(rate, 3.0); p.Wind(0, 1.5, 1.0, u => 260 + 3400 * u * u, 0.35, u => Math.Min(1, u * 6) * (1 - 0.4 * u), -0.5, 0.5); p.Boom(1.5, 1.6); p.Claps(1.55, 1.2, 160, 0.6, u => 1 - u); return p.Done(0.7); }
            case "elephant": { var p = new Pen(rate, 2.0); p.Horn(0.05, 330, 1, 1.3, 0, 0.02, u => 0.72 + 0.75 * Math.Sin(Math.PI * Math.Min(1, u * 1.15)) + 0.05 * Math.Sin(60 * u)); p.Wind(0.05, 1.3, 0.8, _ => 1500, 0.4, u => Math.Sin(Math.PI * u)); p.Boom(1.35, 0.9); return p.Done(0.55); }
            case "firework": { var p = new Pen(rate, 3.4); foreach (var (at, pan) in ((double, double)[])[(0, -0.5), (0.45, 0.4), (0.95, 0)]) { p.Horn(at, 900, 0.12, 0.5, pan, 0, u => 1 + 1.4 * u); p.Boom(at + 0.55, 1.1, pan); p.Claps(at + 0.62, 1.1, 260, 0.5, u => (1 - u) * (1 - u)); } return p.Done(0.7); }
            case "boat": { var p = new Pen(rate, 3.0); p.Wind(0, 2.8, 0.8, u => 500 + 500 * Math.Sin(u * 9), 0.9, u => Math.Sin(Math.PI * u) * (0.6 + 0.4 * Math.Sin(u * 22))); int[] k = [67, 71, 74, 79, 83, 86, 91]; for (var i = 0; i < k.Length; i++) p.Bell(0.2 + i * 0.16, Hz(k[i]), 0.6, 1.4, -0.6 + i * 0.2); return p.Done(0.5); }
            case "applause": { var p = new Pen(rate, 4.5); p.Claps(0, 4.4, 420, 0.7, u => Math.Min(1, u * 8) * (u > 0.55 ? 1 - (u - 0.55) / 0.45 : 1)); return p.Done(0.5); }
            case "cheer":
            {
                var p = new Pen(rate, 4.0);
                p.Claps(0, 3.9, 420, 0.6, u => Math.Min(1, u * 8) * (u > 0.5 ? 1 - (u - 0.5) / 0.5 : 1));
                foreach (var (hz, pan) in ((double, double)[])[(700, -0.6), (980, 0.5), (1250, -0.1), (860, 0.2)])
                    p.Wind(0.05, 3.0, 0.5, u => hz * (0.8 + 0.5 * Math.Sin(Math.PI * Math.Min(1, u * 1.4))), 0.16, u => Math.Sin(Math.PI * Math.Pow(u, 0.6)), pan, pan);
                return p.Done(0.55);
            }
            case "drumroll":
            {
                var p = new Pen(rate, 2.3);
                for (double t = 0; t < 1.9; t += 0.042) p.Claps(t, 0.012, 260, 0.25 + 0.75 * t / 1.9, _ => 1);
                p.Boom(1.95, 1.3);
                return p.Done(0.55);
            }
            case "fanfare":
            {
                var p = new Pen(rate, 3.0);
                foreach (var (at, len, key) in ((double, double, int)[])[(0, 0.16, 67), (0.18, 0.16, 67), (0.36, 0.16, 67), (0.54, 0.5, 72), (1.08, 0.24, 69), (1.34, 1.4, 74)])
                    foreach (var (up, pan) in ((int, double)[])[(0, 0), (4, -0.4), (7, 0.4)]) p.Horn(at, Hz(key + up), 0.4, len, pan, len > 1 ? 0.006 : 0);
                p.Claps(1.4, 1.5, 300, 0.25, u => 1 - u);
                return p.Done(0.55);
            }
            case "tick": { var p = new Pen(rate, 0.09); p.Bell(0, 1900, 1, 0.08); return p.Done(0.3); }
            default: { var p = new Pen(rate, 0.16); p.Horn(0, 420, 1, 0.12, 0, 0, u => 1 + u); return p.Done(0.3); }
        }
    }
}

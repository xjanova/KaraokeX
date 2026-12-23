namespace KaraokeX.Core.Dsp;

/// <summary>One second-order filter section (RBJ cookbook), with separate state per channel.</summary>
public struct Biquad
{
    private float _b0, _b1, _b2, _a1, _a2;
    private float _l1, _l2, _r1, _r2;

    public static Biquad Flat => new() { _b0 = 1 };

    private void Set(double b0, double b1, double b2, double a0, double a1, double a2)
    {
        _b0 = (float)(b0 / a0); _b1 = (float)(b1 / a0); _b2 = (float)(b2 / a0);
        _a1 = (float)(a1 / a0); _a2 = (float)(a2 / a0);
    }

    private static (double Cos, double Alpha) Prepare(double hz, double q, double rate)
    {
        var w = 2 * Math.PI * Math.Clamp(hz, 5, rate * 0.49) / rate;
        return (Math.Cos(w), Math.Sin(w) / (2 * q));
    }

    public void LowPass(double hz, double q, double rate)
    {
        var (c, a) = Prepare(hz, q, rate);
        Set((1 - c) / 2, 1 - c, (1 - c) / 2, 1 + a, -2 * c, 1 - a);
    }

    public void HighPass(double hz, double q, double rate)
    {
        var (c, a) = Prepare(hz, q, rate);
        Set((1 + c) / 2, -(1 + c), (1 + c) / 2, 1 + a, -2 * c, 1 - a);
    }

    public void Peak(double hz, double q, double db, double rate)
    {
        var (c, al) = Prepare(hz, q, rate);
        var a = Math.Pow(10, db / 40);
        Set(1 + al * a, -2 * c, 1 - al * a, 1 + al / a, -2 * c, 1 - al / a);
    }

    public void LowShelf(double hz, double db, double rate)
    {
        var (c, al) = Prepare(hz, 0.7071, rate);
        var a = Math.Pow(10, db / 40);
        var s = 2 * Math.Sqrt(a) * al;
        Set(a * (a + 1 - (a - 1) * c + s), 2 * a * (a - 1 - (a + 1) * c), a * (a + 1 - (a - 1) * c - s),
            a + 1 + (a - 1) * c + s, -2 * (a - 1 + (a + 1) * c), a + 1 + (a - 1) * c - s);
    }

    public void HighShelf(double hz, double db, double rate)
    {
        var (c, al) = Prepare(hz, 0.7071, rate);
        var a = Math.Pow(10, db / 40);
        var s = 2 * Math.Sqrt(a) * al;
        Set(a * (a + 1 + (a - 1) * c + s), -2 * a * (a - 1 + (a + 1) * c), a * (a + 1 + (a - 1) * c - s),
            a + 1 - (a - 1) * c + s, 2 * (a - 1 - (a + 1) * c), a + 1 - (a - 1) * c - s);
    }

    public float Next(float x)
    {
        var y = _b0 * x + _l1;
        _l1 = _b1 * x - _a1 * y + _l2;
        _l2 = _b2 * x - _a2 * y;
        return y;
    }

    public void Stereo(Span<float> left, Span<float> right)
    {
        float b0 = _b0, b1 = _b1, b2 = _b2, a1 = _a1, a2 = _a2;
        float l1 = _l1, l2 = _l2, r1 = _r1, r2 = _r2;
        for (var i = 0; i < left.Length; i++)
        {
            float x = left[i], y = b0 * x + l1;
            l1 = b1 * x - a1 * y + l2; l2 = b2 * x - a2 * y; left[i] = y;
            x = right[i]; y = b0 * x + r1;
            r1 = b1 * x - a1 * y + r2; r2 = b2 * x - a2 * y; right[i] = y;
        }
        _l1 = Clean(l1); _l2 = Clean(l2); _r1 = Clean(r1); _r2 = Clean(r2);
    }

    /// <summary>Very small numbers slow the processor down, and one bad number would never leave the filter.</summary>
    private static float Clean(float v) => float.IsFinite(v) && MathF.Abs(v) > 1e-15f ? v : 0;

    public void Reset() => _l1 = _l2 = _r1 = _r2 = 0;
}

/// <summary>Ten-band equalizer for the music.</summary>
public sealed class Equalizer
{
    public static readonly int[] Bands = [31, 62, 125, 250, 500, 1000, 2000, 4000, 8000, 16000];
    private readonly Biquad[] _f = new Biquad[Bands.Length];
    private readonly float[] _db = new float[Bands.Length];
    private float[]? _pending;
    private bool _active;
    private readonly int _rate;

    public Equalizer(int rate)
    {
        _rate = rate;
        for (var i = 0; i < _f.Length; i++) _f[i] = Biquad.Flat;
    }

    /// <summary>Safe to call from any thread; the audio thread picks the new values up at its next block.</summary>
    public void Set(ReadOnlySpan<float> decibels)
    {
        var v = new float[Bands.Length];
        for (var i = 0; i < v.Length && i < decibels.Length; i++) v[i] = Math.Clamp(decibels[i], -15, 15);
        Volatile.Write(ref _pending, v);
    }

    public void Process(Span<float> left, Span<float> right)
    {
        if (Interlocked.Exchange(ref _pending, null) is { } next)
        {
            _active = false;
            for (var i = 0; i < next.Length; i++)
            {
                _db[i] = next[i];
                if (i == 0) _f[i].LowShelf(45, next[i], _rate);
                else if (i == next.Length - 1) _f[i].HighShelf(12000, next[i], _rate);
                else _f[i].Peak(Bands[i], 1.1, next[i], _rate);
                if (MathF.Abs(next[i]) > 0.05f) _active = true;
            }
        }
        if (!_active) return;
        for (var i = 0; i < _f.Length; i++)
            if (MathF.Abs(_db[i]) > 0.05f) _f[i].Stereo(left, right);
    }
}

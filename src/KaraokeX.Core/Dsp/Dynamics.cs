namespace KaraokeX.Core.Dsp;

/// <summary>Keeps the output below full scale. Looks a little ahead, so peaks are turned down instead of cut off.</summary>
public sealed class Limiter
{
    private readonly float[] _l, _r;
    private readonly int _look;
    private readonly float _attack, _release;
    private int _at;
    private float _gain = 1, _peak;
    private int _hold;

    public float Ceiling = 0.97f;
    /// <summary>1 = untouched. For the level display.</summary>
    public float Reduction => _gain;

    public Limiter(int rate, float lookMs = 1.5f)
    {
        _look = Math.Max(8, (int)(rate * lookMs / 1000));
        _l = new float[_look];
        _r = new float[_look];
        _attack = 1 - MathF.Exp(-4f / _look);
        _release = 1 - MathF.Exp(-1f / (rate * 0.12f));
    }

    public int Latency => _look;

    public void Process(Span<float> left, Span<float> right)
    {
        for (var i = 0; i < left.Length; i++)
        {
            float inL = left[i], inR = right[i];
            if (!float.IsFinite(inL)) inL = 0;
            if (!float.IsFinite(inR)) inR = 0;
            var p = MathF.Max(MathF.Abs(inL), MathF.Abs(inR));
            if (p >= _peak) { _peak = p; _hold = _look; }
            else if (_hold > 0) _hold--;
            else _peak += (p - _peak) * 0.002f;

            var want = _peak > Ceiling ? Ceiling / _peak : 1;
            _gain += (want - _gain) * (want < _gain ? _attack : _release);

            float l = _l[_at], r = _r[_at];
            _l[_at] = inL; _r[_at] = inR;
            _at = (_at + 1) % _look;
            left[i] = Soft(l * _gain);
            right[i] = Soft(r * _gain);
        }
    }

    /// <summary>The last guard: anything the gain missed is rounded off, never wrapped.</summary>
    private static float Soft(float x)
    {
        const float knee = 0.94f;
        var a = MathF.Abs(x);
        if (a <= knee) return x;
        return MathF.CopySign(knee + (1 - knee) * MathF.Tanh((a - knee) / (1 - knee)), x);
    }
}

/// <summary>Evens out a voice: quiet words come up, shouts come down.</summary>
public sealed class Compressor(int rate)
{
    private float _env;
    public volatile float Amount = 0.5f; // 0 = off, 1 = strong

    public void Process(Span<float> x)
    {
        var amount = Math.Clamp(Amount, 0, 1);
        if (amount < 0.01f) return;
        var threshold = -14 - 14 * amount;
        var ratio = 1 + 4 * amount;
        var makeup = MathF.Pow(10, -threshold * (1 - 1 / ratio) * 0.42f / 20);
        var atk = 1 - MathF.Exp(-1f / (rate * 0.004f));
        var rel = 1 - MathF.Exp(-1f / (rate * 0.13f));
        for (var i = 0; i < x.Length; i++)
        {
            var a = MathF.Abs(x[i]);
            _env += (a - _env) * (a > _env ? atk : rel);
            var db = 20 * MathF.Log10(_env + 1e-6f);
            var g = db > threshold ? MathF.Pow(10, (threshold - db) * (1 - 1 / ratio) / 20) : 1;
            x[i] *= g * makeup;
        }
        if (!float.IsFinite(_env)) _env = 0;
    }
}

/// <summary>Closes the microphone when nobody sings, so room noise and the speakers stay out of the echo.</summary>
public sealed class NoiseGate(int rate)
{
    private float _env, _gain;
    private int _hold;
    public volatile float ThresholdDb = -48;
    public bool Open => _gain > 0.5f;

    public void Process(Span<float> x)
    {
        var open = MathF.Pow(10, ThresholdDb / 20);
        var close = open * 0.6f;
        var follow = 1 - MathF.Exp(-1f / (rate * 0.003f));
        var fall = 1 - MathF.Exp(-1f / (rate * 0.03f));
        var up = 1 - MathF.Exp(-1f / (rate * 0.002f));
        var down = 1 - MathF.Exp(-1f / (rate * 0.08f));
        for (var i = 0; i < x.Length; i++)
        {
            var a = MathF.Abs(x[i]);
            _env += (a - _env) * (a > _env ? follow : fall);
            if (_env > open) _hold = rate / 5;
            else if (_hold > 0 && _env < close) _hold--;
            var target = _hold > 0 ? 1f : 0f;
            _gain += (target - _gain) * (target > _gain ? up : down);
            x[i] *= _gain;
        }
        if (!float.IsFinite(_env)) _env = 0;
    }
}

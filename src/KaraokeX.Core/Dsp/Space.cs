namespace KaraokeX.Core.Dsp;

/// <summary>A delay line with a power-of-two ring.</summary>
internal sealed class DelayLine
{
    private readonly float[] _d;
    private readonly int _mask;
    private int _w;

    public DelayLine(int longest)
    {
        var n = 1;
        while (n < longest + 4) n <<= 1;
        _d = new float[n];
        _mask = n - 1;
    }

    public void Write(float v) { _d[_w] = v; _w = (_w + 1) & _mask; }
    public float Read(int delay) => _d[(_w - delay) & _mask];

    public float Read(float delay)
    {
        var i = (int)delay;
        var f = delay - i;
        float a = _d[(_w - i) & _mask], b = _d[(_w - i - 1) & _mask];
        return a + (b - a) * f;
    }

    public void Clear() => Array.Clear(_d);
}

/// <summary>
/// Reverb: four diffusers into eight cross-fed delay lines. Four of the lines move slightly, which
/// removes the metallic ring that simple comb reverbs have on voices.
/// </summary>
public sealed class Reverb
{
    private static readonly int[] LineLengths = [1447, 1733, 2053, 2399, 2777, 3169, 3559, 3911];
    private static readonly int[] DiffuserLengths = [229, 173, 611, 447];

    private readonly int _rate;
    private readonly DelayLine[] _lines = new DelayLine[8];
    private readonly DelayLine[] _diff = new DelayLine[4];
    private readonly DelayLine _pre;
    private readonly float[] _len = new float[8], _gain = new float[8], _damp = new float[8];
    private readonly int[] _diffLen = new int[4];
    private float _dampAmount, _lfo, _lowState, _lowCoef;
    private int _preLen;
    private Settings? _pending;

    public sealed record Settings(float Seconds, float Size, float Damping, float PreDelayMs, float LowCutHz);

    public static readonly Settings Hall = new(2.2f, 1.0f, 0.45f, 18, 160);
    public static readonly Settings Room = new(0.9f, 0.55f, 0.55f, 6, 140);
    public static readonly Settings Plate = new(1.6f, 0.7f, 0.25f, 4, 220);

    public Reverb(int rate, Settings settings)
    {
        _rate = rate;
        var r = rate / 48000f;
        for (var i = 0; i < 8; i++) _lines[i] = new DelayLine((int)(LineLengths[i] * r * 1.6f) + 64);
        for (var i = 0; i < 4; i++)
        {
            _diffLen[i] = Math.Max(8, (int)(DiffuserLengths[i] * r));
            _diff[i] = new DelayLine(_diffLen[i] + 8);
        }
        _pre = new DelayLine(rate / 5);
        Apply(settings);
    }

    public void Set(Settings s) => Volatile.Write(ref _pending, s);

    private void Apply(Settings s)
    {
        var r = _rate / 48000f * Math.Clamp(s.Size, 0.3f, 1.5f);
        for (var i = 0; i < 8; i++)
        {
            _len[i] = LineLengths[i] * r;
            _gain[i] = MathF.Pow(10, -3 * _len[i] / (_rate * Math.Clamp(s.Seconds, 0.1f, 12f)));
        }
        _dampAmount = Math.Clamp(s.Damping, 0, 0.95f);
        _preLen = Math.Clamp((int)(s.PreDelayMs * _rate / 1000), 1, _rate / 5 - 8);
        _lowCoef = 1 - MathF.Exp(-2 * MathF.PI * s.LowCutHz / _rate);
    }

    /// <summary>Adds the reverb of a mono signal to a stereo pair.</summary>
    public void Process(ReadOnlySpan<float> input, Span<float> left, Span<float> right, float level)
    {
        if (Interlocked.Exchange(ref _pending, null) is { } s) Apply(s);
        Span<float> v = stackalloc float[8];
        var step = 2 * MathF.PI * 0.31f / _rate;
        for (var n = 0; n < input.Length; n++)
        {
            var x = input[n];
            _lowState += (x - _lowState) * _lowCoef;
            x -= _lowState;
            _pre.Write(x);
            x = _pre.Read(_preLen);
            for (var i = 0; i < 4; i++)
            {
                var d = _diff[i].Read(_diffLen[i]);
                var g = i < 2 ? 0.72f : 0.6f;
                var u = x - g * d;
                _diff[i].Write(u);
                x = d + g * u;
            }

            _lfo += step;
            if (_lfo > 2 * MathF.PI) _lfo -= 2 * MathF.PI;
            var wob = MathF.Sin(_lfo) * 7f;
            for (var i = 0; i < 8; i++)
            {
                var o = i < 4 ? _lines[i].Read(_len[i] + 8 + (i % 2 == 0 ? wob : -wob)) : _lines[i].Read((int)_len[i]);
                _damp[i] += (o - _damp[i]) * (1 - _dampAmount);
                v[i] = _damp[i] * _gain[i];
            }

            var l = v[0] - v[2] + v[4] - v[6];
            var rr = v[1] - v[3] + v[5] - v[7];

            // Hadamard mix: every line feeds every other one, with no gain
            for (var h = 1; h < 8; h <<= 1)
                for (var i = 0; i < 8; i += h * 2)
                    for (var j = i; j < i + h; j++) { var a = v[j]; var b = v[j + h]; v[j] = a + b; v[j + h] = a - b; }
            const float norm = 0.35355339f;
            for (var i = 0; i < 8; i++) _lines[i].Write(v[i] * norm + x * (i % 2 == 0 ? 0.5f : -0.5f) + 1e-20f);

            left[n] += l * level;
            right[n] += rr * level;
        }
        for (var i = 0; i < 8; i++) if (!float.IsFinite(_damp[i])) { Clear(); break; }
    }

    public void Clear()
    {
        foreach (var l in _lines) l.Clear();
        foreach (var d in _diff) d.Clear();
        _pre.Clear();
        Array.Clear(_damp);
        _lowState = 0;
    }
}

/// <summary>Three slowly moving copies spread across the stereo field.</summary>
public sealed class Chorus(int rate)
{
    private readonly DelayLine _line = new(rate / 20);
    private float _phase;

    public void Process(ReadOnlySpan<float> input, Span<float> left, Span<float> right, float level)
    {
        var step = 2 * MathF.PI * 0.55f / rate;
        float baseMs = 11f * rate / 1000, depth = 2.6f * rate / 1000;
        for (var n = 0; n < input.Length; n++)
        {
            _line.Write(input[n]);
            _phase += step;
            if (_phase > 2 * MathF.PI) _phase -= 2 * MathF.PI;
            var a = _line.Read(baseMs + depth * MathF.Sin(_phase));
            var b = _line.Read(baseMs * 1.35f + depth * MathF.Sin(_phase + 2.1f));
            var c = _line.Read(baseMs * 1.7f + depth * MathF.Sin(_phase + 4.2f));
            left[n] += (a + 0.6f * c) * level;
            right[n] += (b + 0.6f * c) * level;
        }
    }

    public void Clear() => _line.Clear();
}

/// <summary>
/// Karaoke echo: repeats that get darker each time and can bounce between left and right.
/// Changing the time glides like a tape machine instead of clicking.
/// </summary>
public sealed class Echo
{
    private readonly int _rate;
    private readonly DelayLine _l, _r;
    private float _time, _lpL, _lpR, _hpL, _hpR;

    public volatile float TimeMs = 260, Feedback = 0.38f, Tone = 0.55f, Bounce = 0.35f;

    public Echo(int rate)
    {
        _rate = rate;
        _l = new DelayLine(rate * 2);
        _r = new DelayLine(rate * 2);
        _time = TimeMs * rate / 1000;
    }

    public void Process(ReadOnlySpan<float> input, Span<float> left, Span<float> right, float level)
    {
        var target = Math.Clamp(TimeMs, 40, 1500) * _rate / 1000;
        var fb = Math.Clamp(Feedback, 0, 0.88f);
        var lp = 1 - MathF.Exp(-2 * MathF.PI * (1200 + 7800 * Math.Clamp(Tone, 0, 1)) / _rate);
        var hp = 1 - MathF.Exp(-2 * MathF.PI * 140f / _rate);
        var bounce = Math.Clamp(Bounce, 0, 1);
        for (var n = 0; n < input.Length; n++)
        {
            _time += (target - _time) * 0.00025f;
            float a = _l.Read(_time), b = _r.Read(_time);
            _lpL += (a - _lpL) * lp; _lpR += (b - _lpR) * lp;
            _hpL += (_lpL - _hpL) * hp; _hpR += (_lpR - _hpR) * hp;
            float fl = _lpL - _hpL, fr = _lpR - _hpR;
            var x = input[n];
            _l.Write(x + (fl + (fr - fl) * bounce) * fb + 1e-20f);
            _r.Write(x * (1 - bounce) + (fr + (fl - fr) * bounce) * fb + 1e-20f);
            left[n] += fl * level;
            right[n] += fr * level;
        }
        if (!float.IsFinite(_lpL) || !float.IsFinite(_lpR)) Clear();
    }

    public void Clear() { _l.Clear(); _r.Clear(); _lpL = _lpR = _hpL = _hpR = 0; }
}

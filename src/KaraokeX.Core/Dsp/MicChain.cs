namespace KaraokeX.Core.Dsp;

/// <summary>Everything the singer can set for the microphone. Plain numbers, so it can be saved as JSON.</summary>
public sealed record MicSettings
{
    public float Volume { get; init; } = 0.8f;
    public float GateDb { get; init; } = -48;
    public float LowDb { get; init; }
    public float MidDb { get; init; } = 1;
    public float HighDb { get; init; } = 2;
    public float Compress { get; init; } = 0.45f;
    public float EchoLevel { get; init; } = 0.32f;
    public float EchoTimeMs { get; init; } = 260;
    public float EchoFeedback { get; init; } = 0.38f;
    public float EchoTone { get; init; } = 0.55f;
    public float EchoBounce { get; init; } = 0.35f;
    public float ReverbLevel { get; init; } = 0.28f;
    public float ReverbSeconds { get; init; } = 1.8f;
    public float ReverbSize { get; init; } = 0.8f;
    /// <summary>A second, slightly detuned voice.</summary>
    public float Double { get; init; }
    /// <summary>For loudspeakers: moves the range where feedback starts by a few hertz, so it cannot build up into a howl.</summary>
    public bool AntiHowl { get; init; }
    /// <summary>Telephone / old radio sound.</summary>
    public bool Radio { get; init; }

    public static readonly (string Id, string Name, MicSettings Value)[] Presets =
    [
        ("karaoke", "คาราโอเกะ", new MicSettings()),
        ("fair", "งานวัด", new MicSettings { EchoLevel = 0.55f, EchoTimeMs = 380, EchoFeedback = 0.52f, EchoTone = 0.35f, EchoBounce = 0.6f, ReverbLevel = 0.18f, MidDb = 3 }),
        ("hall", "ฮอลล์ใหญ่", new MicSettings { EchoLevel = 0.16f, EchoTimeMs = 320, EchoFeedback = 0.3f, ReverbLevel = 0.55f, ReverbSeconds = 3.2f, ReverbSize = 1.2f }),
        ("studio", "ห้องอัด", new MicSettings { EchoLevel = 0.1f, EchoTimeMs = 120, EchoFeedback = 0.15f, ReverbLevel = 0.2f, ReverbSeconds = 1.1f, ReverbSize = 0.5f, Compress = 0.6f, HighDb = 3 }),
        ("bath", "ห้องน้ำ", new MicSettings { EchoLevel = 0.2f, EchoTimeMs = 70, EchoFeedback = 0.45f, ReverbLevel = 0.6f, ReverbSeconds = 1.3f, ReverbSize = 0.35f }),
        ("duo", "เสียงคู่", new MicSettings { Double = 0.6f, EchoLevel = 0.25f, ReverbLevel = 0.3f }),
        ("radio", "วิทยุเก่า", new MicSettings { Radio = true, EchoLevel = 0.12f, EchoTimeMs = 180, ReverbLevel = 0.08f, Compress = 0.8f }),
        ("dry", "ไม่ใส่เอฟเฟกต์", new MicSettings { EchoLevel = 0, ReverbLevel = 0, Compress = 0.2f, MidDb = 0, HighDb = 0 }),
    ];
}

/// <summary>
/// Moves the upper part of the voice up by a few hertz, which breaks a feedback loop. The part below
/// 420 Hz stays where it is: there a few hertz would be heard as singing sharp.
/// </summary>
internal sealed class FrequencyShifter
{
    private Biquad _split1 = Biquad.Flat, _split2 = Biquad.Flat;
    private int _splitRate;

    // two chains of all-pass filters whose outputs stay 90 degrees apart (coefficients by Olli Niemitalo)
    private static readonly float[] A = [0.4794008656f, 0.8762184935f, 0.9765975895f, 0.9974992559f];
    private static readonly float[] B = [0.1617584983f, 0.7330289323f, 0.9453497003f, 0.9905991566f];
    private readonly float[] _xa = new float[8], _ya = new float[8], _xb = new float[8], _yb = new float[8];
    private float _last;
    private double _phase;

    private static float Chain(float x, float[] coef, float[] xs, float[] ys)
    {
        for (var i = 0; i < 4; i++)
        {
            var y = coef[i] * (x + ys[i * 2 + 1]) - xs[i * 2 + 1];
            xs[i * 2 + 1] = xs[i * 2]; xs[i * 2] = x;
            ys[i * 2 + 1] = ys[i * 2]; ys[i * 2] = y;
            x = y;
        }
        return x;
    }

    public void Process(Span<float> s, float hertz, int rate)
    {
        if (_splitRate != rate)
        {
            _split1.LowPass(420, 0.7071, rate);
            _split2.LowPass(420, 0.7071, rate);
            _splitRate = rate;
        }
        var step = 2 * Math.PI * hertz / rate;
        for (var n = 0; n < s.Length; n++)
        {
            var low = _split2.Next(_split1.Next(s[n]));
            var x = s[n] - low + 1e-20f;
            var re = _last;
            _last = Chain(x, A, _xa, _ya);
            var im = Chain(x, B, _xb, _yb);
            _phase += step;
            if (_phase > 2 * Math.PI) _phase -= 2 * Math.PI;
            var (sin, cos) = Math.SinCos(_phase);
            s[n] = low + re * (float)cos + im * (float)sin;
        }
    }
}

/// <summary>From the raw microphone to the finished voice.</summary>
public sealed class MicChain
{
    private readonly int _rate;
    private Biquad _hp = Biquad.Flat, _low = Biquad.Flat, _mid = Biquad.Flat, _high = Biquad.Flat, _radioHp = Biquad.Flat, _radioLp = Biquad.Flat;
    private readonly NoiseGate _gate;
    private readonly Compressor _comp;
    private readonly Echo _echo;
    private readonly Reverb _reverb;
    private readonly FrequencyShifter _shift = new();
    private readonly DelayLine _double;
    private float _doublePhase, _volume;
    private MicSettings _set = new();
    private MicSettings? _pending;
    private readonly float[] _buf = new float[4096], _send = new float[4096];

    public bool GateOpen => _gate.Open;

    public MicChain(int rate)
    {
        _rate = rate;
        _gate = new NoiseGate(rate);
        _comp = new Compressor(rate);
        _echo = new Echo(rate);
        _reverb = new Reverb(rate, Reverb.Plate);
        _double = new DelayLine(rate / 12);
        _hp.HighPass(85, 0.7071, rate);
        _radioHp.HighPass(420, 0.9, rate);
        _radioLp.LowPass(2900, 0.9, rate);
        Apply(_set);
    }

    public void Set(MicSettings s) => Volatile.Write(ref _pending, s);

    private void Apply(MicSettings s)
    {
        _set = s;
        _low.LowShelf(220, Math.Clamp(s.LowDb, -15, 15), _rate);
        _mid.Peak(2400, 0.8, Math.Clamp(s.MidDb, -15, 15), _rate);
        _high.HighShelf(7000, Math.Clamp(s.HighDb, -15, 15), _rate);
        _gate.ThresholdDb = Math.Clamp(s.GateDb, -80, -20);
        _comp.Amount = s.Compress;
        _echo.TimeMs = s.EchoTimeMs;
        _echo.Feedback = s.EchoFeedback;
        _echo.Tone = s.EchoTone;
        _echo.Bounce = s.EchoBounce;
        _reverb.Set(new Reverb.Settings(Math.Clamp(s.ReverbSeconds, 0.2f, 8), Math.Clamp(s.ReverbSize, 0.3f, 1.5f), 0.4f, 12, 200));
    }

    /// <summary>Adds the finished voice to the output.</summary>
    public void Process(ReadOnlySpan<float> mic, Span<float> left, Span<float> right)
    {
        if (Interlocked.Exchange(ref _pending, null) is { } next) Apply(next);
        var s = _set;
        while (mic.Length > 0)
        {
            var n = Math.Min(mic.Length, _buf.Length);
            var x = _buf.AsSpan(0, n);
            for (var i = 0; i < n; i++) x[i] = _hp.Next(float.IsFinite(mic[i]) ? mic[i] : 0);
            _gate.Process(x);
            if (s.AntiHowl) _shift.Process(x, 4.2f, _rate);
            for (var i = 0; i < n; i++) x[i] = _high.Next(_mid.Next(_low.Next(x[i])));
            if (s.Radio) for (var i = 0; i < n; i++) x[i] = MathF.Tanh(_radioLp.Next(_radioHp.Next(x[i])) * 3.2f) * 0.6f;
            _comp.Process(x);

            var step = 2 * MathF.PI * 0.7f / _rate;
            var target = Math.Clamp(s.Volume, 0, 2);
            var send = _send.AsSpan(0, n);
            for (var i = 0; i < n; i++)
            {
                _volume += (target - _volume) * 0.0015f;
                var v = x[i] * _volume;
                _double.Write(v);
                float l = v, r = v;
                if (s.Double > 0.01f)
                {
                    _doublePhase += step;
                    if (_doublePhase > 2 * MathF.PI) _doublePhase -= 2 * MathF.PI;
                    var ms = _rate / 1000f;
                    l += _double.Read((19 + 3.2f * MathF.Sin(_doublePhase)) * ms) * s.Double;
                    r += _double.Read((27 + 3.6f * MathF.Sin(_doublePhase + 1.9f)) * ms) * s.Double;
                }
                left[i] += l;
                right[i] += r;
                send[i] = v;
            }
            if (s.EchoLevel > 0.001f) _echo.Process(send, left[..n], right[..n], s.EchoLevel);
            if (s.ReverbLevel > 0.001f) _reverb.Process(send, left[..n], right[..n], s.ReverbLevel);
            mic = mic[n..]; left = left[n..]; right = right[n..];
        }
    }

    public void Clear() { _echo.Clear(); _reverb.Clear(); }
}

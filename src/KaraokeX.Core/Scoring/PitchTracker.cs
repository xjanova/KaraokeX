using System.Numerics;
using System.Runtime.InteropServices;
using KaraokeX.Core.Dsp;

namespace KaraokeX.Core.Scoring;

/// <summary>One look at the voice, every 10 ms. <see cref="Pitch"/> is a MIDI note number with decimals, NaN when nobody sings.</summary>
/// <param name="Position">Input sample at the middle of the piece that was measured.</param>
public readonly record struct VoiceFrame(long Position, float Pitch, float Clarity, float LevelDb);

/// <summary>Finds the sung pitch with the YIN method on a 16 kHz copy of the microphone signal.</summary>
public sealed class PitchTracker
{
    private const int Window = 512, MaxLag = 232, MinLag = 14, Frame = Window + MaxLag;

    private readonly int _step;
    private readonly double _rate;
    private readonly int _hop;
    private Biquad _lp1 = Biquad.Flat, _lp2 = Biquad.Flat, _hp = Biquad.Flat;
    private readonly float[] _ring = new float[Frame];
    private readonly float[] _x = new float[Frame];
    private readonly float[] _d = new float[MaxLag + 1];
    private int _at, _phase, _sinceHop;
    private long _input;

    /// <summary>Below this level a frame counts as silence.</summary>
    public float FloorDb { get; set; } = -52;

    public PitchTracker(int sampleRate)
    {
        _step = Math.Max(1, (int)Math.Round(sampleRate / 16000.0));
        _rate = sampleRate / (double)_step;
        _hop = (int)Math.Round(_rate / 100);
        _lp1.LowPass(3800, 0.54, sampleRate);
        _lp2.LowPass(3800, 1.31, sampleRate);
        _hp.HighPass(70, 0.7071, sampleRate);
    }

    public void Process(ReadOnlySpan<float> mic, Action<VoiceFrame> onFrame)
    {
        foreach (var s in mic)
        {
            var v = _lp2.Next(_lp1.Next(_hp.Next(s)));
            _input++;
            if (++_phase < _step) continue;
            _phase = 0;
            _ring[_at] = v;
            _at = (_at + 1) % Frame;
            if (++_sinceHop < _hop) continue;
            _sinceHop = 0;
            onFrame(Measure());
        }
    }

    private VoiceFrame Measure()
    {
        _ring.AsSpan(_at).CopyTo(_x);
        _ring.AsSpan(0, _at).CopyTo(_x.AsSpan(Frame - _at));
        var middle = _input - Frame / 2 * _step;

        var energy = Dot(_x, 0, 0) / Window;
        var db = 10 * MathF.Log10(energy + 1e-12f);
        if (db < FloorDb) return new VoiceFrame(middle, float.NaN, 0, db);

        float sum = 0;
        _d[0] = 1;
        // d(lag) = E(0) + E(lag) - 2 r(lag), normalised by its running mean
        var e0 = Dot(_x, 0, 0);
        var eLag = e0;
        for (var lag = 1; lag <= MaxLag; lag++)
        {
            float add = _x[Window + lag - 1], sub = _x[lag - 1];
            eLag += add * add - sub * sub;
            var diff = MathF.Max(0, e0 + eLag - 2 * Dot(_x, 0, lag));
            sum += diff;
            _d[lag] = sum > 0 ? diff * lag / sum : 1;
        }

        var best = -1;
        for (var lag = MinLag; lag < MaxLag; lag++)
        {
            if (_d[lag] >= 0.17f) continue;
            while (lag + 1 < MaxLag && _d[lag + 1] < _d[lag]) lag++;
            best = lag;
            break;
        }
        if (best < 0)
        {
            var low = float.MaxValue;
            for (var lag = MinLag; lag < MaxLag; lag++) if (_d[lag] < low) { low = _d[lag]; best = lag; }
            if (low > 0.32f) return new VoiceFrame(middle, float.NaN, 1 - low, db);
        }

        float a = _d[best - 1], b = _d[best], c = _d[best + 1];
        var bend = a - 2 * b + c;
        var shift = MathF.Abs(bend) > 1e-9f ? Math.Clamp(0.5f * (a - c) / bend, -0.5f, 0.5f) : 0;
        var hz = _rate / (best + shift);
        return new VoiceFrame(middle, (float)(69 + 12 * Math.Log2(hz / 440)), 1 - b, db);
    }

    private static float Dot(float[] x, int a, int b)
    {
        var u = MemoryMarshal.Cast<float, Vector<float>>(x.AsSpan(a, Window));
        var v = MemoryMarshal.Cast<float, Vector<float>>(x.AsSpan(b, Window));
        var s = Vector<float>.Zero;
        for (var i = 0; i < u.Length; i++) s += u[i] * v[i];
        return Vector.Sum(s);
    }
}

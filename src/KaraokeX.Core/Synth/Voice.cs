using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace KaraokeX.Core.Synth;

/// <summary>A six-stage SoundFont envelope, advanced once per block.</summary>
internal struct Envelope
{
    public enum Stage : byte { Delay, Attack, Hold, Decay, Sustain, Release, Done }

    public Stage At;
    /// <summary>0..1. For the volume envelope 1..0 stands for 0..-96 dB, except during attack where it is plain amplitude.</summary>
    public float Value;
    private float _left, _attack, _decay, _sustain, _release;
    private float _hold;

    /// <summary>Times in blocks. Decay and release are the full 1-to-0 travel, as the format defines them.</summary>
    public void Start(float delay, float attack, float hold, float decay, float sustain, float release)
    {
        _left = delay;
        _attack = attack < 0.5f ? 1f : 1f / attack;
        _hold = hold;
        _decay = decay < 0.5f ? 1f : 1f / decay;
        _sustain = Math.Clamp(sustain, 0, 1);
        _release = 1f / Math.Max(1f, release);
        Value = 0;
        At = Stage.Delay;
        if (delay < 0.5f) At = Stage.Attack;
    }

    public void SetRelease(float blocks) => _release = 1f / Math.Max(1f, blocks);

    public void Release() { if (At < Stage.Release) At = Stage.Release; }

    public void Step()
    {
        switch (At)
        {
            case Stage.Delay:
                if (--_left <= 0) At = Stage.Attack;
                break;
            case Stage.Attack:
                Value += _attack;
                if (Value < 1) break;
                Value = 1;
                _left = _hold;
                At = _hold >= 0.5f ? Stage.Hold : Stage.Decay;
                break;
            case Stage.Hold:
                if (--_left <= 0) At = Stage.Decay;
                break;
            case Stage.Decay:
                Value -= _decay;
                if (Value > _sustain) break;
                Value = _sustain;
                At = Stage.Sustain;
                break;
            case Stage.Release:
                Value -= _release;
                if (Value > 0) break;
                Value = 0;
                At = Stage.Done;
                break;
        }
    }
}

/// <summary>A triangle LFO with a start delay.</summary>
internal struct Lfo
{
    private float _delay, _phase, _step;
    public float Value;

    public void Start(float delayBlocks, float hertz, float blockSeconds)
    {
        _delay = delayBlocks;
        _phase = 0;
        _step = hertz * blockSeconds;
        Value = 0;
    }

    public void Step()
    {
        if (_delay > 0) { _delay--; return; }
        _phase += _step;
        if (_phase >= 1) _phase -= MathF.Floor(_phase);
        Value = _phase < 0.25f ? _phase * 4 : _phase < 0.75f ? 2 - _phase * 4 : _phase * 4 - 4;
    }
}

/// <summary>One sounding sample.</summary>
internal sealed unsafe class Voice
{
    public bool Active;
    public bool Held;           // key is down
    public bool Pedal;          // key is up but the pedal holds the note
    public int Channel, Key, Velocity;
    public int SoundKey;        // after transpose and drum mapping
    public uint NoteId;
    public int Exclusive;
    public float Loudness;      // for choosing which voice to give up

    private SoundFont _font = null!;
    private SfRegion _region = null!;
    private NoteRoute _route;
    private readonly float[] _gen = new float[(int)Gen.Count];

    private ulong _pos;         // sample number, 32.32 fixed point
    private uint _end, _loopStart, _loopEnd;
    private int _loopMode;      // 0 none, 1 forever, 3 until release
    private bool _released;
    private float _rateRatio, _rootKey, _scale;
    private int _blockRate;

    private Envelope _vol, _mod;
    private Lfo _vibLfo, _modLfo;
    private float _left, _right;       // gains at the end of the previous block
    private bool _first;

    private float _b0, _b1, _a1, _a2, _z1, _z2;
    private float _lastFc = -1, _lastQ = -1;
    private bool _filterOn;

    private float _glide, _glideStep;  // portamento, cents left to travel

    public Envelope.Stage VolumeStage => _vol.At;
    public bool IsReleased => _released;
    public float ReverbSend, ChorusSend;

    public void Start(SoundFont font, SfRegion region, in NoteRoute route, PartState part, int channel, int key, int soundKey, int velocity, uint noteId, int sampleRate, float glideCents, float glideSeconds)
    {
        _font = font; _region = region; _route = route;
        Channel = channel; Key = key; Velocity = velocity; SoundKey = soundKey; NoteId = noteId;
        Active = true; Held = true; Pedal = false;
        _released = false; _first = true;
        _z1 = _z2 = 0; _lastFc = _lastQ = -1;
        _blockRate = sampleRate;

        var s = region.Sample;
        var g = region.Gens;
        var limit = (long)font.SampleCount;
        long start = s.Start + g[(int)Gen.StartOffset] + 32768L * g[(int)Gen.StartCoarse];
        long end = s.End + g[(int)Gen.EndOffset] + 32768L * g[(int)Gen.EndCoarse];
        long ls = s.LoopStart + g[(int)Gen.LoopStartOffset] + 32768L * g[(int)Gen.LoopStartCoarse];
        long le = s.LoopEnd + g[(int)Gen.LoopEndOffset] + 32768L * g[(int)Gen.LoopEndCoarse];
        start = Math.Clamp(start, 0, limit - 4);
        end = Math.Clamp(end, start + 1, limit - 4);
        ls = Math.Clamp(ls, start, end);
        le = Math.Clamp(le, ls, end);
        _pos = (ulong)start << 32;
        _end = (uint)end; _loopStart = (uint)ls; _loopEnd = (uint)le;
        _loopMode = g[(int)Gen.SampleModes] & 3;
        if (_loopMode == 2 || le - ls < 4) _loopMode = 0;

        // key and velocity may be fixed by the zone
        var k = g[(int)Gen.Keynum] is >= 0 and <= 127 ? g[(int)Gen.Keynum] : soundKey;
        if (g[(int)Gen.Velocity] is > 0 and <= 127) Velocity = g[(int)Gen.Velocity];
        _rootKey = g[(int)Gen.RootKey] is >= 0 and <= 127 ? g[(int)Gen.RootKey] : s.RootKey <= 127 ? s.RootKey : 60;
        _scale = g[(int)Gen.ScaleTuning];
        SoundKey = k;
        _rateRatio = s.Rate / (float)sampleRate;
        Exclusive = g[(int)Gen.ExclusiveClass];

        Modulate(part);
        var blockSec = SynthMath.Block / (float)sampleRate;
        float Blocks(float timecents) => SynthMath.Seconds(timecents) / blockSec;
        float Keyed(Gen time, Gen perKey) => _gen[(int)time] + _gen[(int)perKey] * (60 - k);

        _vol.Start(
            Blocks(_gen[(int)Gen.VolEnvDelay]),
            Blocks(_gen[(int)Gen.VolEnvAttack] + part.AttackCents),
            Blocks(Keyed(Gen.VolEnvHold, Gen.KeyToVolEnvHold)),
            Blocks(Math.Min(8000, Keyed(Gen.VolEnvDecay, Gen.KeyToVolEnvDecay) + part.DecayCents)),
            1 - _gen[(int)Gen.VolEnvSustain] / 960f,
            Blocks(ReleaseCents(part)));
        _mod.Start(
            Blocks(_gen[(int)Gen.ModEnvDelay]),
            Blocks(_gen[(int)Gen.ModEnvAttack]),
            Blocks(Keyed(Gen.ModEnvHold, Gen.KeyToModEnvHold)),
            Blocks(Math.Min(8000, Keyed(Gen.ModEnvDecay, Gen.KeyToModEnvDecay))),
            1 - _gen[(int)Gen.ModEnvSustain] / 1000f,
            Blocks(Math.Min(8000, _gen[(int)Gen.ModEnvRelease])));
        _vibLfo.Start(Blocks(_gen[(int)Gen.VibLfoDelay] + part.VibratoDelayCents), Math.Min(40, SynthMath.Hertz(_gen[(int)Gen.VibLfoFreq] + part.VibratoRateCents)), blockSec);
        _modLfo.Start(Blocks(_gen[(int)Gen.ModLfoDelay]), Math.Min(100, SynthMath.Hertz(_gen[(int)Gen.ModLfoFreq])), blockSec);

        _glide = glideCents;
        _glideStep = glideSeconds > 0.001f ? MathF.Abs(glideCents) * blockSec / glideSeconds : 0;
        if (_glideStep == 0) _glide = 0;
        Loudness = 1;
    }

    private float ReleaseCents(PartState part) => Math.Clamp(_gen[(int)Gen.VolEnvRelease] + part.ReleaseCents, -9000, 8000);

    /// <summary>Works out every generator from the zone settings and the current controllers.</summary>
    public void Modulate(PartState part)
    {
        var g = _region.Gens;
        for (var i = 0; i < _gen.Length; i++) _gen[i] = g[i];
        // real sound cards apply only 0.4 of the attenuation written in the zone, and fonts are made for that
        _gen[(int)Gen.Attenuation] *= 0.4f;
        foreach (ref readonly var m in _region.Mods.AsSpan())
        {
            var v = Source(m.Source, part);
            if (v == 0) continue;
            if (m.AmountSource != 0) v *= Source(m.AmountSource, part);
            v *= m.Amount;
            if (m.Transform == 2) v = MathF.Abs(v);
            _gen[m.Target] += v;
        }
        ReverbSend = Math.Clamp(_gen[(int)Gen.ReverbSend] / 1000f, 0, 1);
        ChorusSend = Math.Clamp(_gen[(int)Gen.ChorusSend] / 1000f, 0, 1);
    }

    private float Source(ushort src, PartState part)
    {
        var index = src & 127;
        float v;
        if ((src & 128) != 0) v = part.Controller[index];
        else switch (index)
        {
            case 0: return 1;
            case 2: v = Velocity; break;
            case 3: v = SoundKey; break;
            case 10: v = part.KeyPressure[Key]; break;
            case 13: v = part.Pressure; break;
            case 14: v = part.Bend * 127f / 16383f; break;   // 0..127, centre 63.5
            case 16: v = part.BendRange; break;
            default: return 0;
        }
        if ((src & 256) != 0) v = 127 - v;
        var bipolar = (src & 512) != 0;
        switch (src >> 10)
        {
            case 1: // concave
                if (!bipolar) return Curve(SynthMath.Concave, v);
                return v >= 64 ? Curve(SynthMath.Concave, (v - 64) * 2) : -Curve(SynthMath.Concave, (64 - v) * 2);
            case 2: // convex
                if (!bipolar) return Curve(SynthMath.Convex, v);
                return v >= 64 ? Curve(SynthMath.Convex, (v - 64) * 2) : -Curve(SynthMath.Convex, (64 - v) * 2);
            case 3: // switch
                return v >= 64 ? 1 : bipolar ? -1 : 0;
            default:
                if (!bipolar) return v / 127f;
                return index == 14 && (src & 128) == 0 ? (part.Bend - 8192) / 8192f * ((src & 256) != 0 ? -1 : 1) : (v - 64) / 64f;
        }
    }

    private static float Curve(float[] t, float v)
    {
        v = Math.Clamp(v, 0, 127);
        var i = (int)v;
        return i >= 127 ? t[127] : t[i] + (t[i + 1] - t[i]) * (v - i);
    }

    public void KeyUp(PartState part)
    {
        Held = false;
        if (part.Sustain) { Pedal = true; return; }
        Release(part);
    }

    public void Release(PartState part)
    {
        Held = Pedal = false;
        if (_released) return;
        _released = true;
        _vol.SetRelease(SynthMath.Seconds(ReleaseCents(part)) * _blockRate / SynthMath.Block);
        if (_vol.At <= Envelope.Stage.Attack)
        {
            // during attack the value is plain amplitude: turn it into the decibel scale the release uses
            _vol.Value = _vol.Value <= 0 ? 0 : Math.Clamp(1 + 20 * MathF.Log10(_vol.Value) / 96f, 0, 1);
        }
        _vol.Release();
        _mod.Release();
    }

    /// <summary>Fades out within a few milliseconds: exclusive classes and voice stealing.</summary>
    public void Choke()
    {
        Held = Pedal = false;
        _released = true;
        _vol.SetRelease(0.012f * _blockRate / SynthMath.Block * 1.6f);
        if (_vol.At <= Envelope.Stage.Attack) _vol.Value = _vol.Value <= 0 ? 0 : Math.Clamp(1 + 20 * MathF.Log10(_vol.Value) / 96f, 0, 1);
        _vol.At = Envelope.Stage.Release;
    }

    /// <summary>Adds one block to the channel mix and to the effect sends.</summary>
    public void Render(PartState part, float masterCents, float* left, float* right, float* reverb, float* chorus, float* scratch)
    {
        const int n = SynthMath.Block;
        _vol.Step();
        if (_vol.At == Envelope.Stage.Done) { Active = false; return; }
        _mod.Step();
        _vibLfo.Step();
        _modLfo.Step();
        if (_vol.At == Envelope.Stage.Delay) return;

        // the attack of this envelope is convex, so that a filter opens evenly in hertz
        var mod = _mod.At == Envelope.Stage.Attack ? Curve(SynthMath.Convex, _mod.Value * 127) : _mod.Value;

        // pitch
        var vib = _vibLfo.Value * (_gen[(int)Gen.VibLfoToPitch] + part.VibratoDepthCents);
        var cents = (SoundKey - _rootKey) * _scale
            + _gen[(int)Gen.CoarseTune] * 100 + _gen[(int)Gen.FineTune] + _region.Sample.Correction
            + _gen[(int)Gen.Pitch] + vib
            + _modLfo.Value * _gen[(int)Gen.ModLfoToPitch] + mod * _gen[(int)Gen.ModEnvToPitch]
            + part.TuneCents + _route.Cents + masterCents + _glide;
        // the wheel is scaled by its range in semitones: 12700 * range/127 = 100 cents per semitone
        if (_glide != 0)
        {
            var step = Math.Min(_glideStep, MathF.Abs(_glide));
            _glide -= MathF.Sign(_glide) * step;
        }
        double inc = _rateRatio * SynthMath.Cents(cents);
        if (inc > 32) inc = 32;

        // loudness
        var env = _vol.At == Envelope.Stage.Attack ? _vol.Value : SynthMath.Centibels(960 * (1 - _vol.Value));
        var cb = _gen[(int)Gen.Attenuation] - _modLfo.Value * _gen[(int)Gen.ModLfoToVolume];
        var amp = env * SynthMath.Centibels(Math.Clamp(cb, 0, 1440)) * _route.Gain;
        Loudness = amp;
        if (_released && amp < 0.00008f) { Active = false; return; }

        var pan = Math.Clamp(_gen[(int)Gen.Pan] / 500f + _route.Pan, -1f, 1f);
        var angle = (pan + 1) * (MathF.PI / 4);
        var gl = amp * MathF.Cos(angle);
        var gr = amp * MathF.Sin(angle);

        // filter
        var fc = Math.Clamp(_gen[(int)Gen.FilterFc] + part.CutoffCents + _modLfo.Value * _gen[(int)Gen.ModLfoToFilter] + mod * _gen[(int)Gen.ModEnvToFilter], 1500, 13500);
        var q = Math.Clamp(_gen[(int)Gen.FilterQ] + part.ResonanceCb, 0, 960);
        SetFilter(fc, q);

        if (!Read(scratch, inc)) Active = false;
        if (_filterOn) Filter(scratch);

        if (_first)
        {
            // a voice that starts loud (drums) must not fade in over its first block
            _left = _vol.At == Envelope.Stage.Attack ? 0 : gl;
            _right = _vol.At == Envelope.Stage.Attack ? 0 : gr;
            _first = false;
        }
        float dl = (gl - _left) / n, dr = (gr - _right) / n;
        float l = _left, r = _right;
        var rev = ReverbSend * _route.Reverb;
        var cho = ChorusSend * _route.Chorus;
        MixRamp(scratch, left, l, dl);
        MixRamp(scratch, right, r, dr);
        if (rev > 0.001f || cho > 0.001f)
        {
            var a0 = (_left + _right) * 0.70710678f;
            var da = ((gl + gr) * 0.70710678f - a0) / n;
            MixRamp(scratch, reverb, a0 * rev, da * rev);
            if (cho > 0.001f) MixRamp(scratch, chorus, a0 * cho, da * cho);
        }
        _left = gl; _right = gr;
    }

    private void SetFilter(float fc, float q)
    {
        if (MathF.Abs(fc - _lastFc) < 2 && MathF.Abs(q - _lastQ) < 1) return;
        _lastFc = fc; _lastQ = q;
        var hz = SynthMath.Hertz(fc);
        var nyquist = _blockRate * 0.45f;
        if (hz >= Math.Min(19000, nyquist) && q < 10) { _filterOn = false; return; }
        if (!_filterOn) { _z1 = _z2 = 0; _filterOn = true; }
        hz = Math.Min(hz, nyquist);
        // the format counts Q from the flat response, which is -3.01 dB at the cutoff
        var res = MathF.Pow(10, (q / 10f - 3.01f) / 20f);
        var w = 2 * MathF.PI * hz / _blockRate;
        var (sin, cos) = MathF.SinCos(w);
        var alpha = sin / (2 * res);
        var a0 = 1 / (1 + alpha);
        var gain = 1 / MathF.Sqrt(MathF.Max(res, 0.70710678f) * 1.41421356f);
        _b0 = (1 - cos) * 0.5f * a0 * gain;
        _b1 = (1 - cos) * a0 * gain;
        _a1 = -2 * cos * a0;
        _a2 = (1 - alpha) * a0;
    }

    private void Filter(float* s)
    {
        float z1 = _z1, z2 = _z2, b0 = _b0, b1 = _b1, a1 = _a1, a2 = _a2;
        for (var i = 0; i < SynthMath.Block; i++)
        {
            var x = s[i];
            var y = b0 * x + z1;
            z1 = b1 * x - a1 * y + z2;
            z2 = b0 * x - a2 * y;
            s[i] = y;
        }
        if (!float.IsFinite(z1) || !float.IsFinite(z2)) z1 = z2 = 0;
        _z1 = MathF.Abs(z1) < 1e-15f ? 0 : z1;
        _z2 = MathF.Abs(z2) < 1e-15f ? 0 : z2;
    }

    /// <summary>output += input * gain, the gain moving in a straight line over the block.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void MixRamp(float* input, float* output, float gain, float step)
    {
        var i = 0;
        if (Vector256.IsHardwareAccelerated)
        {
            var g = Vector256.Create(gain) + Vector256.Create(step) * Vector256.Create(1f, 2, 3, 4, 5, 6, 7, 8);
            var d = Vector256.Create(step * 8);
            for (; i < SynthMath.Block; i += 8)
            {
                (Vector256.Load(output + i) + Vector256.Load(input + i) * g).Store(output + i);
                g += d;
            }
        }
        for (; i < SynthMath.Block; i++) output[i] += input[i] * (gain + step * (i + 1));
    }

    /// <summary>Fills one block from the sample with 4-point interpolation.</summary>
    /// <returns>False when the sample has ended.</returns>
    private bool Read(float* output, double increment)
    {
        var data = _font.Samples;
        if (data == null) { new Span<float>(output, SynthMath.Block).Clear(); return false; }
        var looping = _loopMode == 1 || (_loopMode == 3 && !_released);
        var pos = _pos;
        var inc = Math.Max(1UL, (ulong)(increment * 4294967296.0));
        var stop = looping ? _loopEnd : _end;
        var loopLen = _loopEnd - _loopStart;
        // as long as the reading place is below this, no neighbour sample lies past the end or the loop seam
        var safe = (ulong)(stop - 2) << 32;
        var i = 0;
        while (i < SynthMath.Block)
        {
            var at = (uint)(pos >> 32);
            if (at >= stop)
            {
                if (!looping)
                {
                    for (; i < SynthMath.Block; i++) output[i] = 0;
                    _pos = pos;
                    return false;
                }
                pos -= (ulong)loopLen * ((at - _loopStart) / loopLen) << 32;
                continue;
            }
            if (pos < safe && at > 0)
            {
                var n = (int)Math.Min((ulong)(SynthMath.Block - i), (safe - pos + inc - 1) / inc);
                pos = Straight(data, output + i, pos, inc, n);
                i += n;
                continue;
            }
            // near the end or the seam: one sample at a time
            uint c = at + 1, d = at + 2;
            if (looping)
            {
                if (c >= stop) c -= loopLen;
                if (d >= stop) d -= loopLen;
            }
            output[i++] = Hermite(data[at > 0 ? at - 1 : 0], data[at], data[c], data[d], (uint)pos * (1f / 4294967296f));
            pos += inc;
        }
        _pos = pos;
        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float Hermite(float a, float b, float c, float d, float f)
    {
        var c1 = 0.5f * (c - a);
        var c2 = a - 2.5f * b + 2 * c - 0.5f * d;
        var c3 = 0.5f * (d - a) + 1.5f * (b - c);
        return (((c3 * f + c2) * f + c1) * f + b) * (1f / 32768f);
    }

    /// <summary>Interpolates n samples from a stretch without a seam, eight at a time where the processor allows it.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static ulong Straight(short* data, float* output, ulong pos, ulong inc, int n)
    {
        var i = 0;
        if (Avx2.IsSupported && n >= 8)
        {
            var lo = Vector256.Create(pos, pos + inc, pos + 2 * inc, pos + 3 * inc);
            var step = Vector256.Create(inc * 8);
            var hi = lo + Vector256.Create(inc * 4);
            var half = Vector256.Create(0.5f);
            var one = Vector256.Create(1f);
            var scale = Vector256.Create(1f / 32768f);
            for (; i + 8 <= n; i += 8)
            {
                var index = Vector256.Narrow(lo >>> 32, hi >>> 32).AsInt32();
                var frac = (Vector256.Narrow(lo, hi) >>> 9 | Vector256.Create(0x3F800000u)).AsSingle() - one;
                // each 32-bit read brings two neighbouring 16-bit samples
                var ab = Avx2.GatherVector256((int*)(data - 1), index, 2);
                var cd = Avx2.GatherVector256((int*)(data + 1), index, 2);
                var a = Vector256.ConvertToSingle(ab << 16 >> 16);
                var b = Vector256.ConvertToSingle(ab >> 16);
                var c = Vector256.ConvertToSingle(cd << 16 >> 16);
                var d = Vector256.ConvertToSingle(cd >> 16);
                var c1 = half * (c - a);
                var c2 = a - Vector256.Create(2.5f) * b + (c + c) - half * d;
                var c3 = half * (d - a) + Vector256.Create(1.5f) * (b - c);
                ((((c3 * frac + c2) * frac + c1) * frac + b) * scale).Store(output + i);
                lo += step;
                hi += step;
            }
            pos += inc * (ulong)i;
        }
        for (; i < n; i++)
        {
            var at = (uint)(pos >> 32);
            output[i] = Hermite(data[at - 1], data[at], data[at + 1], data[at + 2], (uint)pos * (1f / 4294967296f));
            pos += inc;
        }
        return pos;
    }
}

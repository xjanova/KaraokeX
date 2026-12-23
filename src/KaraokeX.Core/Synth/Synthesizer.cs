using System.Runtime.InteropServices;
using KaraokeX.Core.Dsp;

namespace KaraokeX.Core.Synth;

/// <summary>Everything a MIDI channel remembers.</summary>
internal sealed class PartState
{
    public readonly float[] Controller = new float[128];
    public readonly byte[] KeyPressure = new byte[128];
    public float Pressure;
    public int Bend;
    public float BendRange, FineCents, CoarseCents;
    public int Program;
    public bool IsDrum, Mono;
    public bool Sustain;
    public float AttackCents, DecayCents, ReleaseCents;
    public float VibratoRateCents, VibratoDepthCents, VibratoDelayCents;
    public float CutoffCents, ResonanceCb;
    public float TuneCents => FineCents + CoarseCents;
    public bool Dirty;
    public int LastKey = -1;

    // roland drum edits, per key
    public readonly float[] DrumCents = new float[128];
    public readonly float[] DrumGain = new float[128];
    public readonly float[] DrumPan = new float[128];

    private int _rpnMsb = 127, _rpnLsb = 127, _nrpnMsb = 127, _nrpnLsb = 127;
    private bool _nrpn;

    public void Reset(int channel)
    {
        Array.Clear(Controller);
        Program = 0;
        IsDrum = channel == 9;
        Mono = false;
        LastKey = -1;
        Controller[7] = 100;
        Controller[10] = 64;
        Controller[91] = 40;
        CoarseCents = FineCents = 0;
        ResetSound();
        ResetControllers();
    }

    private void ResetSound()
    {
        AttackCents = DecayCents = ReleaseCents = VibratoRateCents = VibratoDepthCents = VibratoDelayCents = CutoffCents = ResonanceCb = 0;
        for (var i = 71; i <= 78; i++) Controller[i] = 64;
        Array.Clear(DrumCents);
        Array.Fill(DrumGain, 1f);
        Array.Clear(DrumPan);
    }

    /// <summary>CC121: volume, pan, bank and program stay as they are.</summary>
    public void ResetControllers()
    {
        Array.Clear(KeyPressure);
        Pressure = 0;
        Bend = 8192;
        BendRange = 2;
        Sustain = false;
        Controller[1] = 0;
        Controller[11] = 127;
        Controller[64] = Controller[65] = Controller[66] = Controller[67] = 0;
        _rpnMsb = _rpnLsb = _nrpnMsb = _nrpnLsb = 127;
        Dirty = true;
    }

    public void Control(int cc, int v)
    {
        Controller[cc] = v;
        Dirty = true;
        switch (cc)
        {
            case 6: Data(v, true); break;
            case 38: Data(v, false); break;
            case 71: ResonanceCb = Math.Max(0, (v - 64) * 2.4f); break;
            case 72: ReleaseCents = (v - 64) * 60; break;
            case 73: AttackCents = (v - 64) * 60; break;
            case 74: CutoffCents = (v - 64) * 60; break;
            case 75: DecayCents = (v - 64) * 60; break;
            case 76: VibratoRateCents = (v - 64) * 18; break;
            case 77: VibratoDepthCents = (v - 64) * 0.8f; break;
            case 78: VibratoDelayCents = (v - 64) * 50; break;
            case 98: _nrpnLsb = v; _nrpn = true; break;
            case 99: _nrpnMsb = v; _nrpn = true; break;
            case 100: _rpnLsb = v; _nrpn = false; break;
            case 101: _rpnMsb = v; _nrpn = false; break;
        }
    }

    private void Data(int v, bool coarse)
    {
        if (!_nrpn)
        {
            if (_rpnMsb != 0) return;
            switch (_rpnLsb)
            {
                case 0: BendRange = coarse ? Math.Min(v, 24) : MathF.Floor(BendRange) + v / 100f; break;
                case 1: FineCents = coarse ? (v - 64) * 100 / 64f : FineCents + v * 100 / 8192f; break;
                case 2 when coarse: CoarseCents = Math.Clamp(v - 64, -24, 24) * 100; break;
            }
            return;
        }
        if (!coarse) return;
        switch (_nrpnMsb)
        {
            case 1:
                switch (_nrpnLsb)
                {
                    case 0x08: Control(76, v); break;
                    case 0x09: Control(77, v); break;
                    case 0x0A: Control(78, v); break;
                    case 0x20: Control(74, v); break;
                    case 0x21: Control(71, v); break;
                    case 0x63: Control(73, v); break;
                    case 0x64: Control(75, v); break;
                    case 0x66: Control(72, v); break;
                }
                break;
            case 0x18: DrumCents[_nrpnLsb] = (v - 64) * 100; break;
            case 0x1A: DrumGain[_nrpnLsb] = v / 127f * (v / 127f) * 1.3f; break;
            case 0x1C: DrumPan[_nrpnLsb] = v == 0 ? 0 : (v - 64) / 63f; break;
        }
    }
}

/// <summary>The user's mixer strip for one MIDI channel. Written by the interface, read by the audio thread.</summary>
public sealed class MixerStrip
{
    public volatile float Volume = 1, Pan, Reverb = 1, Chorus = 1;
    public volatile bool Mute, Solo;
    /// <summary>0-127 forces this instrument whatever the song asks for; -1 follows the song.</summary>
    public volatile int LockProgram = -1;
    /// <summary>Highest level since the last read.</summary>
    public volatile float Peak;
}

/// <summary>
/// The sound engine: 16 MIDI channels, any number of SoundFonts, reverb and chorus. All playing calls
/// come from one thread at a time; volumes and tuning may be changed from any thread.
/// </summary>
public sealed unsafe class Synthesizer : IDisposable
{
    public const int Channels = 16;
    public const int BlockSize = SynthMath.Block;
    /// <summary>Room for many instruments playing at once; a full song then peaks around 0 dB.</summary>
    private const float Headroom = 0.2f;

    private readonly PartState[] _parts = new PartState[Channels];
    private readonly Voice[] _voices;
    private readonly float* _mem;
    private readonly float[] _gainL = new float[Channels], _gainR = new float[Channels];
    private readonly Reverb _reverb;
    private readonly Chorus _chorus;
    private SoundBank _bank;
    private uint _noteId;
    private bool _xg;
    private float _songVolume = 1, _songCents;

    public int SampleRate { get; }
    public MixerStrip[] Mixer { get; } = new MixerStrip[Channels];
    public int ActiveVoices { get; private set; }
    public int MaxVoices { get; set; } = 200;

    /// <summary>Semitones; drums are not moved.</summary>
    public volatile int KeyShift;
    /// <summary>Whole instrument tuning in cents (0 = A 440 Hz).</summary>
    public volatile float MasterCents;
    public volatile float ReverbLevel = 0.9f, ChorusLevel = 0.7f;
    /// <summary>Volume of the guide melody channel, and which channel that is (-1 = none).</summary>
    public volatile float GuideVolume = 1;
    public volatile int GuideChannel = -1;

    public Synthesizer(int sampleRate, SoundBank bank)
    {
        SampleRate = sampleRate;
        _bank = bank;
        _voices = new Voice[256];
        for (var i = 0; i < _voices.Length; i++) _voices[i] = new Voice();
        for (var i = 0; i < Channels; i++)
        {
            _parts[i] = new PartState();
            _parts[i].Reset(i);
            Mixer[i] = new MixerStrip();
        }
        // per channel: left, right, reverb, chorus; then scratch and the two effect inputs
        _mem = (float*)NativeMemory.AlignedAlloc((nuint)((Channels * 4 + 3) * BlockSize * sizeof(float)), 64);
        _reverb = new Reverb(sampleRate, Reverb.Hall);
        _chorus = new Chorus(sampleRate);
    }

    public SoundBank Bank => _bank;

    /// <summary>Swaps the sounds. Call it only while nothing is rendering (the player holds its lock).</summary>
    public void SetBank(SoundBank bank)
    {
        foreach (var v in _voices) v.Active = false;
        _bank = bank;
    }

    public void SetReverb(Reverb.Settings s) => _reverb.Set(s);

    // ---------------------------------------------------------------- MIDI input

    /// <summary>Back to the General MIDI start state.</summary>
    public void Reset()
    {
        AllSoundOff();
        for (var i = 0; i < Channels; i++) _parts[i].Reset(i);
        _xg = false;
        _songVolume = 1;
        _songCents = 0;
    }

    public void AllSoundOff()
    {
        foreach (var v in _voices) v.Active = false;
        _reverb.Clear();
        _chorus.Clear();
    }

    /// <summary>Fades every note out quickly, without the click of a hard stop.</summary>
    public void AllNotesFade() { foreach (var v in _voices) if (v.Active) v.Choke(); }

    public void Send(byte status, byte d1, byte d2)
    {
        var ch = status & 15;
        var part = _parts[ch];
        switch (status & 0xF0)
        {
            case 0x80: NoteOff(ch, d1); break;
            case 0x90: if (d2 == 0) NoteOff(ch, d1); else NoteOn(ch, d1, d2); break;
            case 0xA0: part.KeyPressure[d1] = d2; part.Dirty = true; break;
            case 0xB0: Control(ch, part, d1, d2); break;
            case 0xC0: part.Program = d1; break;
            case 0xD0: part.Pressure = d1; part.Dirty = true; break;
            case 0xE0: part.Bend = d2 << 7 | d1; part.Dirty = true; break;
        }
    }

    private void Control(int ch, PartState part, int cc, int v)
    {
        switch (cc)
        {
            case 0:
                part.Controller[0] = v;
                if (_xg && ch != 9) part.IsDrum = v is 126 or 127;
                return;
            case 32: part.Controller[32] = v; return;
            case 64:
                part.Controller[64] = v;
                var on = v >= 64;
                if (part.Sustain && !on)
                    foreach (var x in _voices) if (x.Active && x.Channel == ch && x.Pedal) x.Release(part);
                part.Sustain = on;
                return;
            case 120:
                foreach (var x in _voices) if (x.Active && x.Channel == ch) x.Choke();
                return;
            case 121: part.ResetControllers(); return;
            case 123: case 124: case 125:
                foreach (var x in _voices) if (x.Active && x.Channel == ch && x.Held) x.KeyUp(part);
                return;
            case 126: part.Mono = true; return;
            case 127: part.Mono = false; return;
            default: part.Control(cc, v); return;
        }
    }

    /// <summary>GM, GS and XG resets, GS drum parts, master volume and master tuning.</summary>
    public void SysEx(ReadOnlySpan<byte> d)
    {
        if (d.Length >= 4 && d[0] == 0x7E && d[2] == 0x09) { ResetParts(false); return; }
        if (d.Length >= 6 && d[0] == 0x7F && d[2] == 0x04)
        {
            if (d[3] == 0x01) _songVolume = Math.Max(0.05f, d[5] / 127f);
            else if (d[3] == 0x03) _songCents = ((d[5] << 7 | d[4]) - 8192) * 100 / 8192f;
            return;
        }
        if (d.Length >= 8 && d[0] == 0x43 && (d[1] & 0xF0) == 0x10 && d[2] == 0x4C && d[3] == 0 && d[4] == 0 && d[5] == 0x7E) { ResetParts(true); return; }
        if (d.Length < 9 || d[0] != 0x41 || d[2] != 0x42 || d[3] != 0x12 || d[4] != 0x40) return;
        if (d[5] == 0x00 && d[6] == 0x7F) { ResetParts(false); return; }
        if (d[5] == 0x00 && d[6] == 0x04) { _songVolume = Math.Max(0.05f, d[7] / 127f); return; }
        if ((d[5] & 0xF0) == 0x10 && d[6] == 0x15)
        {
            // block numbers run 0 = channel 10, then 1-9, then 11-16
            var block = d[5] & 15;
            var ch = block == 0 ? 9 : block <= 9 ? block - 1 : block;
            _parts[ch].IsDrum = d[7] != 0;
        }
    }

    private void ResetParts(bool xg)
    {
        for (var i = 0; i < Channels; i++) _parts[i].Reset(i);
        _xg = xg;
        _songVolume = 1;
        _songCents = 0;
    }

    private void NoteOff(int ch, int key)
    {
        var part = _parts[ch];
        foreach (var v in _voices)
            if (v.Active && v.Held && v.Channel == ch && v.Key == key) v.KeyUp(part);
    }

    private void NoteOn(int ch, int key, int velocity)
    {
        var part = _parts[ch];
        var bank = _bank;
        var strip = Mixer[ch];
        SfPreset? preset;
        NoteRoute route;
        int soundKey;

        if (part.IsDrum)
        {
            var map = bank.Drums[key];
            if (map?.Mute == true) return;
            preset = map?.Preset ?? bank.FindDrums(strip.LockProgram >= 0 ? strip.LockProgram : part.Program);
            soundKey = map is { Key: >= 0 } ? map.Key : key;
            var r = map?.Note ?? NoteRoute.Neutral;
            route = new NoteRoute(r.Gain * bank.DrumGain[Families.OfDrum(key)] * part.DrumGain[key], r.Pan + part.DrumPan[key], r.Cents + part.DrumCents[key], r.Reverb, r.Chorus);
        }
        else
        {
            var program = strip.LockProgram >= 0 ? strip.LockProgram : part.Program;
            var map = bank.Instruments[program];
            if (map?.Mute == true) return;
            var msb = (int)part.Controller[0];
            var variation = msb == 121 || (_xg && msb == 0) ? (int)part.Controller[32] : msb;
            preset = map?.Preset ?? bank.FindMelodic(variation, program);
            soundKey = key + KeyShift + (map?.Transpose ?? 0);
            var r = map?.Note ?? NoteRoute.Neutral;
            route = new NoteRoute(r.Gain * bank.MelodicGain[Families.OfProgram(program)], r.Pan, r.Cents, r.Reverb, r.Chorus);
        }
        if (preset is null || soundKey is < 0 or > 127) return;

        // the same key again: let the old note go, as a real keyboard does
        if (!part.IsDrum)
            foreach (var v in _voices)
                if (v.Active && v.Channel == ch && !v.IsReleased && (v.Key == key || part.Mono)) v.Release(part);

        float glide = 0, glideTime = 0;
        if (!part.IsDrum && part.Controller[65] >= 64 && part.LastKey >= 0 && part.LastKey != key)
        {
            glide = (part.LastKey - key) * 100;
            var t = part.Controller[5] / 127f;
            glideTime = 0.02f + t * t * 1.2f;
        }
        part.LastKey = key;

        var id = ++_noteId;
        foreach (var region in preset.Regions)
        {
            if (soundKey < region.KeyLow || soundKey > region.KeyHigh || velocity < region.VelLow || velocity > region.VelHigh) continue;
            var cls = region.Gens[(int)Gen.ExclusiveClass];
            if (cls != 0)
                foreach (var v in _voices)
                    if (v.Active && v.Channel == ch && v.Exclusive == cls && v.NoteId != id) v.Choke();
            FreeVoice().Start(preset.Font, region, route, part, ch, key, soundKey, velocity, id, SampleRate, glide, glideTime);
        }
    }

    private Voice FreeVoice()
    {
        Voice? quiet = null;
        var used = 0;
        var worst = float.MaxValue;
        Voice? free = null;
        foreach (var v in _voices)
        {
            if (!v.Active) { free ??= v; continue; }
            used++;
            var rank = v.Loudness * (v.IsReleased ? 0.2f : v.Pedal ? 0.6f : 1);
            if (rank < worst && v.VolumeStage != Envelope.Stage.Attack) { worst = rank; quiet = v; }
        }
        if (free is not null && used < MaxVoices) return free;
        quiet ??= _voices[0];
        quiet.Active = false;
        return quiet;
    }

    // ---------------------------------------------------------------- rendering

    /// <summary>Renders one block of <see cref="BlockSize"/> frames.</summary>
    public void Render(Span<float> left, Span<float> right)
    {
        const int n = BlockSize;
        left.Clear();
        right.Clear();
        var scratch = _mem + Channels * 4 * n;
        var revIn = scratch + n;
        var choIn = revIn + n;
        new Span<float>(revIn, n * 2).Clear();

        uint used = 0;
        var cents = MasterCents + _songCents;
        var active = 0;
        for (var i = 0; i < Channels; i++)
            if (_parts[i].Dirty)
                foreach (var v in _voices) if (v.Active && v.Channel == i) v.Modulate(_parts[i]);
        for (var i = 0; i < Channels; i++) _parts[i].Dirty = false;

        foreach (var v in _voices)
        {
            if (!v.Active) continue;
            active++;
            var ch = v.Channel;
            var buf = _mem + ch * 4 * n;
            if ((used >> ch & 1) == 0)
            {
                new Span<float>(buf, 4 * n).Clear();
                used |= 1u << ch;
            }
            v.Render(_parts[ch], cents, buf, buf + n, buf + 2 * n, buf + 3 * n, scratch);
        }
        ActiveVoices = active;

        var anySolo = false;
        foreach (var m in Mixer) anySolo |= m.Solo;
        for (var ch = 0; ch < Channels; ch++)
        {
            var strip = Mixer[ch];
            var g = strip.Mute || (anySolo && !strip.Solo) ? 0 : strip.Volume * _songVolume * Headroom;
            if (ch == GuideChannel) g *= GuideVolume;
            var pan = Math.Clamp(strip.Pan, -1, 1);
            float gl = g * Math.Min(1, 1 - pan), gr = g * Math.Min(1, 1 + pan);
            float l = _gainL[ch], r = _gainR[ch];
            float dl = (gl - l) / n, dr = (gr - r) / n;
            _gainL[ch] = gl; _gainR[ch] = gr;
            if ((used >> ch & 1) == 0) continue;

            var buf = _mem + ch * 4 * n;
            var peak = strip.Peak;
            float rs = strip.Reverb * g, cs = strip.Chorus * g;
            for (var i = 0; i < n; i++)
            {
                l += dl; r += dr;
                float a = buf[i] * l, b = buf[n + i] * r;
                left[i] += a;
                right[i] += b;
                var p = MathF.Max(MathF.Abs(a), MathF.Abs(b));
                if (p > peak) peak = p;
                revIn[i] += buf[2 * n + i] * rs;
                choIn[i] += buf[3 * n + i] * cs;
            }
            strip.Peak = peak;
        }

        _chorus.Process(new ReadOnlySpan<float>(choIn, n), left, right, ChorusLevel);
        _reverb.Process(new ReadOnlySpan<float>(revIn, n), left, right, ReverbLevel);
    }

    /// <summary>Loads the samples a song will use into memory before it starts.</summary>
    public static void Warm(SoundBank bank, IEnumerable<(bool Drum, int Bank, int Program, int Key)> notes, CancellationToken stop = default)
    {
        var done = new HashSet<SfSample>();
        foreach (var (drum, msb, program, key) in notes)
        {
            if (stop.IsCancellationRequested) return;
            var map = drum ? bank.Drums[key] : bank.Instruments[program];
            var preset = map?.Preset ?? (drum ? bank.FindDrums(program) : bank.FindMelodic(msb, program));
            if (preset is null) continue;
            var k = drum ? (map is { Key: >= 0 } ? map.Key : key) : key + (map?.Transpose ?? 0);
            foreach (var r in preset.Regions)
                if (k >= r.KeyLow - 2 && k <= r.KeyHigh + 2 && done.Add(r.Sample)) preset.Font.Warm(r.Sample);
        }
    }

    public void Dispose() => NativeMemory.AlignedFree(_mem);
}

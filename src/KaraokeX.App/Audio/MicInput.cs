using System.Runtime.InteropServices;
using KaraokeX.Core.Scoring;

namespace KaraokeX.App.Audio;

/// <summary>
/// Reads the microphone. One copy goes to the speakers with as little delay as possible, a second,
/// untouched copy goes to the pitch tracker together with the moment it was sung.
/// </summary>
internal sealed class MicInput : IDisposable
{
    private const int Size = 1 << 15;
    private readonly float[] _ring = new float[Size];
    private long _write;
    private double _read;
    private double _fill;
    private bool _primed;
    private float _fade;
    private double _reserve = -1;                // frames kept beyond what the next read takes; -1 = not chosen yet
    private double _spare = double.MaxValue;     // the least that was left over since the last look
    private int _calm, _patience = Patience;     // frames since the last look, and how long to look
    private const int Patience = AudioEngine.Rate * 4, Margin = 96;
    private double _readAt;

    private readonly float[] _heard = new float[Size];
    private long _heardWrite;
    private long _anchorFrame, _anchorTime;     // which frame was sung at which moment
    private int _anchorVersion;
    private readonly AutoResetEvent _heardReady = new(false), _change = new(false);

    private readonly Thread _capture, _listen;
    private volatile bool _stop, _enabled, _reopen;
    private volatile string? _device;
    private volatile float _peak;
    private volatile int _period = 480;
    private volatile bool _newStream;
    private readonly float[] _power = new float[64];
    private readonly MicWatch _watch = new();

    public Action<VoiceFrame, long>? Voice;
    /// <summary>Name of the state: off, on, silent (open, but nothing at all comes in), none (no microphone), denied (Windows privacy setting), busy.</summary>
    public event Action<string>? StateChanged;
    public string State { get; private set; } = "off";
    /// <summary>Windows id of the microphone in use.</summary>
    public string DeviceId => _id;
    private volatile string _id = "";
    public int WantedPeriod { get; set; } = 240;
    /// <summary>When the first sample of the last <see cref="Read"/> was sung; 0 = nothing was read. Audio thread only.</summary>
    public double ReadAt => _readAt;
    public volatile float FloorDb = -52;
    /// <summary>For tests: a voice file that is read in step with the song instead of a real microphone.</summary>
    public (float[] Voice, Func<long, double?> Position)? Simulated { get; set; }

    public MicInput()
    {
        _capture = new Thread(CaptureLoop) { IsBackground = true, Name = "mic", Priority = ThreadPriority.Highest };
        _capture.SetApartmentState(ApartmentState.MTA);
        _listen = new Thread(ListenLoop) { IsBackground = true, Name = "pitch", Priority = ThreadPriority.AboveNormal };
    }

    public void Start() { _capture.Start(); _listen.Start(); }

    public void Configure(bool enabled, string? device)
    {
        if (enabled == _enabled && device == _device) return;
        _enabled = enabled;
        _device = device;
        Reopen();
    }

    public void Reopen() { _reopen = true; _change.Set(); }

    /// <summary>Loudest sample since the last call, 0..1.</summary>
    public float TakePeak() { var p = _peak; _peak = 0; return p; }

    private void Set(string state)
    {
        if (State == state) return;
        State = state;
        StateChanged?.Invoke(state);
    }

    // ---------------------------------------------------------------- capture

    private void CaptureLoop()
    {
        using var _ = new ProAudioThread("Pro Audio");
        var step = MicWatch.Step.Stay;
        while (!_stop)
        {
            if (_reopen) step = MicWatch.Step.Stay;
            _reopen = false;
            if (!_enabled) { Set("off"); _change.WaitOne(); continue; }
            try
            {
                if (Simulated is { } sim) { Set("on"); Simulate(sim.Voice, sim.Position); continue; }
                var s = WasapiStream.Open(_device, false, WantedPeriod, step != MicWatch.Step.OpenPlain);
                try
                {
                    if (s.Raw && _watch.NeedsPlain(s.DeviceId)) { s.Dispose(); s = WasapiStream.Open(_device, false, WantedPeriod, false); }
                    _period = s.PeriodFrames;
                    _newStream = true;
                    if (_id != s.DeviceId) { _id = s.DeviceId; Array.Clear(_power); State = "opening"; } // so that the new name is told
                    WasapiStream.Check("Start", s.Client.Start());
                    _watch.Opened(s.DeviceId, s.Raw, step);
                    if (!_watch.Silent) Set("on");
                    Log.Write($"mic open: {s.Channels} channels, period {s.PeriodFrames}, buffer {s.BufferFrames}, {(s.Raw ? "raw" : "with effects")}");
                    step = Run(s);
                }
                finally { s.Dispose(); }
            }
            catch (Exception e) when (e is AudioDeviceException or COMException or InvalidCastException)
            {
                Log.Write($"mic: {e.Message}");
                step = MicWatch.Step.Stay;
                Set(Fault(e));
                _change.WaitOne(2500);
            }
        }
    }

    internal static string Fault(Exception e) => e.HResult switch
    {
        unchecked((int)0x80070005) => "denied",
        unchecked((int)0x8889000A) => "busy",
        _ => "none",
    };

    /// <returns>How to open the microphone the next time.</returns>
    private unsafe MicWatch.Step Run(WasapiStream s)
    {
        var mono = new float[4096];
        var silentRounds = 0;
        while (!_stop && !_reopen)
        {
            if (!s.Ready.WaitOne(500) && ++silentRounds > 6) throw new AudioDeviceException("Microphone went quiet", unchecked((int)0x88890004));
            while (true)
            {
                WasapiStream.Check("GetNextPacketSize", s.Capture!.GetNextPacketSize(out var next));
                if (next == 0) break;
                WasapiStream.Check("GetBuffer", s.Capture.GetBuffer(out var data, out var frames, out var flags, out _, out var qpc));
                silentRounds = 0;
                var n = (int)Math.Min(frames, mono.Length);
                Mono((float*)data, n, s.Channels, (flags & 2) != 0, mono);
                s.Capture.ReleaseBuffer(frames);
                var peak = Push(mono.AsSpan(0, n), (flags & 4) == 0 ? (long)qpc : AudioEngine.Now());
                var step = _watch.Hear(peak, n);
                if (step != MicWatch.Step.Stay) return step;
                Set(_watch.Silent ? "silent" : "on");
            }
        }
        return MicWatch.Step.Stay;
    }

    /// <summary>Many microphones arrive on one side of a stereo pair, or on one of many inputs: use those that carry the voice.</summary>
    private unsafe void Mono(float* x, int n, int channels, bool silent, float[] mono)
    {
        if (silent) { Array.Clear(mono, 0, n); return; }
        if (channels == 1) { for (var i = 0; i < n; i++) mono[i] = x[i]; return; }
        var used = Math.Min(channels, _power.Length);
        var top = 0f;
        for (var c = 0; c < used; c++)
        {
            var sum = 0f;
            for (var i = 0; i < n; i++) sum += x[i * channels + c] * x[i * channels + c];
            _power[c] += (sum / Math.Max(1, n) - _power[c]) * 0.02f;
            if (!float.IsFinite(_power[c])) _power[c] = 0;
            top = Math.Max(top, _power[c]);
        }
        Array.Clear(mono, 0, n);
        var count = 0;
        for (var c = 0; c < used; c++)
        {
            if (_power[c] * 50 < top) continue;
            count++;
            for (var i = 0; i < n; i++) mono[i] += x[i * channels + c];
        }
        if (count > 1) for (var i = 0; i < n; i++) mono[i] /= count;
    }

    /// <returns>The loudest sample of this piece.</returns>
    private float Push(ReadOnlySpan<float> x, long time)
    {
        var w = _write;
        var h = _heardWrite;
        var peak = 0f;
        for (var i = 0; i < x.Length; i++)
        {
            var v = float.IsFinite(x[i]) ? x[i] : 0;
            _ring[(int)(w + i) & (Size - 1)] = v;
            _heard[(int)(h + i) & (Size - 1)] = v;
            var a = MathF.Abs(v);
            if (a > peak) peak = a;
        }
        if (peak > _peak) _peak = peak;
        Volatile.Write(ref _write, w + x.Length);
        Interlocked.Increment(ref _anchorVersion);
        Volatile.Write(ref _anchorFrame, h);
        Volatile.Write(ref _anchorTime, time);
        Interlocked.Increment(ref _anchorVersion);
        Volatile.Write(ref _heardWrite, h + x.Length);
        _heardReady.Set();
        return peak;
    }

    private void Simulate(float[] voice, Func<long, double?> position)
    {
        var buf = new float[480];
        var next = AudioEngine.Now();
        while (!_stop && !_reopen)
        {
            next += 100_000;
            var wait = (int)((next - AudioEngine.Now()) / 10_000);
            if (wait > 0) Thread.Sleep(wait);
            var at = next - 100_000;
            Array.Clear(buf);
            if (position(at) is { } t)
            {
                var from = (long)(t * AudioEngine.Rate);
                for (var i = 0; i < buf.Length; i++) if (from + i >= 0 && from + i < voice.Length) buf[i] = voice[from + i];
            }
            Push(buf, at);
        }
    }

    // ---------------------------------------------------------------- to the speakers

    /// <summary>
    /// Called by the audio thread. The microphone and the speakers run on different clocks, so the reading
    /// speed follows the filling of the buffer by a fraction of a percent. What is kept in reserve is delay that
    /// the singer hears, so it shrinks to what this PC really needs, and grows again when the sound broke off.
    /// </summary>
    /// <returns>False when there is nothing to hear.</returns>
    public bool Read(Span<float> output)
    {
        output.Clear();
        _readAt = 0;
        if (_newStream || _reserve < 0) { _newStream = false; _reserve = _period * 0.6; _patience = Patience; Look(); }
        var w = Volatile.Read(ref _write);
        var fill = w - _read;
        var target = output.Length + Margin + _reserve;
        if (!_primed)
        {
            if (!_enabled || fill < target && w - _read < Size / 2 && w < target) return false;
            _read = Math.Max(0, w - target);
            _fill = target;
            _primed = true;
            _fade = 0;
            fill = w - _read;
        }
        if (fill > target + AudioEngine.Rate * 0.05) { _read = w - target; _fill = target; fill = target; _fade = 0; }
        _fill += (fill - _fill) * 0.04;
        var ratio = 1 + Math.Clamp((_fill - target) / AudioEngine.Rate * 0.8, -0.005, 0.005);
        if (fill < output.Length * ratio + 4)
        {
            // the microphone stopped or came late: start again with a little more reserve
            _primed = false;
            _reserve = Math.Min(_period * 0.6 + 960, _reserve + 96);
            _patience = Math.Min(AudioEngine.Rate * 240, _patience * 2);
            Look();
            _read = w;
            return false;
        }
        _spare = Math.Min(_spare, fill - output.Length);
        if ((_calm += output.Length) > _patience)
        {
            if (_spare > Margin + 24) _reserve = Math.Max(0, _reserve - (_spare - Margin) * 0.5);
            Look();
        }
        _readAt = SungAt(_read);
        for (var i = 0; i < output.Length; i++)
        {
            var k = (long)_read;
            var f = (float)(_read - k);
            float a = _ring[(int)(k - 1) & (Size - 1)], b = _ring[(int)k & (Size - 1)], c = _ring[(int)(k + 1) & (Size - 1)], d = _ring[(int)(k + 2) & (Size - 1)];
            var c1 = 0.5f * (c - a);
            var c2 = a - 2.5f * b + 2 * c - 0.5f * d;
            var c3 = 0.5f * (d - a) + 1.5f * (b - c);
            _fade = Math.Min(1, _fade + 0.004f);
            output[i] = (((c3 * f + c2) * f + c1) * f + b) * _fade;
            _read += ratio;
        }
        return true;
    }

    private void Look() { _spare = double.MaxValue; _calm = 0; }

    /// <summary>The moment a frame was sung.</summary>
    private double SungAt(double position)
    {
        long frame, time;
        int v;
        do { v = Volatile.Read(ref _anchorVersion); frame = Volatile.Read(ref _anchorFrame); time = Volatile.Read(ref _anchorTime); }
        while ((v & 1) != 0 || v != Volatile.Read(ref _anchorVersion));
        return time + (position - frame) * 10_000_000 / AudioEngine.Rate;
    }

    // ---------------------------------------------------------------- to the pitch tracker

    private void ListenLoop()
    {
        var tracker = new PitchTracker(AudioEngine.Rate);
        var chunk = new float[480];
        long at = 0;
        void Frame(VoiceFrame f)
        {
            Voice?.Invoke(f, (long)SungAt(f.Position));
        }
        Action<VoiceFrame> onFrame = Frame;
        while (!_stop)
        {
            _heardReady.WaitOne(500);
            var w = Volatile.Read(ref _heardWrite);
            if (w - at > Size * 3 / 4)
            {
                // far behind (the PC was asleep): the tracker counts samples, so start both counts again together
                Interlocked.Exchange(ref _heardWrite, _heardWrite);
                for (; at < w - 480; at += 480) { Array.Clear(chunk); tracker.Process(chunk, static _ => { }); }
            }
            tracker.FloorDb = FloorDb;
            while (w - at >= chunk.Length)
            {
                for (var i = 0; i < chunk.Length; i++) chunk[i] = _heard[(int)(at + i) & (Size - 1)];
                at += chunk.Length;
                try { tracker.Process(chunk, onFrame); }
                catch (Exception e) { Log.Error("voice", e); }
            }
        }
    }

    public void Dispose()
    {
        _stop = true;
        _change.Set();
        _heardReady.Set();
        if (_capture.IsAlive) _capture.Join(1500);
        if (_listen.IsAlive) _listen.Join(1000);
    }
}

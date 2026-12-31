using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using KaraokeX.Core.Dsp;
using KaraokeX.Core.Formats;
using KaraokeX.Core.Play;
using KaraokeX.Core.Synth;

namespace KaraokeX.App.Audio;

/// <summary>
/// Everything that sounds. A worker thread renders the music a tenth of a second ahead into a ring; the
/// output thread only copies from it and adds microphone and effects, so a busy moment elsewhere in the
/// program cannot be heard. When a device disappears the engine keeps time by itself and reconnects.
/// </summary>
internal sealed class AudioEngine : IDisposable
{
    public const int Rate = 48000;
    private const int Block = Synthesizer.BlockSize;
    private const int RingBlocks = 512, RingFrames = RingBlocks * Block, RingMask = RingFrames - 1;
    private const int Lead = Block * 75; // 100 ms

    private readonly float[] _ringL = new float[RingFrames], _ringR = new float[RingFrames];
    private readonly double[] _times = new double[RingBlocks], _speeds = new double[RingBlocks];
    private long _write, _read, _skip, _endAt = long.MaxValue;

    private readonly Lock _gate = new();      // whoever holds it may touch the source, the sequencer and the synthesizer
    private readonly Sequencer _sequencer;
    private ISoundSource? _source;
    private readonly AutoResetEvent _wake = new(false), _reopen = new(false);
    private readonly Thread _music, _output;
    private volatile bool _stop, _playing, _ended, _endSent, _reopenAsked;
    private volatile bool _finished;            // a recording: it already went through the equalizer and the volume
    private volatile string? _device;
    private string? _wantedDevice;
    private int _wantedPeriod = 240;
    private readonly bool _noDevice;

    // where the listener is: written by the output thread, read by everybody
    private struct Snapshot { public long At; public double Time, Speed; }
    private const int Snaps = 256;
    private readonly Snapshot[] _snaps = new Snapshot[Snaps];
    private long _snapCount;
    private struct Piece { public long Device, Ring; public int Count, Moved; }
    private readonly Piece[] _pieces = new Piece[128];
    private long _pieceCount, _deviceFrames;

    private readonly float[] _l = new float[4096], _r = new float[4096], _mic = new float[4096];
    private readonly Equalizer _eq = new(Rate);
    private readonly Limiter _limiter = new(Rate);
    private readonly float[] _backingL = new float[4096], _backingR = new float[4096];
    private readonly Limiter _backingLimiter = new(Rate);
    private float _playGain, _musicGain, _masterGain;
    private bool _jumping;

    private struct Sound { public Clip? Clip; public int At; public float Gain; }
    private readonly Sound[] _sounds = new Sound[24];
    private readonly ConcurrentQueue<(Clip Clip, float Gain)> _newSounds = new();
    private volatile bool _hushSounds;

    public Synthesizer Synth { get; }
    public MicInput Mic { get; } = new();
    public MicChain MicFx { get; } = new(Rate);
    public Recorder Recorder { get; } = new();
    /// <summary>Set while a broadcast runs: it gets the same sound as the recorder.</summary>
    public volatile Air.AirSound? Air;
    private int _fill, _ahead;                  // samples that are still heard before the next one

    public volatile float MusicVolume = 1, MasterVolume = 1, EffectVolume = 0.8f;
    public volatile bool MicToSpeakers = true;
    /// <summary>Extra delay of the speakers (TV, Bluetooth) in seconds, set by the user.</summary>
    public volatile float ExtraDelay;
    public volatile int Period = 240;
    public int Glitches { get; private set; }
    /// <summary>Milliseconds from the microphone to the speakers, as the sound card reports them; 0 = not known.</summary>
    public float VoiceDelay { get; private set; }
    private int _reserve;                       // periods kept ready beyond the shortest buffer, after dropouts
    private int _calmSeconds = 60;              // quiet time before the buffer gets shorter again
    private double _sungAt;                     // when the first sample of the last piece was sung
    private int _lastPiece;
    private long _startedAt;
    public string OutputState { get; private set; } = "starting";
    public string OutputDeviceId { get; private set; } = "";
    private volatile float _peak;

    /// <summary>The song played to its end. Raised on the music thread.</summary>
    public event Action? Ended;
    /// <summary>on, none. Raised on the output thread.</summary>
    public event Action<string>? OutputChanged;

    public AudioEngine(SoundBank bank, bool noDevice = false)
    {
        _noDevice = noDevice;
        Synth = new Synthesizer(Rate, bank);
        _sequencer = new Sequencer(Synth);
        _music = new Thread(MusicLoop) { IsBackground = true, Name = "music", Priority = ThreadPriority.Highest };
        _output = new Thread(OutputLoop) { IsBackground = true, Name = "output", Priority = ThreadPriority.Highest };
        _output.SetApartmentState(ApartmentState.MTA);
    }

    /// <summary>Now, in the 100-nanosecond units Windows audio uses.</summary>
    public static long Now() => (long)(Stopwatch.GetTimestamp() * (10_000_000.0 / Stopwatch.Frequency));

    public void Start() { _startedAt = Now(); _music.Start(); _output.Start(); Mic.Start(); }

    // ---------------------------------------------------------------- control (any thread)

    public bool Playing => _playing;
    public bool Loaded { get { lock (_gate) return _source is not null; } }

    /// <summary>Makes a song ready at its beginning, paused.</summary>
    public SongSource LoadSong(PreparedSong song, float level, float speed)
    {
        lock (_gate)
        {
            var s = new SongSource(_sequencer) { Level = level };
            _sequencer.Load(song.Midi);
            _sequencer.TempoRatio = speed;
            Synth.GuideChannel = song.MelodyChannel;
            foreach (var m in Synth.Mixer) { m.Volume = m.Reverb = m.Chorus = 1; m.Pan = 0; m.Mute = m.Solo = false; m.LockProgram = -1; }
            Replace(s);
            _finished = false;
            return s;
        }
    }

    public double LoadRecording(string path)
    {
        var s = new RecordingSource(path);
        lock (_gate) { _sequencer.Load(null); Replace(s); _finished = true; }
        return s.Duration;
    }

    private void Replace(ISoundSource? s)
    {
        _source?.Dispose();
        _source = s;
        _playing = false;
        _ended = _endSent = false;
        Interlocked.Exchange(ref _endAt, long.MaxValue);
        Interlocked.Exchange(ref _skip, _write);
        _wake.Set();
    }

    public void Unload() { lock (_gate) { _sequencer.Load(null); Replace(null); } }

    public void Play() { if (!_ended) _playing = true; _wake.Set(); }
    public void Pause() => _playing = false;

    public void Seek(double time)
    {
        lock (_gate)
        {
            if (_source is null) return;
            _source.Seek(Math.Max(0, time));
            _ended = _endSent = false;
            Interlocked.Exchange(ref _endAt, long.MaxValue);
            Interlocked.Exchange(ref _skip, _write);
        }
        _wake.Set();
    }

    public float Speed { get => _sequencer.TempoRatio; set => _sequencer.TempoRatio = Math.Clamp(value, 0.4f, 2f); }

    public void SetBank(SoundBank bank) { lock (_gate) Synth.SetBank(bank); }
    public void SetEqualizer(ReadOnlySpan<float> db) => _eq.Set(db);

    public void PlaySound(Clip clip, float gain = 1) { if (_newSounds.Count < 32) _newSounds.Enqueue((clip, gain)); }
    public void StopSounds() => _hushSounds = true;

    public void UseDevice(string? id, int period)
    {
        // compared with what was asked for last time: the engine itself may have moved on to another device
        // or to a longer period, and that must survive an unrelated change of settings
        if (id == _wantedDevice && period == _wantedPeriod) return;
        _wantedDevice = _device = id;
        _wantedPeriod = Period = period;
        _reserve = 0;
        _calmSeconds = 60;
        Reopen();
    }

    public void Reopen() { _reopenAsked = true; _reopen.Set(); }

    public float TakePeak() { var p = _peak; _peak = 0; return p; }
    public float LimiterGain => (MicToSpeakers ? _limiter : _backingLimiter).Reduction;

    // ---------------------------------------------------------------- position

    /// <summary>What part of the song the listener hears at a moment.</summary>
    public (double Time, double Speed) PositionAt(long at)
    {
        at -= (long)(ExtraDelay * 1e7);
        var n = Volatile.Read(ref _snapCount);
        if (n == 0) return (0, 0);
        var s = _snaps[(n - 1) & (Snaps - 1)];
        for (var i = 1; i < 200 && i <= n; i++)
        {
            s = _snaps[(n - i) & (Snaps - 1)];
            if (s.At <= at) break;
        }
        return (Math.Max(0, s.Time + (at - s.At) / 1e7 * s.Speed), s.Speed);
    }

    private double TimeOf(long ring, out double speed)
    {
        var b = (int)(ring / Block) & (RingBlocks - 1);
        speed = _speeds[b];
        return _times[b] + ring % Block / (double)Rate * speed;
    }

    /// <summary>Finds the song time that belongs to the frame the device is playing right now.</summary>
    private void Publish(double devicePosition, long at)
    {
        var s = new Snapshot { At = at };
        var found = false;
        for (var i = 1; i <= _pieces.Length && i <= _pieceCount; i++)
        {
            ref var p = ref _pieces[(_pieceCount - i) & (_pieces.Length - 1)];
            if (p.Device > devicePosition && i < _pieceCount) continue;
            var inside = Math.Clamp(devicePosition - p.Device, 0, p.Count);
            var moved = p.Moved == p.Count ? inside : inside * p.Moved / Math.Max(1, p.Count);
            s.Time = TimeOf(p.Ring + (long)moved, out var speed);
            s.Speed = p.Moved > 0 ? speed : 0;
            found = true;
            break;
        }
        if (!found) return;
        _snaps[_snapCount & (Snaps - 1)] = s;
        Volatile.Write(ref _snapCount, _snapCount + 1);
    }

    // ---------------------------------------------------------------- music thread

    private void MusicLoop()
    {
        using var _ = new ProAudioThread("Audio");
        float[] l = new float[Block], r = new float[Block];
        while (!_stop)
        {
            _wake.WaitOne(20);
            try
            {
                while (!_stop)
                {
                    lock (_gate)
                    {
                        if (_source is null || _endAt != long.MaxValue) break;
                        var from = Math.Max(Volatile.Read(ref _read), Volatile.Read(ref _skip));
                        if (_write - from >= Lead) break;
                        var b = (int)(_write / Block) & (RingBlocks - 1);
                        _times[b] = _source.Time;
                        _speeds[b] = _source.Speed;
                        _source.Render(l, r);
                        l.CopyTo(_ringL, _write & RingMask);
                        r.CopyTo(_ringR, _write & RingMask);
                        Volatile.Write(ref _write, _write + Block);
                        if (_source.Finished) Interlocked.Exchange(ref _endAt, _write);
                    }
                }
            }
            catch (Exception e) when (e is IOException or ObjectDisposedException) { Log.Error("music", e); lock (_gate) Interlocked.Exchange(ref _endAt, _write); }
            if (_ended && !_endSent) { _endSent = true; Ended?.Invoke(); }
        }
    }

    // ---------------------------------------------------------------- output thread

    private void OutputLoop()
    {
        using var _ = new ProAudioThread("Pro Audio");
        while (!_stop)
        {
            _reopenAsked = false;
            if (!_noDevice)
            {
                try
                {
                    using var s = WasapiStream.Open(_device, true, Period, false);
                    OutputDeviceId = s.DeviceId;
                    Log.Write($"speakers open: {s.Channels} channels, period {s.PeriodFrames}, buffer {s.BufferFrames}");
                    Run(s);
                    continue;
                }
                catch (Exception e) when (e is AudioDeviceException or COMException or InvalidCastException) { Log.Write($"speakers: {e.Message}"); }
                if (_stop) break;
                // the chosen device is gone: Windows' default is better than silence
                if (_device is not null && !_reopenAsked) { _device = null; continue; }
            }
            RunWithoutDevice(_noDevice ? Timeout.Infinite : 1500);
        }
    }

    private void State(string s) { if (OutputState == s) return; OutputState = s; OutputChanged?.Invoke(s); }

    private unsafe void Run(WasapiStream s)
    {
        _deviceFrames = 0;
        _pieceCount = 0;
        // a period is taken from the buffer all at once: ten milliseconds ready at that moment is the shortest that is safe
        var shortest = Period >= 480 ? 3 : s.Fast ? (479 + s.PeriodFrames) / s.PeriodFrames : 2;
        int Wanted() => Math.Min(s.BufferFrames, s.PeriodFrames * (shortest + _reserve));
        var fill = _fill = Wanted();
        VoiceDelay = 0;
        Fill(s, fill);
        WasapiStream.Check("Start", s.Client.Start());
        State("on");
        int quiet = 0, late = 0, told = 0;
        long checkedAt = Now(), wokeAt = checkedAt, brokeAt = checkedAt;
        var toldDelay = 0f;
        while (!_stop && !_reopenAsked)
        {
            if (!s.Ready.WaitOne(300)) { if (++quiet > 6) throw new AudioDeviceException("Speakers stopped", unchecked((int)0x88890004)); }
            else quiet = 0;
            WasapiStream.Check("GetCurrentPadding", s.Client.GetCurrentPadding(out var padding));
            var woke = Now();
            // an empty buffer alone is no dropout: the next period is only due later
            if (padding == 0 && _deviceFrames > Rate && woke - wokeAt > (fill + s.PeriodFrames) * 9_700_000L / Rate)
            {
                brokeAt = woke;
                late++;
                Glitches++;
                if (told++ < 20) { var ms = (woke - wokeAt) / 10000.0; ThreadPool.QueueUserWorkItem(_ => Log.Write($"dropout: {ms:0.0} ms since the last visit")); }
            }
            wokeAt = woke;
            if (fill > padding) Fill(s, fill - (int)padding);
            WasapiStream.Check("GetPosition", s.Clock!.GetPosition(out var pos, out var qpc));
            var playing = pos / (double)s.ClockFrequency * Rate;
            Publish(playing, (long)qpc);
            if (_sungAt > 0 && MicToSpeakers)
            {
                var ms = (float)((qpc + (_deviceFrames - _lastPiece + _limiter.Latency - playing) * 1e7 / Rate - _sungAt) / 1e4);
                VoiceDelay = VoiceDelay <= 0 ? ms : VoiceDelay + (ms - VoiceDelay) * 0.01f;
            }
            else VoiceDelay = 0;
            if (Now() - checkedAt > 100_000_000)
            {
                // a few dropouts in ten seconds: keep more ready. Every bit of it delays the voice, so it goes back after a quiet time
                // while the program starts and reads its library the PC is busy; that says nothing about singing
                if (Now() - _startedAt < 200_000_000) late = 0;
                if (late > 1 && Period < 480)
                {
                    _calmSeconds = Math.Min(1920, _calmSeconds * 2);
                    _reserve++;
                    if (Wanted() > fill) { fill = _fill = Wanted(); Log.Write($"{late} dropouts, {fill} frames ready from now on"); }
                    else if (late > 3) { Log.Write($"{late} dropouts, longer buffer from now on"); Period = 480; return; }
                    else _reserve--;
                }
                else if (late == 0 && Now() - brokeAt > _calmSeconds * 10_000_000L)
                {
                    brokeAt = Now();
                    if (_reserve > 0 && Period < 480) { _reserve--; fill = _fill = Wanted(); Log.Write($"no dropouts, back to {fill} frames"); }
                    // another stream has to be opened for this one, which can be heard: never in the middle of a song
                    else if (Period != _wantedPeriod && !_playing) { Log.Write("no dropouts, back to the short buffer"); _reserve = 0; Period = _wantedPeriod; return; }
                }
                late = 0;
                checkedAt = Now();
                if (VoiceDelay > 0 && MathF.Abs(VoiceDelay - toldDelay) > 3) { toldDelay = VoiceDelay; var d = toldDelay; ThreadPool.QueueUserWorkItem(_ => Log.Write($"voice delay: {d:0.0} ms")); }
            }
        }
    }

    private unsafe void Fill(WasapiStream s, int frames)
    {
        while (frames > 0)
        {
            var n = Math.Min(frames, _l.Length);
            WasapiStream.Check("GetBuffer", s.Render!.GetBuffer((uint)n, out var data));
            _ahead = _fill - frames;
            Mix(_l.AsSpan(0, n), _r.AsSpan(0, n));
            var x = (float*)data;
            var ch = s.Channels;
            if (ch == 1) for (var i = 0; i < n; i++) x[i] = (_l[i] + _r[i]) * 0.5f;
            else
                for (var i = 0; i < n; i++)
                {
                    x[i * ch] = _l[i];
                    x[i * ch + 1] = _r[i];
                    for (var c = 2; c < ch; c++) x[i * ch + c] = 0;
                }
            WasapiStream.Check("ReleaseBuffer", s.Render.ReleaseBuffer((uint)n, 0));
            frames -= n;
        }
    }

    /// <summary>Keeps the song running without a sound card, until one appears or the time is up.</summary>
    private void RunWithoutDevice(int milliseconds)
    {
        _deviceFrames = 0;
        _pieceCount = 0;
        State("none");
        var start = Now();
        while (!_stop && !_reopenAsked)
        {
            var now = Now();
            if (milliseconds != Timeout.Infinite && now - start > milliseconds * 10_000L) return;
            var due = (now - start) * Rate / 10_000_000 + 960;
            while (_deviceFrames < due) { _ahead = (int)(_deviceFrames - due) + 960; Mix(_l.AsSpan(0, 480), _r.AsSpan(0, 480)); }
            Publish((now - start) * (double)Rate / 10_000_000, now);
            _reopen.WaitOne(8);
        }
    }

    /// <summary>The next piece of finished sound.</summary>
    private void Mix(Span<float> l, Span<float> r)
    {
        var n = l.Length;
        l.Clear();
        r.Clear();
        var before = Math.Max(_read, 0);
        Music(l, r);
        ref var piece = ref _pieces[_pieceCount & (_pieces.Length - 1)];
        piece = new Piece { Device = _deviceFrames, Count = n, Ring = _read < before + n && _read >= before ? before : Math.Max(before, _read - n), Moved = (int)Math.Clamp(_read - before, 0, n) };
        if (_read - before > n) piece.Moved = n; // a jump happened inside this piece
        _pieceCount++;
        _deviceFrames += n;

        var finished = _finished;
        if (!finished) _eq.Process(l, r);
        var mv = finished ? 1 : MusicVolume;
        for (var i = 0; i < n; i++) { _musicGain += (mv - _musicGain) * 0.002f; l[i] *= _musicGain; r[i] *= _musicGain; }

        Effects(l, r);

        // Keep both look-ahead limiters in step so switching the monitor never replays an old block.
        var backingL = _backingL.AsSpan(0, n);
        var backingR = _backingR.AsSpan(0, n);
        l.CopyTo(backingL);
        r.CopyTo(backingR);
        _backingLimiter.Process(backingL, backingR);

        var mic = _mic.AsSpan(0, n);
        var heard = Mic.Read(mic);
        _sungAt = heard ? Mic.ReadAt : 0;
        _lastPiece = n;
        // the echo must ring out even after the microphone is switched off
        MicFx.Process(mic, l, r);
        _limiter.Process(l, r);
        Recorder.Add(l, r);
        Air?.Add(l, r, Now() + _ahead * 10_000_000L / Rate + (long)(ExtraDelay * 1e7));

        // An external mixer supplies the voice in the room. The recording and broadcast still need it.
        if (!MicToSpeakers)
        {
            backingL.CopyTo(l);
            backingR.CopyTo(r);
        }

        var master = MasterVolume;
        var peak = _peak;
        for (var i = 0; i < n; i++)
        {
            _masterGain += (master - _masterGain) * 0.002f;
            l[i] *= _masterGain;
            r[i] *= _masterGain;
            var a = MathF.Max(MathF.Abs(l[i]), MathF.Abs(r[i]));
            if (a > peak) peak = a;
        }
        _peak = peak;
        _wake.Set();
    }

    private void Music(Span<float> l, Span<float> r)
    {
        const float fade = 1f / (0.010f * Rate);
        var write = Volatile.Read(ref _write);
        var skip = Volatile.Read(ref _skip);
        var end = Volatile.Read(ref _endAt);
        for (var i = 0; i < l.Length; i++)
        {
            if (skip > _read && !_jumping)
            {
                // fade the old place out, then jump
                if (_playGain <= 0 || _read >= write) _read = skip; else _jumping = true;
            }
            var target = _playing && !_jumping ? 1f : 0f;
            _playGain = target > _playGain ? Math.Min(1, _playGain + fade) : target < _playGain ? Math.Max(0, _playGain - fade) : _playGain;
            if (_jumping && (_playGain <= 0 || _read >= skip)) { _read = Math.Max(_read, skip); _jumping = false; }
            if (_playGain <= 0 && !_playing) return;
            if (_read >= write || _read >= end)
            {
                if (_read >= end && !_ended && _playing) { _ended = true; _playing = false; }
                return;
            }
            var k = (int)_read & RingMask;
            l[i] = _ringL[k] * _playGain;
            r[i] = _ringR[k] * _playGain;
            Volatile.Write(ref _read, _read + 1);
        }
    }

    private void Effects(Span<float> l, Span<float> r)
    {
        if (_hushSounds) { _hushSounds = false; Array.Clear(_sounds); }
        while (_newSounds.TryDequeue(out var add))
        {
            var slot = 0;
            for (var i = 0; i < _sounds.Length; i++)
            {
                if (_sounds[i].Clip is null) { slot = i; break; }
                if (_sounds[i].At > _sounds[slot].At) slot = i; // all busy: replace the one that has played longest
            }
            _sounds[slot] = new Sound { Clip = add.Clip, Gain = add.Gain };
        }
        for (var s = 0; s < _sounds.Length; s++)
        {
            ref var x = ref _sounds[s];
            if (x.Clip is not { } clip) continue;
            var n = Math.Min(l.Length, clip.Length - x.At);
            var g = x.Gain * EffectVolume;
            for (var i = 0; i < n; i++) { l[i] += clip.Left[x.At + i] * g; r[i] += clip.Right[x.At + i] * g; }
            x.At += n;
            if (x.At >= clip.Length) x.Clip = null;
        }
    }

    public void Dispose()
    {
        _stop = true;
        _wake.Set();
        _reopen.Set();
        Mic.Dispose();
        if (_output.IsAlive) _output.Join(1500);
        if (_music.IsAlive) _music.Join(1500);
        Recorder.Dispose();
        lock (_gate) { _source?.Dispose(); _source = null; }
        Synth.Dispose();
    }
}

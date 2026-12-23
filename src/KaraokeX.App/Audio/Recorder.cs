using KaraokeX.Core.Play;

namespace KaraokeX.App.Audio;

/// <summary>Takes the finished sound from the audio thread and writes it to a WAV file on its own thread.</summary>
internal sealed class Recorder : IDisposable
{
    private const int Size = 1 << 17; // 2.7 seconds
    private readonly float[] _l = new float[Size], _r = new float[Size];
    private readonly Thread _thread;
    private readonly AutoResetEvent _wake = new(false);
    private readonly Lock _gate = new();
    private long _write, _read;
    private volatile bool _on, _stop;
    private WavWriter? _file;

    public string? File { get; private set; }
    /// <summary>True while the song is paused: nothing is written, so the recording has no gaps.</summary>
    public volatile bool Hold;

    public Recorder()
    {
        _thread = new Thread(Loop) { IsBackground = true, Name = "recorder", Priority = ThreadPriority.BelowNormal };
        _thread.Start();
    }

    public bool Start(string path)
    {
        Stop();
        try
        {
            lock (_gate)
            {
                _file = new WavWriter(path, AudioEngine.Rate);
                File = path;
                _read = Volatile.Read(ref _write);
                _on = true;
            }
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("recorder start", e); File = null; return false; }
    }

    /// <summary>Called by the audio thread. Never waits.</summary>
    public void Add(ReadOnlySpan<float> left, ReadOnlySpan<float> right)
    {
        if (!_on || Hold) return;
        var w = _write;
        if (w + left.Length - Volatile.Read(ref _read) > Size) return; // the disk is stuck: lose a piece, never block the sound
        for (var i = 0; i < left.Length; i++) { var k = (int)(w + i) & (Size - 1); _l[k] = left[i]; _r[k] = right[i]; }
        Volatile.Write(ref _write, w + left.Length);
        if ((w >> 13) != ((w + left.Length) >> 13)) _wake.Set();
    }

    private void Loop()
    {
        while (!_stop) { _wake.WaitOne(500); lock (_gate) Drain(); }
    }

    private void Drain()
    {
        if (_file is null) return;
        try
        {
            var w = Volatile.Read(ref _write);
            while (_read < w)
            {
                var at = (int)_read & (Size - 1);
                var n = (int)Math.Min(w - _read, Size - at);
                _file.Write(_l.AsSpan(at, n), _r.AsSpan(at, n));
                Volatile.Write(ref _read, _read + n);
            }
        }
        catch (IOException e)
        {
            Log.Error("recorder write", e); // most likely the disk is full
            _on = false;
            try { _file.Dispose(); } catch (IOException) { }
            _file = null; File = null;
        }
    }

    /// <summary>Closes the file and returns its path, or null when nothing was recorded.</summary>
    public string? Stop()
    {
        lock (_gate)
        {
            _on = false;
            Drain();
            if (_file is null) return null;
            try { _file.Dispose(); } catch (IOException e) { Log.Error("recorder stop", e); }
            _file = null;
            return File;
        }
    }

    public void Dispose() { _stop = true; _wake.Set(); _thread.Join(1000); Stop(); _wake.Dispose(); }
}

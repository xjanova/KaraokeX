using KaraokeX.App.Audio;

namespace KaraokeX.App.Air;

/// <summary>Where one broadcast goes. The key is secret: it is never shown and never logged.</summary>
internal sealed record AirTarget(string Kind, AirServer Server, string Key);

internal sealed record AirFormat(int Width, int Height, int Rate, int Kbps);

/// <summary>A piece of sound or a picture. Time: the clock of the audio engine, 100-nanosecond units.</summary>
internal sealed record AirPacket(bool Picture, long Time, byte[] Body, bool Key, byte[]? Head)
{
    /// <summary>The body as RTMP wants it, made once for all places.</summary>
    public byte[] Message { get; } = Picture ? [(byte)(Key ? 0x17 : 0x27), 1, 0, 0, 0, .. Body] : [0xAF, 1, .. Body];
}

/// <summary>
/// One picture and one sound, sent to several sites at once. The page of the hidden screen makes the pictures, the
/// engine makes the sound; here they are put in order and handed to a line for each site.
/// </summary>
internal sealed class Broadcast : IDisposable
{
    private const long Second = 10_000_000;
    private readonly AudioEngine _engine;
    private readonly AirSound _sound;
    private readonly Lock _gate = new();
    private readonly Queue<AirPacket> _pictures = new(), _sounds = new();
    private readonly Action<string, int> _page;
    private byte[]? _head;
    private long _lastPicture, _askedKey, _slowAt, _easedAt;
    private double _share = 1;

    public AirFormat Format { get; }
    public IReadOnlyList<AirLine> Lines { get; }
    /// <summary>Tick of the last picture, to notice a page that has stopped.</summary>
    public long PictureAt { get; private set; } = Environment.TickCount64;
    public int Kbps => (int)(Format.Kbps * _share);

    /// <param name="changed">The state of a line has changed.</param>
    /// <param name="page">Tells the page: "key" (a whole picture now) or "rate" (kilobits from now on).</param>
    public Broadcast(AudioEngine engine, AirFormat format, IEnumerable<AirTarget> targets, Action changed, Action<string, int> page, Action<Exception> failed)
    {
        _engine = engine;
        Format = format;
        _page = page;
        _easedAt = Environment.TickCount64;
        Lines = [.. targets.Select(t => new AirLine(this, t, changed))];
        _sound = new AirSound((at, body) => Add(new AirPacket(false, at, body, false, null)), failed);
        engine.Air = _sound;
    }

    public void Head(byte[] head) { lock (_gate) _head = head; }

    /// <param name="time">Microseconds of the clock of Windows, as the browser stamps its pictures.</param>
    public void Picture(long time, bool key, byte[] body)
    {
        var now = AudioEngine.Now();
        time *= 10;
        if (Math.Abs(now - time) > 5 * Second) time = now - Second / 25; // a browser with a clock of its own
        AirPacket p;
        lock (_gate)
        {
            if (_head is null) return;
            if (time <= _lastPicture) time = _lastPicture + 10_000;
            _lastPicture = time;
            p = new AirPacket(true, time, body, key, key ? _head : null);
        }
        PictureAt = Environment.TickCount64;
        Add(p);
    }

    /// <summary>Sound and pictures arrive on their own ways; the sites want them in the order of their times.</summary>
    private void Add(AirPacket p)
    {
        lock (_gate)
        {
            (p.Picture ? _pictures : _sounds).Enqueue(p);
            while (true)
            {
                AirPacket next;
                if (_pictures.Count > 0 && _sounds.Count > 0) next = _pictures.Peek().Time <= _sounds.Peek().Time ? _pictures.Dequeue() : _sounds.Dequeue();
                else if (_pictures.Count > 0 && p.Time - _pictures.Peek().Time > Second * 6 / 10) next = _pictures.Dequeue();
                else if (_sounds.Count > 0 && p.Time - _sounds.Peek().Time > Second * 6 / 10) next = _sounds.Dequeue();
                else break;
                foreach (var l in Lines) l.Push(next);
            }
        }
    }

    internal void WantKey()
    {
        var now = Environment.TickCount64;
        if (now - _askedKey < 400) return;
        _askedKey = now;
        _page("key", 0);
    }

    /// <summary>A line cannot take this much: smaller pictures are better than none.</summary>
    internal void TooSlow()
    {
        var now = Environment.TickCount64;
        if (now - _slowAt < 8000) return;
        _slowAt = _easedAt = now;
        _share = Math.Max(0.35, _share * 0.72);
        _page("rate", Kbps);
        Log.Write($"live video: the line is slow, {Kbps} kbit/s from now on");
    }

    /// <summary>Called about once a second.</summary>
    public void Tick()
    {
        var now = Environment.TickCount64;
        if (_share >= 1 || now - _easedAt < 60_000) return;
        _easedAt = now;
        _share = Math.Min(1, _share * 1.18);
        _page("rate", Kbps);
    }

    public void Dispose()
    {
        _engine.Air = null;
        _sound.Dispose();
        // the lines say goodbye, so that the sites end the broadcast now
        Task.WhenAll(Lines.Select(l => l.Stop())).Wait(2500);
    }
}

/// <summary>The way to one site. When it breaks it is built again, while the others go on.</summary>
internal sealed class AirLine
{
    private const long Longest = 30_000_000; // three seconds may wait; more would never be made up for
    private const int GiveUp = 10 * 60_000;

    private readonly Broadcast _all;
    private readonly AirTarget _to;
    private readonly Action _changed;
    private readonly CancellationTokenSource _stop = new();
    private readonly Lock _gate = new();
    private readonly LinkedList<AirPacket> _waiting = new();
    private readonly SemaphoreSlim _there = new(0);
    private readonly Task _task;
    private bool _open, _wantKey;
    private long _sent;

    public string Kind => _to.Kind;
    /// <summary>connecting, live, again (lost, being built again) or failed.</summary>
    public string State { get; private set; } = "connecting";
    public string Fault { get; private set; } = "";
    public long LiveSince { get; private set; }
    public int Dropped { get; private set; }
    public long Sent => Volatile.Read(ref _sent);

    public AirLine(Broadcast all, AirTarget to, Action changed) { _all = all; _to = to; _changed = changed; _task = Task.Run(Run); }

    private void Set(string state, string fault = "")
    {
        if (State == state && Fault == fault) return;
        State = state;
        Fault = fault;
        Log.Write($"live video {_to.Kind}: {state} {fault}".TrimEnd());
        _changed();
    }

    public void Push(AirPacket p)
    {
        lock (_gate)
        {
            if (!_open) return;
            if (_wantKey) { if (p.Picture && !p.Key) return; if (p.Picture) _wantKey = false; }
            if (_waiting.First is { } first && p.Time - first.Value.Time > Longest)
            {
                // the sound goes on; the picture stands still until the next whole one
                for (var n = _waiting.First; n is not null;) { var next = n.Next; if (n.Value.Picture) { _waiting.Remove(n); Dropped++; } n = next; }
                _wantKey = !p.Key;
                _all.TooSlow();
                if (_wantKey) { _all.WantKey(); if (p.Picture) { Dropped++; return; } }
                // not even the sound gets through
                if (_waiting.First is { } old && p.Time - old.Value.Time > 2 * Longest) _waiting.Clear();
            }
            _waiting.AddLast(p);
        }
        _there.Release();
    }

    private async Task<AirPacket> Next(CancellationToken stop)
    {
        while (true)
        {
            lock (_gate) if (_waiting.First is { } n) { _waiting.RemoveFirst(); return n.Value; }
            if (!await _there.WaitAsync(20_000, stop)) throw new AirException("picture", "no pictures to send");
        }
    }

    private async Task Run()
    {
        var stop = _stop.Token;
        int tries = 0, brief = 0;
        var ever = false;
        var good = Environment.TickCount64;
        while (!stop.IsCancellationRequested)
        {
            long since = 0;
            try
            {
                await using var s = await RtmpSession.Open(_to.Server, _to.Key, stop);
                var f = _all.Format;
                await s.Describe(("width", f.Width), ("height", f.Height), ("framerate", f.Rate), ("videocodecid", 7), ("videodatarate", f.Kbps), ("audiocodecid", 10), ("audiodatarate", AirSound.Bitrate / 1000), ("audiosamplerate", AudioEngine.Rate), ("audiosamplesize", 16), ("stereo", true), ("encoder", "KaraokeX"));
                await s.SendSound(0, [0xAF, 0, .. AacEncoder.Head]);
                lock (_gate) { _waiting.Clear(); _open = _wantKey = true; }
                byte[]? head = null;
                long zero = 0;
                uint last = 0;
                for (var asked = Environment.TickCount64; ;)
                {
                    if (head is null) _all.WantKey();
                    var p = await Next(stop);
                    if (head is null && !p.Key) { if (Environment.TickCount64 - asked > 20_000) throw new AirException("picture", "no pictures to send"); continue; }
                    if (since == 0) { since = Environment.TickCount64; zero = p.Time; }
                    var time = (uint)Math.Max(last, (p.Time - zero) / 10_000);
                    last = time;
                    if (p.Key && p.Head != head) { head = p.Head; await s.SendPicture(time, [0x17, 0, 0, 0, 0, .. head!]); }
                    if (p.Picture) await s.SendPicture(time, p.Message); else await s.SendSound(time, p.Message);
                    Interlocked.Add(ref _sent, p.Message.Length);
                    if (State != "live") { LiveSince = LiveSince == 0 ? since : LiveSince; Set("live"); }
                    if (Environment.TickCount64 - since > 10_000) { ever = true; tries = brief = 0; good = Environment.TickCount64; }
                }
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { break; }
            catch (Exception e)
            {
                if (stop.IsCancellationRequested) break;
                if (e is not AirException) Log.Error("live video " + _to.Kind, e);
                var kind = e is AirException a ? a.Kind : "closed";
                Log.Write($"live video {_to.Kind}: {kind}, {e.Message.Replace(_to.Key, "***")}");
                // a site that takes the call and hangs up at once does not know the key
                if (kind == "closed" && !ever) brief++;
                if (!ever && (kind is "refused" or "certificate" || brief >= 3)) { Set("failed", kind == "closed" ? "refused" : kind); return; }
                if (Environment.TickCount64 - good > GiveUp) { Set("failed", kind); return; }
                Set(ever || LiveSince > 0 ? "again" : "connecting", kind);
            }
            finally { lock (_gate) { _open = false; _waiting.Clear(); } }
            try { await Task.Delay(Math.Min(15_000, 1000 << Math.Min(tries++, 4)), stop); } catch (OperationCanceledException) { break; }
        }
    }

    public Task Stop() { _stop.Cancel(); return _task; }
}

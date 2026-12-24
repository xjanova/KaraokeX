using KaraokeX.App.Audio;

namespace KaraokeX.App;

/// <summary>
/// Karaoke as a video. The picture and its sound come from a page of the XMAN Studio site inside the screen; the
/// main screen reports where it is. The microphone goes through the engine as always. There are no notes in a
/// video, so there is no score, key or tempo.
/// </summary>
internal sealed partial class Show
{
    private sealed class Film
    {
        public required string Url { get; init; }
        public required int Uid { get; init; }
        public string Source = "";
        public bool Ready, Moving;
        public double At, Length, Jumped, Seen;
        public long Stamp, Since, JumpEnds;
    }

    private Film? _film;

    private double FilmTime => _film is not { } f ? 0 : f.Moving && _playing ? f.At + Math.Min(1500, Now - f.Stamp) / 1000.0 : f.At;

    private object? FilmState() => _film is not { } f ? null : new { uid = f.Uid, url = f.Url, source = f.Source, ready = f.Ready, at = Math.Round(FilmTime, 2), volume = Options.Silent ? 0 : Math.Round(Math.Clamp(_set.Master * _set.Music, 0, 1), 3) };

    private QueueItem VideoItem(int id)
    {
        if (!_videos.TryGetValue(id, out var s)) throw new UserError("ไม่พบเพลงนี้แล้ว");
        if (_license.Key.Length == 0) throw NeedKey();
        return new QueueItem { Code = Cut(s.Code, 12), Title = Cut(s.Title, 200), Artist = Cut(s.Artist, 200), Video = id };
    }

    private void PlayVideo(QueueItem item)
    {
        Leave();
        Engine.Unload();
        var turn = ++_load;
        _now = item;
        _song = null;
        _recording = null;
        _prepared = null;
        _key = 0;
        _tempo = 1;
        _gifts.Clear();
        _giftPoints = 0;
        _phase = "loading";
        _songMessage = new
        {
            type = "song", video = true, cover = PictureName(_videos.GetValueOrDefault(item.Video)?.Cover), uid = item.Uid, code = item.Code, title = item.Title, artist = item.Artist, singer = item.Singer, avatar = item.Avatar, person = item.Person,
            key = "", bpm = 0, duration = 0, first = 0, last = 0, exact = false, guide = -1, melody = Array.Empty<int>(), lines = Array.Empty<object>(), beats = Array.Empty<int>(), parts = Array.Empty<object>(), chords = Array.Empty<int>(),
        };
        Send(_songMessage);
        SendState();
        Task.Run(() => OpenOnSite(item.Video)).ContinueWith(t => Post(() =>
        {
            if (turn != _load) return;
            if (t.IsCompletedSuccessfully && t.Result.Kind == "video")
            {
                _film = new Film { Url = t.Result.Url, Uid = item.Uid, Since = Now };
                _phase = "singing";
                SendState();
                Shell?.KeepAwake(true);
                return;
            }
            if (t.Exception?.InnerException is { } e and not UserError) Log.Error("video " + item.Code, e);
            FilmFailed(t.Exception?.InnerException is UserError u ? u.Message : $"เปิดวีดีโอ “{item.Title}” ไม่ได้");
        }), TaskScheduler.Default);
    }

    /// <summary>Messages of the screen that shows the film; those of an older film are ignored.</summary>
    private Film? FilmOf(Args a) => _phase == "singing" && _film is { } f && f.Uid == a.Int("uid", -1) ? f : null;

    private object? FilmReady(Args a)
    {
        if (FilmOf(a) is not { } f) return null;
        f.Source = a.Text("source", 12);
        f.Length = Math.Clamp(a.Float("seconds", 0), 0, 36_000);
        if (f.Ready) return null; // the screen was loaded again
        f.Ready = true;
        _playing = true;
        SendState();
        ClockSoon();
        return null;
    }

    private object? FilmMoved(Args a)
    {
        if (FilmOf(a) is not { } f) return null;
        double t = Math.Max(0, a.Float("t", 0)), length = Math.Clamp(a.Float("seconds", 0), 0, 36_000);
        if (Now < f.JumpEnds && Math.Abs(t - f.Jumped) > 2) return null; // still tells the place before the jump
        var moving = a.Bool("playing", false);
        if (t > f.At) f.Seen += Math.Min(2, t - f.At);
        f.At = t;
        f.Stamp = Now;
        if (moving != f.Moving) { f.Moving = moving; ClockSoon(); }
        if (length > 0 && Math.Abs(length - f.Length) > 0.5) { f.Length = length; SendState(); }
        return null;
    }

    private void SeekFilm(Film f, double time)
    {
        time = Math.Clamp(time, 0, Math.Max(0, f.Length - 0.5));
        f.At = f.Jumped = time;
        f.Stamp = Now;
        f.JumpEnds = Now + 2000;
        Send(new { type = "seek", t = (int)(time * 1000) });
        ClockSoon();
    }

    private void FilmPlaying(Film f, bool on)
    {
        if (!f.Ready) return;
        f.At = FilmTime;
        f.Stamp = Now;
        _playing = on;
        SendState();
        ClockSoon();
        Shell?.KeepAwake(on);
    }

    private void FilmFailed(string text)
    {
        Toast(text, "error");
        Stop();
    }

    private void FinishFilm(QueueItem item)
    {
        var (seen, length) = _film is { } f ? (f.Seen, f.Length) : (0, 0);
        Leave();
        var auto = _set.AutoNext && _queue.Count > 0;
        if (seen > Math.Min(60, length / 2)) AudienceCoins();
        _phase = "result";
        _result = new
        {
            type = "result", video = true, code = item.Code, title = item.Title, artist = item.Artist, singer = item.Singer, avatar = item.Avatar, person = item.Person, total = 0, pitch = 0, timing = 0, sustain = 0, vibrato = 0, stars = 0, combo = 0, hit = 0, notes = 0,
            exact = false, sang = false, word = "", coins = 0, rank = 0, top = Ranking(_memory.Tonight(200), null), gifts = Array.Empty<object>(), giftPoints = _giftPoints, recording = false, seconds = auto ? 6 : 0,
        };
        Send(_result);
        SendState();
        if (length > 60 && seen > length * 0.7 && _people.ById(item.Person) is { } p) FilmSung(p);
        if (auto) _nextAt = Now + 6000;
        Shell?.KeepAwake(auto);
    }
}

using KaraokeX.App.Audio;
using KaraokeX.Core.Library;
using KaraokeX.Core.Play;
using KaraokeX.Core.Scoring;
using KaraokeX.Core.Synth;

namespace KaraokeX.App;

internal sealed partial class Show
{
    private sealed record Ready(string Code, PreparedSong Song, float Level, List<Chord> Chords);

    /// <summary>idle, loading, singing, result, listening (to the recording).</summary>
    private volatile string _phase = "idle";
    private volatile bool _playing;
    public bool IsSinging => _playing && _phase == "singing";
    private string _output = "starting", _micState = "off";

    private readonly List<QueueItem> _queue = [];
    private int _uid, _load;
    private QueueItem? _now;
    private PreparedSong? _song;
    private object? _songMessage, _result;
    private int _key;
    private float _tempo = 1;
    private long _nextAt;
    private string? _recording;
    private double _recordingLength;

    private Ready? _prepared;
    private string _preparing = "";
    private readonly Dictionary<string, float> _levels = new(StringComparer.OrdinalIgnoreCase);

    // shared with the thread that listens to the microphone
    private readonly Lock _scoreGate = new();
    private ScoreEngine? _score;
    private double _voiceTime, _jumpedTo = double.NaN;
    private long _jumpEnds;
    private readonly List<int> _frames = new(64), _hits = new(16);
    private float _micLevel = -100;
    private List<float>? _calibrate;

    private readonly Dictionary<string, int> _gifts = [];
    private int _giftPoints;

    public static readonly (string Id, string Name, int Price, string Sound)[] Gifts =
        [("heart", "หัวใจ", 1, "heart"), ("rose", "ดอกกุหลาบ", 5, "flower"), ("garland", "พวงมาลัย", 10, "gift"), ("crown", "มงกุฎ", 50, "crown"),
         ("firework", "พลุ", 80, "firework"), ("rocket", "จรวด", 100, "rocket"), ("elephant", "ช้าง", 200, "elephant"), ("boat", "เรือหางยาว", 500, "boat")];

    // ---------------------------------------------------------------- queue

    private QueueItem Enqueue(string code, string? singer, bool next, bool phone, string? guest = null, int avatar = 0, string mark = "")
    {
        var song = Find(code);
        return Enqueue(new QueueItem { Code = song.Code, Title = song.Title, Artist = song.Artist, Key = song.Key, Phone = phone, Guest = mark }, singer, next, guest, avatar);
    }

    private QueueItem Enqueue(QueueItem item, string? singer, bool next, string? guest = null, int avatar = 0)
    {
        if (_queue.Count >= 300) throw new UserError("คิวเต็มแล้ว ลบบางเพลงออกก่อนนะคะ");
        var who = guest is null ? _set.Singers.FirstOrDefault(s => s.Id == (singer is { Length: > 0 } ? singer : _set.Singer)) : null;
        item.Uid = ++_uid;
        item.Singer = guest ?? who?.Name ?? "";
        item.Avatar = guest is null ? who?.Avatar ?? 0 : avatar;
        if (next) _queue.Insert(0, item); else _queue.Add(item);
        QueueChanged();
        return item;
    }

    private static readonly Song Demo = new() { Code = DemoSong.Code, Title = DemoSong.Title, Artist = DemoSong.Artist, Key = "G", File = "" };

    private Song Find(string code) => code == DemoSong.Code ? Demo : _library is null ? throw new UserError("คลังเพลงยังเปิดไม่เสร็จ รอสักครู่นะคะ") : _library.ByCode(code) ?? throw new UserError("ไม่พบเพลงนี้ในคลัง");

    private void QueueChanged() { TouchMemory(); Send(new { type = "queue", queue = _queue }); Prepare(); }

    /// <summary>Reads the next song in the background, so it starts at once when its turn comes.</summary>
    private void Prepare()
    {
        if (_queue.Count == 0 || _queue[0].Video > 0) return;
        var code = _queue[0].Code;
        if (_prepared?.Code == code || _preparing == code) return;
        // a song may be missing for a while: its drive is unplugged, or the list is still being read
        if ((code == DemoSong.Code ? Demo : _library?.ByCode(code)) is not { } song) return;
        _preparing = code;
        MakeReady(song).ContinueWith(t => Post(() =>
        {
            if (_preparing == code) _preparing = "";
            if (t.IsCompletedSuccessfully) _prepared = t.Result;
        }), TaskScheduler.Default);
    }

    private Task<Ready> MakeReady(Song song)
    {
        var bank = _bank;
        var path = song == Demo ? "" : _library!.FullPath(song);
        float? known = _levels.TryGetValue(song.Code, out var v) ? v : null;
        var level = _set.LevelSongs;
        return Task.Run(() =>
        {
            var s = path.Length == 0 ? PreparedSong.Prepare(DemoSong.Make()) : PreparedSong.Load(path);
            Synthesizer.Warm(bank, SoundSetup.UsedNotes(s.Midi));
            var gain = !level ? 1 : known ?? Loudness.GainFor(s, bank, AudioEngine.Rate);
            Post(() => { if (level && ReferenceEquals(bank, _bank)) _levels[song.Code] = gain; });
            return new Ready(song.Code, s, gain, ChordFinder.Find(s));
        });
    }

    // ---------------------------------------------------------------- playing

    private void PlayNext()
    {
        _nextAt = 0;
        if (_queue.Count == 0) { Stop(); return; }
        var item = _queue[0];
        _queue.RemoveAt(0);
        QueueChanged();
        Play(item);
    }

    private void Play(QueueItem item)
    {
        if (item.Video > 0) { PlayVideo(item); return; }
        var song = Find(item.Code);
        Leave();
        var turn = ++_load;
        _now = item;
        _phase = "loading";
        SendState();
        var ready = _prepared?.Code == item.Code ? Task.FromResult(_prepared!) : MakeReady(song);
        _prepared = null;
        ready.ContinueWith(t => Post(() =>
        {
            if (turn != _load) return; // the user has already chosen something else
            if (t.IsCompletedSuccessfully) { Begin(item, t.Result); return; }
            Log.Error("song " + item.Code, t.Exception!.InnerException!);
            var broken = t.Exception.InnerException is InvalidDataException or ArgumentException or IndexOutOfRangeException;
            if (broken) _library?.SetFacts(song, new SongFacts { Checked = 2 });
            Toast(broken ? $"ไฟล์เพลง “{item.Title}” เสีย เปิดไม่ได้" : $"เปิดเพลง “{item.Title}” ไม่ได้ ตรวจว่าไดรฟ์ยังต่ออยู่", "error");
            _phase = "idle";
            _now = null;
            SendState();
            if (broken && _queue.Count > 0) PlayNext();
        }), TaskScheduler.Default);
    }

    /// <summary>Ends whatever is on stage without a result.</summary>
    private void Leave()
    {
        _nextAt = 0;
        _playing = false;
        _film = null;
        Engine.Pause();
        Engine.Recorder.Stop();
        lock (_scoreGate) { _score = null; _frames.Clear(); _hits.Clear(); }
        _result = null;
    }

    private void Stop()
    {
        Leave();
        _load++;
        Engine.Unload();
        _phase = "idle";
        _now = null;
        _song = null;
        _songMessage = null;
        SendState();
        Shell?.KeepAwake(false);
    }

    private void Begin(QueueItem item, Ready ready)
    {
        var song = ready.Song;
        var prefs = _memory.Songs.GetValueOrDefault(item.Code);
        _key = Math.Clamp(prefs?.Key ?? 0, -12, 12);
        _tempo = Math.Clamp(prefs?.Tempo ?? 1, 0.5f, 1.5f);
        _song = song;
        _gifts.Clear();
        _giftPoints = 0;
        Engine.Synth.KeyShift = _key;
        Engine.LoadSong(song, ready.Level, _tempo);
        lock (_scoreGate)
        {
            _score = new ScoreEngine(song) { KeyShift = _key };
            _voiceTime = 0;
            _jumpedTo = double.NaN;
            _frames.Clear();
            _hits.Clear();
        }
        SimulateVoice(song);
        _recording = null;
        Engine.Recorder.Hold = false;
        if (_set.Record) StartRecording(item);
        _phase = "singing";
        _songMessage = SongMessage(item, song, ready.Chords);
        Send(_songMessage);
        SendState();
        Shell?.KeepAwake(true);

        // a moment for the title card, and for the screen to build the band
        var turn = _load;
        Task.Delay(900).ContinueWith(_ => Post(() =>
        {
            if (turn != _load || _phase != "singing") return;
            Engine.Play();
            _playing = true;
            SendState();
            ClockSoon();
        }));
    }

    private object SongMessage(QueueItem item, PreparedSong s, List<Chord> chords)
    {
        static int Ms(double t) => (int)Math.Round(t * 1000);
        var melody = new int[s.Melody.Count * 3];
        for (var i = 0; i < s.Melody.Count; i++) { melody[i * 3] = Ms(s.Melody[i].Start); melody[i * 3 + 1] = Ms(s.Melody[i].Length); melody[i * 3 + 2] = s.Melody[i].Key; }
        var parts = s.Notes.GroupBy(n => (n.Channel, Program: n.Channel == 9 ? 0 : n.Program)).OrderBy(g => g.Key.Channel).Select(g => new
        {
            ch = g.Key.Channel, program = g.Key.Program,
            n = g.OrderBy(n => n.Start).SelectMany(n => (int[])[Ms(n.Start), Ms(n.End - n.Start), n.Key, n.Velocity]).ToArray(),
        });
        var beats = s.Midi.Beats();
        return new
        {
            type = "song", uid = item.Uid, code = item.Code, title = item.Title, artist = item.Artist, singer = item.Singer, avatar = item.Avatar,
            key = item.Key.Length > 0 ? item.Key : s.Lyrics.HeaderKey, bpm = (int)Math.Round(s.Midi.MainBpm()), duration = Ms(s.Duration),
            first = Ms(s.FirstVocal), last = Ms(s.LastVocal), exact = s.CanScorePitch, guide = s.MelodyChannel, melody,
            lines = s.Lyrics.Lines.Select(l => new { s = l.Text, t = l.Times.Select(Ms), n = PreparedSong.IsNotSung(l.Text) ? 1 : 0 }),
            beats = beats.Select(b => Ms(b.Time) * (b.Bar ? -1 : 1)), parts,
            chords = chords.SelectMany(c => (int[])[Ms(c.Start), c.Root, c.Kind, c.Bass, c.Key]),
        };
    }

    private void SetPlaying(bool on)
    {
        if (_phase is not ("singing" or "listening") || on == _playing) return;
        if (_film is { } f) { FilmPlaying(f, on); return; }
        if (on) { Engine.Recorder.Hold = false; Engine.Play(); } else { Engine.Pause(); Engine.Recorder.Hold = true; }
        _playing = on;
        SendState();
        ClockSoon();
        Shell?.KeepAwake(on);
    }

    private void Seek(double time)
    {
        if (_film is { } f) { SeekFilm(f, time); return; }
        var length = _phase == "listening" ? _recordingLength : _song?.Duration ?? 0;
        time = Math.Clamp(time, 0, Math.Max(0, length - 0.5));
        Engine.Seek(time);
        lock (_scoreGate) { _score?.Seek(time); _voiceTime = time - 0.001; _jumpedTo = time; _jumpEnds = Now + 1500; _frames.Clear(); }
        Send(new { type = "seek", t = (int)(time * 1000) });
        ClockSoon();
    }

    private void SetKey(int key)
    {
        if (_now is { Video: > 0 }) return;
        _key = Math.Clamp(key, -12, 12);
        Engine.Synth.KeyShift = _key;
        lock (_scoreGate) if (_score is not null) _score.KeyShift = _key;
        Remember();
    }

    private void SetTempo(float tempo)
    {
        if (_now is { Video: > 0 }) return;
        _tempo = Math.Clamp(MathF.Round(tempo, 2), 0.5f, 1.5f);
        Engine.Speed = _tempo;
        Remember();
        ClockSoon();
    }

    private void Remember()
    {
        if (_now is not null)
        {
            if (_key == 0 && _tempo == 1) _memory.Songs.Remove(_now.Code);
            else _memory.Songs[_now.Code] = new SongPrefs { Key = _key, Tempo = _tempo };
            TouchMemory();
        }
        SendState();
    }

    // ---------------------------------------------------------------- recording

    private void StartRecording(QueueItem item)
    {
        try
        {
            Directory.CreateDirectory(RecordingFolder);
            // the last five are kept; whoever wants one for good saves it
            foreach (var old in new DirectoryInfo(RecordingFolder).EnumerateFiles("*.wav").OrderByDescending(f => f.LastWriteTimeUtc).Skip(4)) old.Delete();
            if (new DriveInfo(Path.GetPathRoot(Path.GetFullPath(RecordingFolder))!).AvailableFreeSpace < 1L << 30) { Log.Write("recording skipped: less than 1 GB free"); return; }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("recordings", e); }
        var name = string.Concat(item.Code.Where(char.IsLetterOrDigit));
        var path = Path.Combine(RecordingFolder, $"{DateTime.Now:yyyyMMdd-HHmmss}-{name}.wav");
        if (Engine.Recorder.Start(path)) _recording = path;
    }

    private void Listen()
    {
        if (_phase != "result" || _recording is null || !File.Exists(_recording)) throw new UserError("ไม่มีเสียงที่อัดไว้ของเพลงนี้");
        _nextAt = 0;
        _recordingLength = Engine.LoadRecording(_recording);
        _phase = "listening";
        Engine.Play();
        _playing = true;
        SendState();
        ClockSoon();
    }

    private void StopListening()
    {
        if (_phase != "listening") return;
        Engine.Unload();
        _playing = false;
        _phase = "result";
        SendState();
    }

    // ---------------------------------------------------------------- end of the song

    private void OnEnded()
    {
        if (_phase == "listening") { StopListening(); return; }
        if (_phase == "singing") Finish();
    }

    private static string Praise(int stars) => stars switch { 5 => "ยอดเยี่ยม", 4 => "เก่งมาก", 3 => "ดีมาก", 2 => "ใช้ได้เลย", 1 => "สู้ ๆ นะ", _ => "ลองอีกครั้ง" };

    private void Finish()
    {
        if (_film is not null && _now is { } film) { FinishFilm(film); return; }
        if (_now is not { } item || _song is null) return;
        _playing = false;
        Engine.Pause();
        Engine.Recorder.Stop();
        ScoreResult r;
        lock (_scoreGate)
        {
            r = _score?.Finish(Engine.PositionAt(AudioEngine.Now()).Time + 0.5) ?? new ScoreResult();
            _score = null;
        }
        var p = new Performance
        {
            At = DateTime.Now, Code = item.Code, Title = item.Title, Artist = item.Artist, Singer = item.Singer, Avatar = item.Avatar,
            Total = r.Total, Stars = r.Stars, Combo = r.BestCombo, Gifts = _giftPoints, Exact = r.Exact, Sang = r.Sang,
        };
        _memory.History.Add(p);
        TouchMemory();
        var coins = r.Sang ? r.Total * 3 : 0;
        _set.Coins = Math.Min(9_999_999, _set.Coins + coins);
        Touch();

        var tonight = _memory.Tonight(200);
        var rank = tonight.IndexOf(p) + 1;
        var auto = _set.AutoNext && _queue.Count > 0;
        var wait = r.Sang ? 14 : 5;
        Phone.SongEnded();
        _phase = "result";
        _result = new
        {
            type = "result", code = item.Code, title = item.Title, artist = item.Artist, singer = item.Singer, avatar = item.Avatar,
            total = r.Total, pitch = r.Pitch, timing = r.Timing, sustain = r.Sustain, vibrato = r.Vibrato, stars = r.Stars, combo = r.BestCombo,
            hit = r.NotesHit, notes = r.NotesTotal, exact = r.Exact, sang = r.Sang, word = Praise(r.Stars), coins, rank, top = Ranking(tonight, p),
            gifts = Gifts.Where(g => _gifts.ContainsKey(g.Id)).Select(g => new { id = g.Id, name = g.Name, count = _gifts[g.Id] }), giftPoints = _giftPoints,
            recording = _recording is not null, seconds = auto ? wait : 0,
        };
        Send(_result);
        SendState();
        if (r.Sang) Announce(r.Stars);
        if (auto) _nextAt = Now + wait * 1000;
        Shell?.KeepAwake(auto);
    }

    private List<object> Ranking(List<Performance> tonight, Performance? me) =>
        [.. tonight.Take(5).Select((p, i) => (object)new { rank = i + 1, singer = p.Singer, avatar = p.Avatar, title = p.Title, total = p.Total, gifts = p.Gifts, me = ReferenceEquals(p, me) })];

    private void Announce(int stars)
    {
        PlayClip(stars >= 3 ? "fanfare" : "drumroll", 0.8f);
        var turn = _load;
        Task.Delay(1500).ContinueWith(_ => Post(() =>
        {
            if (turn != _load || _phase != "result") return;
            PlayClip(stars >= 4 ? "cheer" : "applause", 0.8f);
            if (_set.Announce) PlayClip(stars >= 4 ? "scoreHigh" : stars >= 2 ? "scoreMedium" : "scoreLow");
        }));
    }

    // ---------------------------------------------------------------- the voice

    private readonly Action<NoteScore> _onNote;

    private void NoteJudged(NoteScore n) { _hits.Add(n.Index); _hits.Add((int)Math.Round(n.Pitch * 100)); _hits.Add(n.Combo); }

    /// <summary>Called by the listening thread every 10 ms with the pitch and the moment it was sung.</summary>
    private void OnVoice(VoiceFrame f, long at)
    {
        _micLevel = Math.Max(_micLevel, f.LevelDb);
        if (_calibrate is { } list) lock (list) if (list.Count < 1000) list.Add(f.LevelDb);
        if (!_playing || _phase != "singing") return;
        var (time, speed) = Engine.PositionAt(at);
        if (speed <= 0) return;
        lock (_scoreGate)
        {
            if (!double.IsNaN(_jumpedTo))
            {
                // the speakers still play the old place for a moment: that voice belongs to nothing any more
                if (Math.Abs(time - _jumpedTo) > 1 && Now < _jumpEnds) return;
                _jumpedTo = double.NaN;
            }
            if (_score is null || time <= _voiceTime) return;
            _voiceTime = time;
            _score.Add(time, f.Pitch, _onNote);
            _frames.Add((int)(time * 1000));
            _frames.Add(float.IsNaN(f.Pitch) ? -1 : (int)(f.Pitch * 100));
        }
    }

    private bool _quiet;

    private void SendVoice()
    {
        if (_clients.Count == 0) return;
        int[] frames = [], hits = [];
        lock (_scoreGate)
        {
            if (_frames.Count > 0) { frames = [.. _frames]; _frames.Clear(); }
            if (_hits.Count > 0) { hits = [.. _hits]; _hits.Clear(); }
        }
        var level = _micLevel;
        _micLevel = -100;
        var quiet = frames.Length == 0 && hits.Length == 0 && level < -70;
        if (quiet && _quiet) return;
        _quiet = quiet;
        Send(new { type = "voice", p = frames, h = hits, db = (int)level });
    }

    private void SendScore()
    {
        ScoreResult r;
        lock (_scoreGate) { if (_score is null) return; r = _score.Current(); }
        Send(new { type = "score", total = r.Total, stars = r.Stars, combo = _scoreCombo(), best = r.BestCombo, sang = r.Sang });
        int _scoreCombo() { lock (_scoreGate) return _score?.Combo ?? 0; }
    }

    private void SimulateVoice(PreparedSong song)
    {
        if (Options.Voice is not { Length: > 0 } kind) return;
        var voice = TestSinger.Make(song, kind, AudioEngine.Rate);
        Engine.Mic.Simulated = (voice, at => _playing && _phase == "singing" ? Engine.PositionAt(at).Time : null);
        Engine.Mic.Reopen();
    }

    // ---------------------------------------------------------------- gifts

    private void Give(string id, int count, string from, int avatar, bool free = false)
    {
        var i = Array.FindIndex(Gifts, g => g.Id == id);
        if (i < 0) throw new UserError("ไม่รู้จักของขวัญนี้");
        count = Math.Clamp(count, 1, 99);
        var g = Gifts[i];
        var price = g.Price * count;
        if (!free)
        {
            if (_set.Coins < price) throw new UserError("เหรียญไม่พอ ร้องเพลงเพิ่มหรือกดเติมเหรียญได้เลย");
            _set.Coins -= price;
            Touch();
        }
        if (_phase is "singing" or "loading") { _gifts[id] = _gifts.GetValueOrDefault(id) + count; _giftPoints += price; }
        PlayClip(g.Sound, 0.9f);
        if (from.Length == 0) from = "ผู้ชม";
        _memory.Gave(from, avatar, price);
        TouchMemory();
        Send(new { type = "gift", gift = id, name = g.Name, count, from, avatar, points = _giftPoints, coins = _set.Coins, givers = Givers() });
    }

    /// <summary>Who gave most this evening.</summary>
    private object Givers() => _memory.GiversTonight().Take(6).Select(g => new { name = g.Name, avatar = g.Avatar, points = g.Points }).ToList();

    // ---------------------------------------------------------------- messages

    private object StateMessage() => new
    {
        type = "state", phase = _phase, playing = _playing, now = _now, key = _key, tempo = _tempo,
        music = _set.Music, master = _set.Master, sfx = _set.Sfx, guide = _set.Guide, coins = _set.Coins,
        mic = new { on = _set.MicOn, state = _micState, volume = _set.Mic.Volume, preset = _set.MicPreset, monitor = _set.MicToSpeakers, name = _micName, fault = _micFault, id = _micFault.Length > 0 ? Engine.Mic.DeviceId : "" },
        output = _output, melody = _song?.CanScorePitch ?? false, recording = _recording is not null, length = _phase == "listening" ? (int)(_recordingLength * 1000) : (int)((_film?.Length ?? _song?.Duration ?? 0) * 1000),
        video = FilmState(),
        full = Shell?.IsFullscreen ?? false, phone = Phone.Url is not null, glitches = Engine.Glitches,
    };

    private void SendState() => Send(StateMessage());

    /// <summary>After a jump the speakers need a moment to get there; then tell the screens quickly.</summary>
    private void ClockSoon() { _clockAt = Now + 45; _clockFast = Now + 700; }

    private void SendClock()
    {
        if (_clients.Count == 0) return;
        if (_film is { } f) { Send(new { type = "clock", t = Math.Round(FilmTime * 1000, 1), v = _playing && f.Moving ? 1 : 0 }); return; }
        var (time, speed) = Engine.PositionAt(AudioEngine.Now());
        Send(new { type = "clock", t = Math.Round(time * 1000, 1), v = _playing ? Math.Round(speed, 4) : 0 });
    }

    private readonly HashSet<IClient> _meterClients = [];

    private void SendMeters()
    {
        var levels = new int[Synthesizer.Channels + 1];
        for (var i = 0; i < Synthesizer.Channels; i++) { var s = Engine.Synth.Mixer[i]; levels[i] = (int)(s.Peak * 1000); s.Peak = 0; }
        levels[^1] = (int)(Engine.TakePeak() * 1000);
        var json = Json.Text(new { type = "meters", l = levels });
        foreach (var c in _meterClients) c.Send(json);
    }
}

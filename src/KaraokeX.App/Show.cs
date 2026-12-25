using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using KaraokeX.App.Audio;
using KaraokeX.Core.Library;
using KaraokeX.Core.Play;
using KaraokeX.Core.Scoring;
using KaraokeX.Core.Synth;

namespace KaraokeX.App;

/// <summary>A screen that is connected: the main window, the second screen, or a test browser.</summary>
internal interface IClient
{
    void Send(string json);
}

/// <summary>What Windows has to do for the show: windows, dialogs, second screen.</summary>
internal interface IShell
{
    Task<string?> PickFile(string title, string filter);
    Task<string[]?> PickFiles(string title, string filter);
    Task<string?> PickFolder(string title);
    Task<string?> SaveFile(string title, string filter, string name);
    void Fullscreen(bool? on);
    bool IsFullscreen { get; }
    List<MonitorInfo> Screens();
    string OwnScreen();
    void OpenStage(string id);
    void CloseStage(string id);
    void NameScreens();
    /// <summary>The hidden screen that is broadcast.</summary>
    void OpenAir(int width, int height);
    void CloseAir();
    void ClickAir(string script);
    void OpenCameraPrivacy();
    void KeepAwake(bool on);
    void OpenFolder(string path);
    void OpenPage(string url);
    /// <summary>A secure page anywhere; only for addresses that came from the site.</summary>
    void OpenLink(Uri url);
    void Quit();
}

/// <summary>
/// Runs the evening: library, queue, the song on stage, score, gifts and settings. Everything here lives
/// on one thread; other threads hand their work over with <see cref="Post"/>.
/// </summary>
internal sealed partial class Show : IDisposable
{
    private readonly BlockingCollection<Action> _jobs = new(new ConcurrentQueue<Action>());
    private readonly Thread _thread;
    private readonly List<IClient> _clients = [];
    private volatile bool _stop;

    public Options Options { get; }
    public AudioEngine Engine { get; }
    public IShell? Shell { get; set; }
    public PhoneServer Phone { get; }
    public CameraServer Cameras { get; }
    public CameraRelay Relay { get; }

    private readonly SoundSetup _fonts = new();
    private readonly Devices _devices = new();
    private readonly Settings _set;
    private readonly Memory _memory;
    private readonly ConcurrentDictionary<string, Clip> _clips = new();
    private SoundBank _bank;
    private SongLibrary? _library;
    private LibraryScan? _scan;
    private string _libraryMessage = "";
    private bool _dirtySettings, _dirtyMemory;
    private long _saveAt;

    private string SettingsPath => Path.Combine(Options.Data, "settings.json");
    private string MemoryPath => Path.Combine(Options.Data, "memory.json");
    private string RecordingFolder => Path.Combine(Options.Data, "recordings");
    public string UserFolder => Path.Combine(Options.Data, "user");

    public Show(Options options)
    {
        Options = options;
        _commands = Commands();
        _onNote = NoteJudged;
        Directory.CreateDirectory(UserFolder);
        var known = File.Exists(SettingsPath);
        _set = Json.Load<Settings>(SettingsPath);
        _set.Welcomed ??= known;
        _set.Repair();
        _memory = Json.Load<Memory>(MemoryPath);
        _memory.Repair();
        _people = Json.Load<People>(PeoplePath);
        StartPeople();
        _gold = Json.Load<GoldRoom>(GoldPath);
        _gold.Repair();
        _goldSeen = _gold.After;
        _set.Cameras.RemoveAll(c => IsPhone(c.Id)); // a phone has to scan the new code
        if (_set.PhoneToken.Length < 10) { _set.PhoneToken = PhoneServer.NewToken(); Touch(); }

        if (options.Library is { } only) _set.Folders = [only];
        else if (_set.Folders.Count == 0 && SongLibrary.FindExtreme(AppContext.BaseDirectory) is { } near) _set.Folders.Add(near);
        _license = Json.Load<LicenseFile>(LicensePath);
        _license.Key ??= "";
        if (options.SiteKey is { } file) _testKey = File.ReadAllText(file);
        _rights = Rights.Read(_license.Permit ?? "", _license.Key, _testKey);
        _site = new Site(options.Site);
        foreach (var f in _set.Folders) SoundSetup.FindFonts(_set.Sound, f);
        SoundSetup.AddOwn(_set.Sound);
        if (!_set.OwnFont && SoundSetup.OfferOwn(_set.Sound)) { _set.OwnFont = true; Touch(); }
        if (!_set.OwnFontLeads && SoundSetup.LeadOverOld(_set.Sound)) { _set.OwnFontLeads = true; Touch(); }
        foreach (var p in _set.Profiles) SoundSetup.AddOwn(p.Sound);
        _bank = _fonts.Build(_set.Sound);

        Engine = new AudioEngine(_bank, options.NoDevice);
        ApplySettings();
        Engine.Ended += () => Post(OnEnded);
        Engine.OutputChanged += s => Post(() => { _output = s; SendState(); });
        Engine.Mic.StateChanged += s => Post(() => MicChanged(s));
        Engine.Mic.Voice = OnVoice;
        _devices.ListChanged += () => Post(() => _devicesAt = Now + 600);
        _devices.DefaultChanged += speaker => Post(() =>
        {
            _devicesAt = Now + 600;
            if (speaker && _set.Speaker.Length == 0) Engine.Reopen();
            if (!speaker && _set.MicDevice.Length == 0) Engine.Mic.Reopen();
        });
        Phone = new PhoneServer(this);
        Cameras = new CameraServer(this);
        Relay = new CameraRelay(this, _site);
        LoadXman();

        foreach (var q in _memory.Queue) { q.Uid = ++_uid; _queue.Add(q); }
        _thread = new Thread(Loop) { Name = "show", IsBackground = true };
    }

    public void Start()
    {
        _thread.Start();
        Engine.Start();
        Post(OpenLibrary);
        new Thread(MakeClips) { Name = "clips", IsBackground = true, Priority = ThreadPriority.BelowNormal }.Start();
    }

    // ---------------------------------------------------------------- the thread

    private static long Now => Environment.TickCount64;

    public void Post(Action job)
    {
        if (_stop) return;
        try { _jobs.Add(job); } catch (InvalidOperationException) { }
    }

    private void Loop()
    {
        while (!_stop)
        {
            try
            {
                if (_jobs.TryTake(out var job, _playing ? 25 : 80)) job();
                var limit = Stopwatch.GetTimestamp() + Stopwatch.Frequency / 50;
                while (Stopwatch.GetTimestamp() < limit && _jobs.TryTake(out job)) job();
                Tick();
            }
            catch (Exception e) { Log.Error("show", e); }
        }
    }

    private long _clockAt, _clockFast, _voiceAt, _metersAt, _devicesAt, _scoreAt;

    private void Tick()
    {
        var now = Now;
        if (now >= _clockAt) { _clockAt = now + (now < _clockFast ? 60 : _playing ? 250 : 1000); SendClock(); }
        if (now >= _voiceAt) { _voiceAt = now + 33; SendVoice(); }
        if (_playing && now >= _scoreAt) { _scoreAt = now + 250; SendScore(); }
        if (_finder is not null && now >= _finderAt) { _finderAt = now + 60; SendInputs(); }
        if (_meterClients.Count > 0 && now >= _metersAt) { _metersAt = now + 60; SendMeters(); }
        if (_devicesAt > 0 && now >= _devicesAt) { _devicesAt = 0; Send(new { type = "devices", devices = DeviceLists() }); }
        if (_air is not null && now >= _airAt) AirTick();
        if (_nextAt > 0 && now >= _nextAt) { _nextAt = 0; PlayNext(); }
        if (now >= _camerasAt) CheckCameras();
        if (_saveAt > 0 && now >= _saveAt) Save();
        if (now >= _siteAt) AskSite();
        if (now >= _xmanAt) AskXman(false);
        if (_openUntil > 0 && now >= _openUntil) LockCoins();
        if (now >= _offerAt) AskOffer(false);
        if (_goldAt > 0 && now >= _goldAt) CallRoom();
        if (_goldGifts.Count > 0 && now >= _goldShowAt) ShowGold();
        if (_film is { Ready: false } f && now - f.Since > 30_000) FilmFailed("วีดีโอเปิดไม่ขึ้น ตรวจอินเทอร์เน็ตแล้วลองใหม่นะคะ");
    }

    /// <summary>Settings changed: write them soon, not at every step of a slider.</summary>
    private void Touch() { _dirtySettings = true; if (_saveAt == 0) _saveAt = Now + 1500; }
    private void TouchMemory() { _dirtyMemory = true; if (_saveAt == 0) _saveAt = Now + 1500; }

    private void Save()
    {
        _saveAt = 0;
        if (_dirtySettings) { _dirtySettings = false; Json.Save(SettingsPath, _set); }
        if (_dirtyMemory) { _dirtyMemory = false; _memory.Queue = [.. _queue]; Json.Save(MemoryPath, _memory); }
        if (_dirtyPeople) { _dirtyPeople = false; Json.Save(PeoplePath, _people); }
        if (_dirtyGold) { _dirtyGold = false; Json.Save(GoldPath, _gold); }
    }

    // ---------------------------------------------------------------- clients

    public void Connect(IClient c) => Post(() => { if (!_clients.Contains(c)) _clients.Add(c); });
    public void Disconnect(IClient c) => Post(() => { _clients.Remove(c); _meterClients.Remove(c); if (c == _finderClient) StopFinder(); CameraScreenLeft(c); });

    private void Send(object message)
    {
        if (_clients.Count == 0) return;
        var json = Json.Text(message);
        foreach (var c in _clients) c.Send(json);
    }

    private void Toast(string text, string kind = "info") => Send(new { type = "toast", text, kind });

    /// <summary>A message from a screen: { no, cmd, ... }; the reply carries the same number.</summary>
    public void Receive(IClient client, string json)
    {
        if (json.Length > 1 << 20) return;
        JsonElement m;
        try { m = JsonSerializer.Deserialize<JsonElement>(json); }
        catch (JsonException) { return; }
        if (m.ValueKind != JsonValueKind.Object) return;
        if (client is WebScreen { OnAir: true } && FromAir(new Args(m))) return;
        Post(() => Handle(client, new Args(m)));
    }

    private void Handle(IClient client, Args a)
    {
        var id = a.Int("no", 0);
        var cmd = a.Text("cmd");
        void Reply(object? data) { if (id > 0) client.Send(Json.Text(new { type = "reply", id, ok = true, data })); }
        void Fail(string error) { if (id > 0) client.Send(Json.Text(new { type = "reply", id, ok = false, error })); else Toast(error, "error"); }
        void Broken(Exception e)
        {
            Log.Error("command " + cmd, e);
            Fail(e is UserError ? e.Message : "ทำรายการนี้ไม่สำเร็จ ลองอีกครั้งนะคะ");
        }

        try
        {
            if (!_commands.TryGetValue(cmd, out var run)) { Fail("ไม่รู้จักคำสั่งนี้"); return; }
            var result = run(client, a);
            if (result is Task<object?> later) later.ContinueWith(t => Post(() => { if (t.IsFaulted) Broken(t.Exception!.InnerException ?? t.Exception!); else Reply(t.IsCanceled ? null : t.Result); }), TaskScheduler.Default);
            else Reply(result);
        }
        catch (UserError e) { Fail(e.Message); }
        catch (Exception e) { Broken(e); }
    }

    // ---------------------------------------------------------------- library

    private int _libraryTurn;
    private bool _opening;

    /// <summary>Reads the song folders again. The old list stays in use until the new one is ready.</summary>
    private void OpenLibrary()
    {
        var turn = ++_libraryTurn;
        var folders = _set.Folders.ToList();
        if (Directory.Exists(Options.Songs)) folders.Add(Options.Songs);
        _opening = true;
        _libraryMessage = "กำลังเปิดคลังเพลง";
        SendLibrary();
        Task.Run(() =>
        {
            SongLibrary? lib = null;
            try
            {
                var clock = Stopwatch.StartNew();
                lib = SongLibrary.Open(folders, Path.Combine(Options.Data, "library"), text => Post(() => { if (turn == _libraryTurn) { _libraryMessage = text; SendLibrary(); } }));
                Log.Write($"library: {lib.Songs.Length} songs in {clock.ElapsedMilliseconds} ms");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { Log.Error("library", e); }
            Post(() =>
            {
                if (turn != _libraryTurn) return;
                _opening = false;
                _artists = null;
                _library = lib ?? _library;
                _libraryMessage = lib is null ? "เปิดคลังเพลงไม่ได้ ตรวจว่าไดรฟ์ยังต่ออยู่" : lib.Songs.Length > 0 ? "" : lib.Folders.Any(f => f.Missing) ? "หาโฟลเดอร์เพลงไม่เจอ ตรวจว่าไดรฟ์ยังต่ออยู่" : "";
                SendLibrary();
                StartScan();
                Prepare();
            });
        });
    }

    private void StartScan()
    {
        _scan?.Dispose();
        _scan = null;
        if (_library is null || !_set.CheckLibrary) return;
        _scan = new LibraryScan(_library, () => _playing || _phase == "loading", (done, all, bad) => Post(() => Send(new { type = "scan", done, all, bad })));
        _scan.Start();
    }

    private object LibraryInfo() => new
    {
        count = _library?.Songs.Length ?? 0, ready = _library is { Songs.Length: > 0 }, opening = _opening, message = _libraryMessage, own = Options.Songs, importing = _import is not null,
        folders = _library?.Folders.Select(f => new { path = f.Path, count = f.Count, missing = f.Missing, old = f.Extreme, own = f.Path == Options.Songs }),
    };
    private void SendLibrary() => Send(new { type = "library", library = LibraryInfo() });

    // ---------------------------------------------------------------- sound effects

    public static readonly (string Id, string Name)[] Pads =
        [("applause", "ปรบมือ"), ("cheer", "เสียงเฮ"), ("drumroll", "รัวกลอง"), ("fanfare", "แตรชัย"), ("rocket", "จรวด"), ("firework", "พลุ"), ("elephant", "ช้างร้อง"), ("coin", "เหรียญ")];

    private void MakeClips()
    {
        try
        {
            foreach (var n in SfxLab.Names) _clips[n] = Recorded(n) ?? SfxLab.Make(n, AudioEngine.Rate);
            // the old program's own effects and score voices, if it is on this PC
            var old = _set.Folders.Find(f => Directory.Exists(Path.Combine(f, "SoundFx"))) ?? "";
            if (old.Length > 0)
                foreach (var f in Directory.EnumerateFiles(Path.Combine(old, "SoundFx"), "*.wav").Take(24))
                    try { if (new FileInfo(f).Length < 30 << 20) _clips["old:" + Path.GetFileNameWithoutExtension(f)] = Clip.FromWav(f, AudioEngine.Rate); }
                    catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { Log.Write($"sound effect {Path.GetFileName(f)}: {e.Message}"); }
            foreach (var n in (string[])["High", "Medium", "Low"])
            {
                var f = Path.Combine(old, "Sounds", $"VocalScore{n}.mp3");
                if (old.Length > 0 && File.Exists(f) && MediaFiles.ReadClip(f, AudioEngine.Rate) is { } clip) _clips["score" + n] = clip;
            }
            Post(() => Send(new { type = "pads", pads = PadList() }));
        }
        catch (Exception e) { Log.Error("sound effects", e); }
    }

    /// <summary>The sound that comes with the program; null when its file is missing or broken, and the computed one steps in.</summary>
    private static Clip? Recorded(string name)
    {
        var file = Path.Combine(AppContext.BaseDirectory, "sounds", "fx", name + ".wav");
        try { if (File.Exists(file)) return Clip.FromWav(file, AudioEngine.Rate); }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { Log.Write($"sound effect {name}: {e.Message}"); }
        return null;
    }

    private List<object> PadList() =>
        [.. Pads.Select(p => (object)new { id = p.Id, name = p.Name }),
         .. _clips.Keys.Where(k => k.StartsWith("old:")).OrderBy(k => k.Length).ThenBy(k => k).Select(k => (object)new { id = k, name = "เสียงเดิม " + k[4..] })];

    private void PlayClip(string id, float gain = 1) { if (_clips.TryGetValue(id, out var c)) Engine.PlaySound(c, gain); }

    // ---------------------------------------------------------------- settings to engine

    private void ApplySettings()
    {
        Engine.MusicVolume = _set.Music;
        Engine.MasterVolume = Options.Silent ? 0 : _set.Master;
        Engine.EffectVolume = _set.Sfx;
        Engine.MicToSpeakers = _set.MicToSpeakers;
        Engine.ExtraDelay = _set.SpeakerDelay;
        Engine.MicFx.Set(_set.Mic);
        Engine.Mic.FloorDb = _set.MicFloor;
        Engine.Mic.WantedPeriod = _set.SafeBuffer ? 480 : 240;
        Engine.Mic.Configure(_set.MicOn, _set.MicDevice);
        Engine.UseDevice(_set.Speaker.Length == 0 ? null : _set.Speaker, _set.SafeBuffer ? 480 : 240);
        ApplyTone();
    }

    private void ApplyTone()
    {
        var s = _set.Sound;
        Engine.SetEqualizer(s.Eq);
        Engine.Synth.MasterCents = s.Tune;
        Engine.Synth.ReverbLevel = s.Reverb;
        Engine.Synth.ChorusLevel = s.Chorus;
        Engine.Synth.GuideVolume = _set.Guide;
    }

    private int _bankVersion;

    /// <summary>Rebuilds the sounds after a change of fonts or map. Quick changes in a row end in one rebuild.</summary>
    private void RebuildBank()
    {
        var version = ++_bankVersion;
        var copy = _set.Sound.Copy();
        Task.Run(async () =>
        {
            await Task.Delay(60);
            if (version != _bankVersion) return;
            var bank = _fonts.Build(copy);
            if (_song is { } song) Synthesizer.Warm(bank, SoundSetup.UsedNotes(song.Midi));
            Post(() =>
            {
                if (version != _bankVersion) return;
                _bank = bank;
                Engine.SetBank(bank);
                _levels.Clear();
                _prepared = null;
                Prepare();
                Send(new { type = "bank" });
            });
        });
    }

    private object DeviceLists() => new { speakers = _devices.List(true), mics = _devices.List(false) };

    public void Dispose()
    {
        _stop = true;
        _largeStop?.Cancel();
        _air?.Dispose();
        _scan?.Dispose();
        _finder?.Dispose();
        Phone.Dispose();
        Cameras.Dispose();
        Relay.Dispose();
        _jobs.CompleteAdding();
        if (_thread.IsAlive) _thread.Join(2000);
        Engine.Recorder.Stop();
        _dirtyMemory = true;
        while (_goldGifts.Count > 0) ShowGold(); // paid for, so it counts even when there was no time to show it
        var closing = CloseRoom();
        Save();
        try { closing.Wait(1500); } catch (AggregateException) { }
        Engine.Dispose();
        _devices.Dispose();
        _fonts.Dispose();
    }
}

/// <summary>A problem the user can understand; the text is shown as it is.</summary>
internal sealed class UserError(string message) : Exception(message);

/// <summary>Reads values out of a message without trusting any of them.</summary>
internal readonly struct Args(JsonElement e)
{
    public JsonElement Element => e;
    public bool Has(string name) => e.TryGetProperty(name, out var v) && v.ValueKind != JsonValueKind.Null;
    public string Text(string name, int max = 300)
    {
        if (!e.TryGetProperty(name, out var v) || v.ValueKind != JsonValueKind.String) return "";
        var s = v.GetString()!;
        return s.Length > max ? s[..max] : s;
    }
    public int Int(string name, int standard) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d) && Math.Abs(d) < int.MaxValue ? (int)Math.Round(d) : standard;
    public float Float(string name, float standard) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetSingle(out var f) && float.IsFinite(f) ? f : standard;
    public bool Bool(string name, bool standard) => e.TryGetProperty(name, out var v) ? v.ValueKind == JsonValueKind.True || v.ValueKind != JsonValueKind.False && standard : standard;
    public T? As<T>(string name) where T : class
    {
        if (!e.TryGetProperty(name, out var v)) return null;
        try { return v.Deserialize<T>(Json.Options); } catch (JsonException) { return null; }
    }
}

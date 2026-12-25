using System.Text.Json;
using System.Text.Json.Nodes;
using KaraokeX.App.Audio;
using KaraokeX.Core.Dsp;
using KaraokeX.Core.Library;
using KaraokeX.Core.Synth;

namespace KaraokeX.App;

internal sealed partial class Show
{
    private readonly Dictionary<string, Func<IClient, Args, object?>> _commands;

    private Dictionary<string, Func<IClient, Args, object?>> Commands() => new()
    {
        ["init"] = (_, _) => Init(),
        ["welcomed"] = (_, _) => { _set.Welcomed = true; Touch(); return null; },

        // songs
        ["search"] = (_, a) => Search(a),
        ["near"] = (_, a) => Near(a),
        ["versions"] = (_, a) => _library!.Versions(Find(a.Text("code"))).Select(s => Row(s, 1)).Take(60),
        ["browse"] = (_, _) => Browse(),
        ["favourite"] = (_, a) =>
        {
            var code = Find(a.Text("code")).Code;
            _memory.Favourites.Remove(code);
            if (a.Bool("on", true)) _memory.Favourites.Insert(0, code);
            TouchMemory();
            return null;
        },
        ["history"] = (_, _) => _memory.History.AsEnumerable().Reverse().Take(200),
        ["ranking"] = (_, _) => Ranking(_memory.Tonight(5), null),

        // queue
        ["queue.add"] = (_, a) => new { uid = Enqueue(a.Text("code"), a.Text("singer"), a.Bool("next", false)).Uid },
        ["queue.remove"] = (_, a) => { var uid = a.Int("uid", -1); if (_queue.RemoveAll(q => q.Uid == uid) > 0) QueueChanged(); return null; },
        ["queue.move"] = (_, a) =>
        {
            var uid = a.Int("uid", -1);
            var i = _queue.FindIndex(q => q.Uid == uid);
            if (i < 0) return null;
            var item = _queue[i];
            _queue.RemoveAt(i);
            _queue.Insert(Math.Clamp(a.Int("to", 0), 0, _queue.Count), item);
            QueueChanged();
            return null;
        },
        // songs of XMAN Studio
        ["xman.refresh"] = (_, _) => { AskXman(true); return null; },
        ["xman.book"] = (_, a) => new { uid = Enqueue(VideoItem(a.Int("song", 0)), a.Text("singer"), a.Bool("next", false)).Uid },
        ["xman.sing"] = (_, a) => { var item = Enqueue(VideoItem(a.Int("song", 0)), a.Text("singer"), true); _queue.Remove(item); QueueChanged(); Play(item); return null; },
        ["xman.get"] = (_, a) => GetSong(a.Int("song", 0)),
        ["banner.open"] = (_, a) => OpenBanner(a.Int("banner", 0)),
        ["video.ready"] = (_, a) => FilmReady(a),
        ["video.state"] = (_, a) => FilmMoved(a),
        ["video.ended"] = (_, a) => { if (FilmOf(a) is not null) Finish(); return null; },
        ["video.failed"] = (_, a) => { if (FilmOf(a) is null) return null; Log.Write("video: " + a.Text("code", 60)); FilmFailed(a.Text("text", 200) is { Length: > 0 } t ? t : "วีดีโอเปิดไม่ขึ้น ลองใหม่อีกครั้งนะคะ"); return null; },
        ["queue.clear"] = (_, _) => { _queue.Clear(); QueueChanged(); return null; },

        // the song on stage
        ["start"] = (_, _) => { if (_queue.Count == 0) throw new UserError("ยังไม่มีเพลงในคิว เลือกเพลงก่อนนะคะ"); PlayNext(); return null; },
        ["play"] = (_, a) =>
        {
            var uid = a.Int("uid", 0);
            var i = _queue.FindIndex(q => q.Uid == uid);
            if (uid > 0 && i < 0) return null;
            var item = i >= 0 ? _queue[i] : Enqueue(a.Text("code"), a.Text("singer"), true);
            _queue.Remove(item);
            QueueChanged();
            Play(item);
            return null;
        },
        ["demo"] = (_, a) => { Play(SungBy(new QueueItem { Uid = ++_uid, Code = Demo.Code, Title = Demo.Title, Artist = Demo.Artist, Key = Demo.Key }, Chosen(null))); return null; },
        ["pause"] = (_, a) => { SetPlaying(a.Has("on") ? !a.Bool("on", false) : !_playing); return null; },
        ["next"] = (_, _) => { PlayNext(); return null; },
        ["stop"] = (_, _) => { Stop(); return null; },
        ["finish"] = (_, _) => { if (_phase == "singing") Finish(); return null; },
        ["again"] = (_, _) => { if (_now is { } item) Play(item); return null; },
        ["seek"] = (_, a) => { if (_phase is "singing" or "listening") Seek(a.Float("t", 0) / 1000.0); return null; },
        ["skipIntro"] = (_, _) => { if (_phase == "singing" && _song is { } s && s.FirstVocal > 6) Seek(s.FirstVocal - 4); return null; },
        ["key"] = (_, a) => { SetKey(a.Has("v") ? a.Int("v", 0) : _key + a.Int("d", 0)); return null; },
        ["tempo"] = (_, a) => { SetTempo(a.Has("v") ? a.Float("v", 1) : _tempo + a.Float("d", 0)); return null; },
        ["guide"] = (_, a) =>
        {
            _set.Guide = MathF.Round(Math.Clamp(a.Has("v") ? a.Float("v", 0) : _set.Guide + a.Float("d", 0), 0, 1.5f), 2);
            ApplySettings(); Touch(); SendState();
            return null;
        },
        ["wait"] = (_, _) => { _nextAt = 0; return null; },
        ["volume"] = (_, a) =>
        {
            _set.Music = Math.Clamp(a.Float("music", _set.Music), 0, 1.5f);
            _set.Master = Math.Clamp(a.Float("master", _set.Master), 0, 1);
            _set.Sfx = Math.Clamp(a.Float("sfx", _set.Sfx), 0, 1.5f);
            _set.Guide = Math.Clamp(a.Float("guide", _set.Guide), 0, 1.5f);
            if (a.Has("mic")) _set.Mic = _set.Mic with { Volume = Math.Clamp(a.Float("mic", 1), 0, 2) };
            ApplySettings(); Touch(); SendState();
            return null;
        },
        ["listen"] = (_, _) => { Listen(); return null; },
        ["listen.stop"] = (_, _) => { StopListening(); return null; },
        ["recording.save"] = (_, _) => SaveRecording(),

        // gifts and effects
        ["gift"] = (_, a) =>
        {
            Give(a.Text("gift"), a.Int("count", 1), a.Text("person", 40) is { Length: > 0 } from ? Known(from) : null, a.Text("to", 40) is { Length: > 0 } to ? Known(to) : null);
            return null;
        },
        ["pad"] = (_, a) => { PlayClip(a.Text("id")); return null; },
        ["pad.stop"] = (_, _) => { Engine.StopSounds(); return null; },

        // microphone
        ["mic"] = (_, a) => { _set.MicOn = a.Bool("on", !_set.MicOn); ApplySettings(); Touch(); SendState(); return null; },
        ["mic.get"] = (_, _) => MicInfo(),
        ["mic.set"] = (_, a) =>
        {
            if (a.As<MicSettings>("value") is { } v) { _set.Mic = Clean(v); _set.MicPreset = "custom"; }
            _set.MicFloor = Math.Clamp(a.Float("floor", _set.MicFloor), -80, -15);
            _set.MicToSpeakers = a.Bool("monitor", _set.MicToSpeakers);
            ApplySettings(); Touch(); SendState();
            return null;
        },
        ["mic.preset"] = (_, a) =>
        {
            var id = a.Text("id");
            var p = MicSettings.Presets.FirstOrDefault(x => x.Id == id);
            if (p.Value is null) throw new UserError("ไม่พบเสียงสำเร็จรูปนี้");
            _set.Mic = p.Value with { Volume = _set.Mic.Volume, GateDb = _set.Mic.GateDb, AntiHowl = _set.Mic.AntiHowl };
            _set.MicPreset = id;
            ApplySettings(); Touch(); SendState();
            return MicInfo();
        },
        ["mic.calibrate"] = (_, _) => Calibrate(),
        ["mic.find"] = FindMic,
        ["mic.use"] = (_, a) => UseMic(a.Text("id")),
        ["mic.open"] = (_, a) => OpenMic(a.Text("id")),

        // sound
        ["sound"] = (_, _) => SoundInfo(),
        ["sound.fonts"] = (_, a) =>
        {
            var wanted = a.As<List<FontEntry>>("fonts") ?? [];
            var known = _set.Sound.Fonts.ToDictionary(f => f.Path, StringComparer.OrdinalIgnoreCase);
            // only the order and the switches come from the screen; new files come in through the file dialog
            var list = wanted.Where(f => f.Path is not null && known.ContainsKey(f.Path)).DistinctBy(f => f.Path, StringComparer.OrdinalIgnoreCase).Take(64).ToList();
            foreach (var f in _set.Sound.Fonts) if (!list.Any(x => x.Path.Equals(f.Path, StringComparison.OrdinalIgnoreCase))) list.Add(f);
            if (!list.Any(f => f.On)) throw new UserError("ต้องเปิดใช้ SoundFont อย่างน้อยหนึ่งไฟล์");
            _set.Sound.Fonts = list;
            SoundChanged();
            SendLarge();
            return SoundInfo();
        },
        ["sound.addFont"] = (_, _) => AddFont(),
        ["sound.findFonts"] = (_, _) => FindFonts(),
        ["sound.useFont"] = (_, a) => UseFont(_foundFonts.Find(x => x == a.Text("path", 1000)) ?? throw new UserError("ไม่พบไฟล์นี้แล้ว")),
        ["sound.large"] = (_, _) => GetLarge(),
        ["sound.large.stop"] = (_, _) => { _largeStop?.Cancel(); return null; },
        ["sound.removeFont"] = (_, a) =>
        {
            var path = a.Text("path", 1000);
            if (_set.Sound.Fonts.Count(f => f.On && !f.Path.Equals(path, StringComparison.OrdinalIgnoreCase)) == 0) throw new UserError("ต้องเหลือ SoundFont ที่เปิดใช้อย่างน้อยหนึ่งไฟล์");
            _set.Sound.Fonts.RemoveAll(f => f.Path.Equals(path, StringComparison.OrdinalIgnoreCase));
            SoundChanged();
            SendLarge();
            return SoundInfo();
        },
        ["sound.presets"] = (_, a) => Presets(a.Text("path", 1000)),
        ["sound.map"] = (_, a) =>
        {
            var map = a.Text("kind") == "drum" ? _set.Sound.Drums : _set.Sound.Instruments;
            var n = a.Int("number", -1);
            if (n is < 0 or > 127) return null;
            if (a.As<MapEntry>("entry") is { } e) map[n] = e.Clamped(); else map.Remove(n);
            SoundChanged();
            return null;
        },
        ["sound.family"] = (_, a) =>
        {
            var list = a.Text("kind") == "drum" ? _set.Sound.DrumGain : _set.Sound.MelodicGain;
            var i = a.Int("index", -1);
            if (i < 0 || i >= list.Length) return null;
            list[i] = Math.Clamp(a.Float("gain", 1), 0, 4);
            SoundChanged();
            return null;
        },
        ["sound.tone"] = (_, a) =>
        {
            var s = _set.Sound;
            if (a.As<float[]>("eq") is { Length: 10 } eq) s.Eq = [.. eq.Select(v => float.IsFinite(v) ? Math.Clamp(v, -12, 12) : 0)];
            s.Tune = Math.Clamp(a.Float("tune", s.Tune), -100, 100);
            s.Reverb = Math.Clamp(a.Float("reverb", s.Reverb), 0, 2);
            s.Chorus = Math.Clamp(a.Float("chorus", s.Chorus), 0, 2);
            ApplyTone(); Touch();
            return null;
        },
        ["sound.preview"] = (_, a) => Preview(a),
        ["sound.profile.save"] = (_, a) =>
        {
            var name = a.Text("name", 40).Trim();
            if (name.Length == 0) throw new UserError("ตั้งชื่อก่อนบันทึกนะคะ");
            _set.Profiles.RemoveAll(p => p.Name == name);
            _set.Profiles.Add(new SoundProfile { Name = name, Sound = _set.Sound.Copy() });
            Touch();
            return SoundInfo();
        },
        ["sound.profile.load"] = (_, a) =>
        {
            var p = _set.Profiles.Find(p => p.Name == a.Text("name", 40)) ?? throw new UserError("ไม่พบชุดเสียงนี้");
            _set.Sound = p.Sound.Copy();
            _set.Sound.Repair();
            SoundChanged();
            SendLarge();
            return SoundInfo();
        },
        ["sound.profile.delete"] = (_, a) => { _set.Profiles.RemoveAll(p => p.Name == a.Text("name", 40)); Touch(); return SoundInfo(); },
        ["sound.reset"] = (_, _) => { _set.Sound = new SoundSettings { Fonts = _set.Sound.Fonts }; SoundChanged(); return SoundInfo(); },

        ["mixer"] = (_, _) => MixerInfo(),
        ["mixer.set"] = (_, a) =>
        {
            var ch = a.Int("ch", -1);
            if (ch is < 0 or >= Synthesizer.Channels) return null;
            var m = Engine.Synth.Mixer[ch];
            m.Volume = Math.Clamp(a.Float("volume", m.Volume), 0, 3);
            m.Pan = Math.Clamp(a.Float("pan", m.Pan), -1, 1);
            m.Reverb = Math.Clamp(a.Float("reverb", m.Reverb), 0, 3);
            m.Chorus = Math.Clamp(a.Float("chorus", m.Chorus), 0, 3);
            m.Mute = a.Bool("mute", m.Mute);
            m.Solo = a.Bool("solo", m.Solo);
            m.LockProgram = Math.Clamp(a.Int("program", m.LockProgram), -1, 127);
            return null;
        },
        ["mixer.reset"] = (_, _) => { foreach (var m in Engine.Synth.Mixer) { m.Volume = m.Reverb = m.Chorus = 1; m.Pan = 0; m.Mute = m.Solo = false; m.LockProgram = -1; } return MixerInfo(); },
        ["meters"] = (c, a) => { if (a.Bool("on", false)) _meterClients.Add(c); else _meterClients.Remove(c); return null; },

        // silver coins; the host decides
        ["coins"] = (_, _) => CoinInfo(),
        ["coins.fill"] = (_, a) => TopUp(a),
        ["coins.rules"] = (_, a) => ChangeRules(a),
        ["coins.answer"] = (_, a) => AnswerWish(a),
        ["coins.pin"] = (_, a) => ChangePin(a),
        ["coins.unlock"] = (_, a) => Unlock(a),
        ["coins.lock"] = (_, _) => LockCoins(),
        ["gold"] = (_, _) => AskOffer(true),
        ["gold.on"] = (_, a) => SwitchGold(a),
        ["gold.link"] = (_, a) => LinkGold(a),
        ["gold.unlink"] = (_, a) => UnlinkGold(a),
        ["gold.page"] = (_, _) => { if (_offer.Enabled) Shell?.OpenPage(_offer.Page); return null; },

        // people
        ["people"] = (_, _) => PeopleList(),
        ["person"] = (_, a) => PersonInfo(Known(a.Text("person", 40))),
        ["person.merge"] = (_, a) => MergePeople(a),
        ["person.delete"] = (_, a) => DeletePerson(a),
        ["person.pair"] = (_, a) => PairPhone(a),
        ["singer.save"] = (_, a) =>
        {
            var name = a.Text("name", 24).Trim();
            if (name.Length == 0) throw new UserError("ใส่ชื่อผู้ร้องก่อนนะคะ");
            var s = _set.Singers.Find(x => x.Id == a.Text("singer"));
            if (s is null)
            {
                if (_set.Singers.Count >= 60) throw new UserError("รายชื่อผู้ร้องเต็มแล้ว ลบชื่อเก่าออกก่อนนะคะ");
                // a guest may become a name of the house and keeps everything
                _set.Singers.Add(s = _people.ById(a.Text("singer", 40)) is { } known ? new Singer { Id = known.Id, Avatar = known.Avatar } : new Singer { Id = Guid.NewGuid().ToString("N")[..8] });
            }
            s.Name = name;
            s.Avatar = Math.Clamp(a.Int("avatar", s.Avatar), 0, 63);
            if (a.Bool("choose", true)) _set.Singer = s.Id;
            Follow(s);
            var waiting = _queue.FindAll(q => q.Person == s.Id);
            foreach (var q in waiting) { q.Singer = s.Name; q.Avatar = s.Avatar; }
            if (waiting.Count > 0) QueueChanged();
            SendPeople();
            return Singers();
        },
        ["singer.select"] = (_, a) => { _set.Singer = _set.Singers.Exists(s => s.Id == a.Text("singer")) ? a.Text("singer") : ""; return Singers(); },
        ["singer.delete"] = (_, a) => { _set.Singers.RemoveAll(s => s.Id == a.Text("singer")); if (!_set.Singers.Exists(s => s.Id == _set.Singer)) _set.Singer = ""; SendPeople(); return Singers(); },

        // program
        ["ui"] = (_, a) =>
        {
            if (!a.Element.TryGetProperty("set", out var v) || v.ValueKind != JsonValueKind.Object || v.GetRawText().Length > 20000) return null;
            foreach (var p in v.EnumerateObject()) _set.Ui[p.Name] = JsonNode.Parse(p.Value.GetRawText());
            if (_set.Ui.Count > 200) _set.Ui = [];
            Touch();
            Send(new { type = "ui", ui = _set.Ui });
            return null;
        },
        ["options"] = (_, a) =>
        {
            var check = _set.CheckLibrary;
            _set.AutoNext = a.Bool("autoNext", _set.AutoNext);
            _set.Record = a.Bool("record", _set.Record);
            _set.Announce = a.Bool("announce", _set.Announce);
            _set.LevelSongs = a.Bool("levelSongs", _set.LevelSongs);
            _set.CheckLibrary = a.Bool("checkLibrary", _set.CheckLibrary);
            _set.CheckUpdates = a.Bool("checkUpdates", _set.CheckUpdates);
            if (a.Bool("news", _set.News) is var news && news != _set.News) { _set.News = news; _xmanAt = Now; SendXman(); }
            _set.SafeBuffer = a.Bool("safeBuffer", _set.SafeBuffer);
            _set.SpeakerDelay = Math.Clamp(a.Float("speakerDelay", _set.SpeakerDelay), 0, 1);
            _set.PhoneSongs = a.Bool("phoneSongs", _set.PhoneSongs);
            if (a.Has("speaker")) _set.Speaker = a.Text("speaker");
            if (a.Has("micDevice") && a.Text("micDevice") is var mic && mic != _set.MicDevice) { _set.MicDevice = mic; ForgetRoom(); }
            if (check != _set.CheckLibrary) StartScan();
            ApplySettings(); Touch(); SendState();
            return OptionInfo();
        },
        ["devices"] = (_, _) => DeviceLists(),
        ["library.folder"] = (_, _) => PickSongFolder(),
        ["library.files"] = (_, _) => PickSongFiles(),
        ["library.find"] = (_, _) => Task.Run<object?>(async () =>
        {
            var found = SongLibrary.FindOnThisPc();
            return await OnShow(() => (object?)(_found = [.. found.Where(f => !_set.Folders.Contains(f, StringComparer.OrdinalIgnoreCase))]));
        }),
        ["library.use"] = (_, a) => { var f = _found.Find(x => x == a.Text("path", 1000)) ?? throw new UserError("ไม่พบโฟลเดอร์นี้แล้ว"); AddFolder(f); return null; },
        ["library.remove"] = (_, a) => { if (_set.Folders.RemoveAll(f => f == a.Text("path", 1000)) > 0) { Touch(); OpenLibrary(); } return null; },
        ["library.refresh"] = (_, _) => { OpenLibrary(); return null; },
        ["library.show"] = (_, _) => { Directory.CreateDirectory(Options.Songs); Shell?.OpenFolder(Options.Songs); return null; },
        ["library.stop"] = (_, _) => { _import?.Cancel(); return null; },
        ["background.pick"] = (_, _) => PickPicture("เลือกรูปพื้นหลัง", "background"),
        ["phone"] = (_, a) => TogglePhone(a),
        ["fullscreen"] = (_, a) => { Shell?.Fullscreen(a.Has("on") ? a.Bool("on", false) : null); SendState(); return null; },

        // live video
        ["air"] = (_, _) => AirInfo(),
        ["air.place"] = (_, a) => ChangePlace(a),
        ["air.look"] = (_, a) => ChangeAir(a),
        ["air.start"] = (_, _) => StartAir(),
        ["air.stop"] = (_, _) => { StopAir(); return null; },
        ["air.page"] = (_, a) => { if (AirPages.TryGetValue(a.Text("kind", 20), out var url)) Shell?.OpenLink(new Uri(url)); return null; },

        // the other screens and the cameras
        ["screens"] = (_, _) => ScreenList(),
        ["screen.on"] = (_, a) => { SwitchScreen(a.Text("screen", 40), a.Bool("on", true)); return null; },
        ["screen.show"] = (_, a) => { ChangeScreen(a); return null; },
        ["screen.names"] = (_, _) => { Shell?.NameScreens(); return null; },
        ["screen.picture"] = (_, a) => PickPicture("เลือกรูปหรือป้ายที่จะขึ้นจอ", "sign"),
        ["cam.add"] = (_, a) => AddCamera(a),
        ["cam.set"] = (_, a) => { ChangeCamera(a); return null; },
        ["cam.remove"] = (_, a) => { RemoveCamera(a.Text("cam", 40)); return null; },
        ["cam.fault"] = (_, a) => { CameraFault(a.Text("cam", 40), a.Text("text", 200)); return null; },
        ["cam.pair"] = (_, a) => PairCameras(a),
        ["cam.awake"] = (_, _) => { Relay.Wake(); return null; },
        ["cam.link"] = (c, a) => { CameraLink(c, a); return null; },
        ["cam.picture"] = (_, _) => PickPicture("เลือกรูปฉากหลัง", "behind"),
        ["cam.privacy"] = (_, _) => { Shell?.OpenCameraPrivacy(); return null; },

        // test port only: is memory still held after a full collection, or just not collected yet?
        ["memory"] = (_, _) => Options.DevPort > 0 ? new { before = GC.GetTotalMemory(false) >> 20, after = GC.GetTotalMemory(true) >> 20, committed = GC.GetGCMemoryInfo().TotalCommittedBytes >> 20, gen2 = GC.CollectionCount(2) } : null,
        // the free key and new versions
        ["license.set"] = (_, a) => Register(a),
        ["join"] = (_, _) => Join(),
        ["join.page"] = (_, _) => { if (_joinPage.Length > 0) Shell?.OpenPage(_joinPage); return null; },
        ["join.move"] = (_, _) => _joinKey.Length > 0 ? Register(_joinKey, true) : throw new UserError("หมดเวลาแล้ว กดเชื่อมบัญชีใหม่อีกครั้งนะคะ"),
        ["join.stop"] = (_, _) => { _joining?.Cancel(); return null; },
        ["license.page"] = (_, _) => { Shell?.OpenPage(Site.Page + "#free-license"); return null; },
        ["product.page"] = (_, _) => { Shell?.OpenPage(Site.Page); return null; },
        ["update.check"] = (_, _) => CheckUpdate(),
        ["update.install"] = (_, _) => InstallUpdate(),
        ["update.stop"] = (_, _) => { _updating?.Cancel(); return null; },
        ["quit"] = (_, _) => { Shell?.Quit(); return null; },
        ["log"] = (_, a) => { Log.Write("screen: " + a.Text("text", 2000).ReplaceLineEndings(" ")); return null; },
    };

    private object Init() => new
    {
        version = About.Version, build = About.Build, welcome = _set.Welcomed != true, license = LicenseInfo(), xman = XmanInfo(), update = UpdateState(), large = LargeInfo(), library = LibraryInfo(), state = StateMessage(), song = _songMessage, result = _phase is "result" or "listening" ? _result : null,
        queue = _queue, ui = _set.Ui, options = OptionInfo(), singers = Singers(), pads = PadList(), ranking = Ranking(_memory.Tonight(5), null), favourites = _memory.Favourites,
        gifts = Gifts.Select(g => new { id = g.Id, name = g.Name, price = g.Price }),
        presets = MicSettings.Presets.Select(p => new { id = p.Id, name = p.Name }),
        programs = SoundNames.Programs, drums = SoundNames.Drums, families = new { melodic = Families.MelodicNames, drum = Families.DrumNames }, devices = DeviceLists(), phone = Phone.Info(),
        screens = ScreenList(), cams = CameraInfo(), givers = Givers(), air = AirInfo(),
        people = Cards(), coins = CoinInfo(), gold = GoldInfo(), ranks = Ranks.Tiers.Select((t, i) => new { rank = i + 1, name = t.Name, points = t.Points }),
    };

    private object OptionInfo() => new
    {
        autoNext = _set.AutoNext, record = _set.Record, announce = _set.Announce, levelSongs = _set.LevelSongs, checkLibrary = _set.CheckLibrary, checkUpdates = _set.CheckUpdates, news = _set.News, safeBuffer = _set.SafeBuffer,
        speakerDelay = _set.SpeakerDelay, speaker = _set.Speaker, micDevice = _set.MicDevice, phoneSongs = _set.PhoneSongs,
    };

    private object Singers() { Touch(); var s = new { list = _set.Singers, current = _set.Singer }; Send(new { type = "singers", singers = s }); return s; }

    // ---------------------------------------------------------------- songs

    private object Row(Song s, int versions) => new
    {
        code = s.Code, title = s.Title, artist = s.Artist, key = s.Key, versions, fav = _memory.Favourites.Contains(s.Code) ? 1 : 0,
        seconds = s.Analysis.Seconds, melody = s.Analysis.Checked == 0 ? -1 : s.Analysis.HasMelody, quality = s.Analysis.Quality, lyric = s.FirstLyric,
    };

    private static SearchField Field(Args a) => a.Text("field") switch { "title" => SearchField.Title, "artist" => SearchField.Artist, "code" => SearchField.Code, "lyric" => SearchField.Lyric, _ => SearchField.All };
    private static Func<Song, bool>? Only(string filter) => filter == "melody" ? s => s.Analysis.HasMelody == 1 : null;

    /// <summary>What may have been meant by words that find little or nothing.</summary>
    private object? Near(Args a)
    {
        if (_library is not { } lib) return new { said = "", rows = Array.Empty<object>() };
        var (q, field, only) = (a.Text("q", 120), Field(a), Only(a.Text("filter")));
        return Task.Run<object?>(async () =>
        {
            var (said, hits) = lib.Nearest(q, field, 30, only);
            return await OnShow(() => (object?)new { said, rows = hits.Select(h => Row(h.Song, h.Versions)).ToList() });
        });
    }

    private object? Search(Args a)
    {
        if (_library is not { } lib) throw new UserError("คลังเพลงยังเปิดไม่เสร็จ รอสักครู่นะคะ");
        var q = a.Text("q", 120);
        var field = Field(a);
        var limit = Math.Clamp(a.Int("limit", 120), 1, 400);
        var filter = a.Text("filter");
        var codes = filter switch
        {
            "fav" => _memory.Favourites.ToList(),
            "recent" => _memory.History.AsEnumerable().Reverse().Select(h => h.Code).Distinct().Take(200).ToList(),
            "top" => _memory.History.GroupBy(h => h.Code).OrderByDescending(g => g.Count()).Select(g => g.Key).Take(200).ToList(),
            _ => null,
        };
        if (codes is not null)
        {
            var songs = codes.Select(lib.ByCode).OfType<Song>();
            if (q.Trim().Length > 0) { var set = codes.ToHashSet(StringComparer.OrdinalIgnoreCase); songs = lib.Search(q, field, limit, false, s => set.Contains(s.Code)).Select(h => h.Song); }
            return songs.Take(limit).Select(s => Row(s, 1)).ToList();
        }
        var only = Only(filter);
        return Task.Run<object?>(async () =>
        {
            var hits = lib.Search(q, field, limit, true, only);
            return await OnShow(() => (object?)hits.Select(h => Row(h.Song, h.Versions)).ToList());
        });
    }

    /// <summary>Runs a piece on the show thread and hands its result back.</summary>
    private Task<T> OnShow<T>(Func<T> f)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        Post(() => { try { done.SetResult(f()); } catch (Exception e) { done.SetException(e); } });
        return done.Task;
    }

    private (string Name, int Count)[]? _artists;

    private object? Browse()
    {
        if (_library is not { } lib) return new { artists = Array.Empty<object>(), random = Array.Empty<object>() };
        return Task.Run<object?>(async () =>
        {
            var artists = _artists ??= [.. lib.Songs.Where(s => s.Artist.Length > 1 && !s.Artist.Contains("ไม่ทราบ")).GroupBy(s => s.Artist).Select(g => (g.Key, g.Count())).OrderByDescending(g => g.Item2).Take(80)];
            var rows = new List<Song>();
            for (var i = 0; i < 400 && rows.Count < 24 && lib.Songs.Length > 0; i++)
            {
                var s = lib.Songs[Random.Shared.Next(lib.Songs.Length)];
                if (s.Analysis.Checked == 2 || s.Artist.Length < 2 || s.Title.Length < 2 || s.Analysis is { Checked: 1, Quality: < 70 } || rows.Exists(r => r.Code == s.Code)) continue;
                rows.Add(s);
            }
            return await OnShow(() => (object?)new { artists = artists.Select(a => new { name = a.Name, count = a.Count }), random = rows.Select(s => Row(s, 1)).ToList() });
        });
    }

    private object? SaveRecording()
    {
        if (_recording is not { } wav || !File.Exists(wav) || Shell is null) throw new UserError("ไม่มีเสียงที่อัดไว้ของเพลงนี้");
        _nextAt = 0;
        var name = string.Concat($"{_now?.Title} - {(_now?.Singer is { Length: > 0 } s ? s : "KaraokeX")}".Split(Path.GetInvalidFileNameChars()));
        return Task.Run<object?>(async () =>
        {
            if (await Shell.SaveFile("เก็บเสียงที่ร้อง", "MP3|*.mp3|WAV|*.wav", name) is not { } to) return new { saved = false };
            try { if (to.EndsWith(".wav", StringComparison.OrdinalIgnoreCase)) File.Copy(wav, to, true); else MediaFiles.ToMp3(wav, to); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException or InvalidOperationException) { Log.Error("save recording", e); throw new UserError("บันทึกไฟล์ไม่สำเร็จ ลองเลือกโฟลเดอร์อื่น หรือบันทึกเป็น WAV"); }
            return new { saved = true };
        });
    }

    // ---------------------------------------------------------------- microphone

    private object MicInfo() => new { on = _set.MicOn, preset = _set.MicPreset, value = _set.Mic, floor = _set.MicFloor, monitor = _set.MicToSpeakers, state = _micState, delay = (int)MathF.Round(Engine.VoiceDelay) };

    private static MicSettings Clean(MicSettings m)
    {
        static float C(float v, float low, float high) => float.IsFinite(v) ? Math.Clamp(v, low, high) : low;
        return m with
        {
            Volume = C(m.Volume, 0, 2), GateDb = C(m.GateDb, -80, -20), LowDb = C(m.LowDb, -15, 15), MidDb = C(m.MidDb, -15, 15), HighDb = C(m.HighDb, -15, 15), Compress = C(m.Compress, 0, 1),
            EchoLevel = C(m.EchoLevel, 0, 1), EchoTimeMs = C(m.EchoTimeMs, 30, 900), EchoFeedback = C(m.EchoFeedback, 0, 0.85f), EchoTone = C(m.EchoTone, 0, 1), EchoBounce = C(m.EchoBounce, 0, 1),
            ReverbLevel = C(m.ReverbLevel, 0, 1), ReverbSeconds = C(m.ReverbSeconds, 0.2f, 8), ReverbSize = C(m.ReverbSize, 0.3f, 1.5f), Double = C(m.Double, 0, 1),
        };
    }

    /// <summary>Listens to the room for two seconds and sets the level below which nothing counts as singing.</summary>
    private object? Calibrate()
    {
        if (_micState == "silent") throw new UserError("ไมค์ยังไม่มีเสียงเข้ามาเลย หาไมค์ที่ใช้ได้ก่อน แล้วค่อยตั้งระดับนะคะ");
        if (_micState != "on") throw new UserError("เปิดไมค์ก่อน แล้วลองใหม่อีกครั้งนะคะ");
        var list = new List<float>();
        _calibrate = list;
        return Task.Delay(2000).ContinueWith(_ => OnShow(() =>
        {
            _calibrate = null;
            float[] all;
            lock (list) all = [.. list.Order()];
            if (all.Length < 50 || all[^1] < -95) throw new UserError("ไมค์ไม่ส่งเสียงเข้ามา ตรวจสายหรือปุ่มเปิดไมค์");
            _set.MicFloor = Math.Clamp(all[(int)(all.Length * 0.95)] + 7, -65, -24);
            _set.Mic = _set.Mic with { GateDb = Math.Clamp(_set.MicFloor + 2, -60, -22) };
            ApplySettings(); Touch();
            return (object?)MicInfo();
        })).Unwrap();
    }

    // ---------------------------------------------------------------- sound

    private void SoundChanged() { ApplyTone(); Touch(); RebuildBank(); }

    private object SoundInfo()
    {
        var s = _set.Sound;
        return new
        {
            fonts = s.Fonts.Select(f =>
            {
                var file = new FileInfo(f.Path);
                var font = _fonts.Open(f.Path);
                return new { path = f.Path, name = Path.GetFileNameWithoutExtension(f.Path), on = f.On, mb = file.Exists ? Math.Round(file.Length / 1048576.0, 1) : 0, presets = font?.Presets.Length ?? 0, drums = font?.Presets.Any(p => p.Bank == 128) ?? false, problem = _fonts.Problem(f.Path) };
            }).ToList(),
            instruments = s.Instruments, drums = s.Drums, melodicGain = s.MelodicGain, drumGain = s.DrumGain, eq = s.Eq, tune = s.Tune, reverb = s.Reverb, chorus = s.Chorus,
            profiles = _set.Profiles.Select(p => p.Name),
            used = (_song?.Notes ?? []).Where(n => n.Channel != 9).Select(n => (int)n.Program).Distinct().Order(),
            usedDrums = (_song?.Notes ?? []).Where(n => n.Channel == 9).Select(n => (int)n.Key).Distinct().Order(),
        };
    }

    private object? AddFont() => Task.Run<object?>(async () =>
    {
        if (Shell is null || await Shell.PickFile("เลือกไฟล์ SoundFont", "SoundFont (*.sf2)|*.sf2") is not { } path) return null;
        return await OnShow(() => UseFont(path));
    });

    private List<string> _foundFonts = [];

    private object? FindFonts() => Task.Run<object?>(async () =>
    {
        var found = SoundSetup.FindOnThisPc(TimeSpan.FromSeconds(25));
        return await OnShow(() =>
        {
            _foundFonts = [.. found.Where(p => !_set.Sound.Fonts.Exists(f => f.Path.Equals(p, StringComparison.OrdinalIgnoreCase)))];
            return (object?)_foundFonts.Select(p => new { path = p, name = Path.GetFileNameWithoutExtension(p), mb = Math.Round((File.Exists(p) ? new FileInfo(p).Length : 0) / 1048576.0, 1) }).ToList();
        });
    });

    private object UseFont(string path)
    {
            if (_set.Sound.Fonts.Exists(f => f.Path.Equals(path, StringComparison.OrdinalIgnoreCase))) throw new UserError("มี SoundFont ไฟล์นี้อยู่แล้ว");
            if (_fonts.Open(path) is null) throw new UserError(_fonts.Problem(path) ?? "เปิดไฟล์นี้ไม่ได้");
            _set.Sound.Fonts.Insert(0, new FontEntry { Path = path, On = true });
            SoundChanged();
            return SoundInfo();
    }

    private object Presets(string path)
    {
        // only fonts the user added: a screen must not be able to open any file
        if (!_set.Sound.Fonts.Exists(f => f.Path.Equals(path, StringComparison.OrdinalIgnoreCase)) || _fonts.Open(path) is not { } font) throw new UserError("เปิด SoundFont นี้ไม่ได้");
        return font.Presets.OrderBy(p => p.Bank).ThenBy(p => p.Program).Select(p => new { bank = p.Bank, program = p.Program, name = p.Name.Trim() }).ToList();
    }

    private object? Preview(Args a)
    {
        var drum = a.Text("kind") == "drum";
        var number = Math.Clamp(a.Int("number", 0), 0, 127);
        var sound = _set.Sound.Copy();
        if (a.As<MapEntry>("entry") is { } e) (drum ? sound.Drums : sound.Instruments)[number] = e.Clamped();
        foreach (var m in drum ? sound.Drums.Values : sound.Instruments.Values) if (m.Font.Length > 0 && !_set.Sound.Fonts.Exists(f => f.Path.Equals(m.Font, StringComparison.OrdinalIgnoreCase))) m.Font = "";
        return Task.Run<object?>(() =>
        {
            Engine.StopSounds();
            Engine.PlaySound(SoundSetup.Preview(_fonts.Build(sound), drum, number, sound.Tune), 1.2f);
            return (object?)null; // a bare null counts as "no task", which ends as cancelled
        });
    }

    private object MixerInfo()
    {
        var song = _song;
        return Engine.Synth.Mixer.Select((m, i) =>
        {
            var notes = song?.Notes.Where(n => n.Channel == i).ToList();
            var program = notes is { Count: > 0 } ? notes.GroupBy(n => n.Program).MaxBy(g => g.Count())!.Key : -1;
            return new { ch = i, volume = m.Volume, pan = m.Pan, reverb = m.Reverb, chorus = m.Chorus, mute = m.Mute, solo = m.Solo, program, locked = m.LockProgram, notes = notes?.Count ?? 0, guide = song?.MelodyChannel == i };
        });
    }

    // ---------------------------------------------------------------- program

    /// <summary>Copies a picture into the user's folder, where the pages may read it. One is kept for each use, except signs: every screen may have its own.</summary>
    private object? PickPicture(string title, string use) => Task.Run<object?>(async () =>
    {
        if (Shell is null || await Shell.PickFile(title, "รูปภาพ (*.jpg;*.png;*.webp)|*.jpg;*.jpeg;*.png;*.webp") is not { } path) return null;
        try
        {
            if (new FileInfo(path).Length > 40 << 20) throw new UserError("รูปใหญ่เกิน 40 MB เลือกรูปที่เล็กกว่านี้นะคะ");
            var used = await OnShow(() => _set.Screens.Select(s => s.Ui).Concat(_set.Cameras.Select(c => c.Look)).Append(_set.Ui).Select(j => j.ToJsonString()).ToList());
            foreach (var old in Directory.EnumerateFiles(UserFolder, use + "-*")) if (use == "background" || !used.Exists(j => j.Contains(Path.GetFileName(old)))) File.Delete(old);
            var name = $"{use}-{DateTime.Now.Ticks:x}{Path.GetExtension(path).ToLowerInvariant()}";
            File.Copy(path, Path.Combine(UserFolder, name));
            return new { name };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("picture", e); throw new UserError("คัดลอกรูปนี้ไม่ได้ ลองเลือกรูปอื่น"); }
    });

    private object? TogglePhone(Args a)
    {
        var on = a.Bool("on", true);
        if (a.Bool("renew", false)) { _set.PhoneToken = PhoneServer.NewToken(); Touch(); }
        return Task.Run<object?>(async () =>
        {
            if (on) await Phone.Start(_set.PhoneToken); else await Phone.Stop();
            return await OnShow(() => { SendState(); var i = Phone.Info(); Send(new { type = "phone", phone = i }); return (object?)i; });
        });
    }

    // what the phones may do; called from the web server's threads, more in Show.Coins.cs
    internal async Task<object> PhoneSearch(string q)
    {
        if (!_set.PhoneSongs || _library is not { } lib) return Array.Empty<object>();
        var (near, said, hits) = await Task.Run(() =>
        {
            if (lib.Search(q, SearchField.All, 40) is { Count: > 0 } exact) return (false, "", exact);
            var (other, like) = lib.Nearest(q);
            return (true, other, like);
        });
        return hits.Select(h => new { code = h.Song.Code, title = h.Song.Title, artist = h.Song.Artist, near, said });
    }

    internal Task PhoneBook(Caller c, string code) => OnShow(() =>
    {
        var p = Somebody(c);
        if (!_set.PhoneSongs) throw new UserError("เจ้าของเครื่องปิดการจองเพลงจากมือถือไว้");
        if (_queue.Any(q => q.Guest == c.Mark && q.Code == code)) throw new UserError("คุณจองเพลงนี้ไว้แล้ว");
        if (_queue.Count(q => q.Phone) >= 100) throw new UserError("คิวจากมือถือเต็มแล้ว รอสักพักแล้วจองใหม่นะ");
        if (_queue.Count(q => q.Guest == c.Mark) >= 3) throw new UserError("จองได้คนละ 3 เพลง รอให้ร้องก่อนแล้วค่อยจองเพิ่มนะ");
        var item = Enqueue(code, null, false, p, c.Mark);
        Toast($"{p.Name} จองเพลง “{item.Title}” จากมือถือ");
        return true;
    });

    /// <summary>A guest can take back only the songs that the same phone booked.</summary>
    internal Task PhoneCancel(int uid, string mark) => OnShow(() =>
    {
        if (_queue.RemoveAll(q => q.Uid == uid && q.Guest == mark) > 0) QueueChanged();
        return true;
    });
}

using System.Text.Json;
using System.Text.RegularExpressions;

namespace KaraokeX.App;

/// <summary>News banners and the songs of XMAN Studio. Kept on this PC, so the last known ones are there offline too.</summary>
internal sealed partial class Show
{
    private const int MostSongs = 5000, MostPictures = 1200;
    private static readonly string[] SongKinds = [".emk", ".mid", ".midi", ".kar", ".zip"];

    private Feed _feed = new([], []);
    private Catalog _catalog = new([]);
    private Dictionary<int, XmanSong> _videos = [], _files = [];
    /// <summary>Pictures that are on this PC: checksum to file name.</summary>
    private Dictionary<string, string> _pictures = [];
    private long _xmanAt = Now + 3_000, _xmanAsked = -1_000_000;
    private bool _xmanBusy, _getting;
    private string _xmanProblem = "";

    private string XmanFolder => Path.Combine(Options.Data, "xman");

    [GeneratedRegex("^[0-9a-f]{64}$")] private static partial Regex Sum();

    private void LoadXman()
    {
        foreach (var f in Directory.EnumerateFiles(UserFolder, "xm-*.*")) if (Path.GetFileNameWithoutExtension(f)[3..] is var sum && Sum().IsMatch(sum)) _pictures[sum] = Path.GetFileName(f);
        try { _feed = Json.Load<Kept>(Path.Combine(XmanFolder, "feed.json")) is { Body.Length: > 0 } f ? ReadFeed(f.Body) : _feed; } catch (JsonException) { }
        try { if (Json.Load<Kept>(Path.Combine(XmanFolder, "catalog.json")) is { Body.Length: > 0 } c) UseCatalog(ReadCatalog(c.Body)); } catch (JsonException) { }
        ClearDownloads();
    }

    private static string Cut(string? s, int most) => s is null ? "" : s.Length > most ? s[..most] : s;

    private static Feed ReadFeed(string body)
    {
        var f = JsonSerializer.Deserialize<Feed>(body, Site.Snake) ?? new Feed([], []);
        return new Feed([.. (f.Banners ?? []).Where(b => b is not null).OrderBy(b => b.Sort).ThenBy(b => b.Id).Take(20)], [.. (f.Rules ?? []).Where(r => !string.IsNullOrWhiteSpace(r)).Select(r => Cut(r, 400)).Take(20)]);
    }

    private static Catalog ReadCatalog(string body)
    {
        var room = MostSongs;
        var list = new List<Category>();
        foreach (var c in (JsonSerializer.Deserialize<Catalog>(body, Site.Snake)?.Categories ?? []).Where(c => c is { Slug.Length: > 0, Name.Length: > 0 }).OrderBy(c => c.Sort).Take(200))
        {
            List<XmanSong> songs = [.. (c.Songs ?? []).Where(s => s is { Id: > 0, Title.Length: > 0, Kind: "video" or "file" }).OrderBy(s => s.Sort).ThenBy(s => s.Id).Take(room)];
            room -= songs.Count;
            list.Add(c with { Songs = songs });
        }
        return new Catalog(list);
    }

    private void UseCatalog(Catalog c)
    {
        _catalog = c;
        var open = c.Categories!.Where(x => x.Status == "open").SelectMany(x => x.Songs!).DistinctBy(s => s.Id).ToList();
        _videos = open.Where(s => s.Kind == "video").ToDictionary(s => s.Id);
        _files = open.Where(s => s.Kind == "file").ToDictionary(s => s.Id);
    }

    private string PictureName(Picture? p) => p?.Sha256 is { } sum && _pictures.TryGetValue(sum, out var name) ? name : "";

    private object XmanInfo() => new
    {
        busy = _xmanBusy, problem = _xmanProblem, rules = _feed.Rules,
        // the screen looks at the dates itself: it may stay open for days
        banners = !_set.News ? [] : _feed.Banners!.Select(b => new { id = b.Id, title = Cut(b.Title, 200), body = Cut(b.Body, 600), image = PictureName(b.Image), link = WebLink(b.Link) is not null, button = Cut(b.Button, 40), from = b.StartsAt ?? 0, to = b.EndsAt ?? 0 })
            .Where(b => b.title.Length + b.body.Length + b.image.Length > 0),
        categories = _catalog.Categories!.Select(c => new
        {
            slug = c.Slug, name = Cut(c.Name, 100), description = Cut(c.Description, 400), pack = c.Kind == "pack", inter = c.Region == "inter", open = c.Status == "open", month = c.PriceMonth, year = c.PriceYear, cover = PictureName(c.Cover), count = Math.Max(c.Count, c.Songs!.Count),
            songs = c.Songs.Select(s => new { id = s.Id, code = Cut(s.Code, 12), title = Cut(s.Title, 200), artist = Cut(s.Artist, 200), video = s.Kind == "video", seconds = s.Seconds, cover = PictureName(s.Cover), have = _memory.Xman.Contains(s.Id) }),
        }),
    };
    private void SendXman() => Send(new { type = "xman", xman = XmanInfo() });

    // ---------------------------------------------------------------- asking the site

    /// <summary>By itself once an hour, between songs; at once when somebody opens the page.</summary>
    private void AskXman(bool wanted)
    {
        if (_xmanBusy) return;
        if (!wanted && (_playing || _phase == "loading")) { _xmanAt = Now + 60_000; return; }
        _xmanAt = Now + 3_600_000;
        if (!wanted && !_set.News || Now - _xmanAsked < 20_000) return;
        _xmanAsked = Now;
        _xmanBusy = true;
        if (wanted) SendXman();
        Task.Run(async () =>
        {
            var problem = "";
            try
            {
                await Renew("feed", ReadFeed, f => _feed = f);
                await Renew("catalog", ReadCatalog, UseCatalog);
                await OnShow(() => { SendXman(); return true; });
                await GetPictures();
            }
            catch (Exception e) { Log.Write("xman: " + e.Message); problem = "ติดต่อ XMAN Studio ไม่ได้ตอนนี้ แสดงรายการล่าสุดที่เก็บไว้ในเครื่อง"; }
            Post(() => { _xmanBusy = false; _xmanProblem = problem; if (problem.Length > 0) _xmanAt = Now + 300_000; SendXman(); });
        });
    }

    private async Task Renew<T>(string name, Func<string, T> read, Action<T> use)
    {
        var path = Path.Combine(XmanFolder, name + ".json");
        if (await _site.Fetch(name, Json.Load<Kept>(path).Tag) is not { } fresh) return;
        var value = read(fresh.Body); // a broken answer must not replace a good one
        Json.Save(path, fresh);
        await OnShow(() => { use(value); return true; });
    }

    private async Task GetPictures()
    {
        var wanted = await OnShow(() => _feed.Banners!.Select(b => b.Image).Concat(_catalog.Categories!.Select(c => c.Cover)).Concat(_catalog.Categories!.SelectMany(c => c.Songs!).Select(s => s.Cover))
            .OfType<Picture>().Where(p => p.Url is not null && p.Sha256 is not null && Sum().IsMatch(p.Sha256)).DistinctBy(p => p.Sha256).Take(MostPictures).ToList());
        var have = await OnShow(() => _pictures.Keys.ToHashSet());
        var fresh = 0;
        foreach (var p in wanted.Where(p => !have.Contains(p.Sha256!)))
        {
            try
            {
                var data = await _site.Load(p.Url!, p.Sha256!, 4 << 20);
                if (PictureKind(data) is not { } kind) continue;
                var name = $"xm-{p.Sha256}.{kind}";
                SafeFile(Path.Combine(UserFolder, name), data);
                await OnShow(() => { _pictures[p.Sha256!] = name; if (++fresh % 12 == 0) SendXman(); return true; });
            }
            catch (Exception e) when (e is HttpRequestException or OperationCanceledException or InvalidDataException or IOException or UnauthorizedAccessException) { Log.Write("picture: " + e.Message); }
        }
        // pictures nobody shows any more
        var keep = wanted.Select(p => p.Sha256!).ToHashSet();
        foreach (var sum in have.Where(s => !keep.Contains(s)))
        {
            var name = await OnShow(() => _pictures.Remove(sum, out var n) ? n : "");
            try { if (name.Length > 0) File.Delete(Path.Combine(UserFolder, name)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }

        static void SafeFile(string path, byte[] data) { var part = path + ".part"; File.WriteAllBytes(part, data); File.Move(part, path, true); }
    }

    /// <summary>What the bytes say, whatever the site calls them.</summary>
    private static string? PictureKind(ReadOnlySpan<byte> d) =>
        d.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47]) ? "png" : d.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]) ? "jpg" : d.Length > 12 && d.StartsWith("RIFF"u8) && d[8..].StartsWith("WEBP"u8) ? "webp" : null;

    /// <summary>Only a plain secure web address may leave the program.</summary>
    private static Uri? WebLink(string? link) => Uri.TryCreate(link, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps && u.UserInfo.Length == 0 ? u : null;

    private object? OpenBanner(int id)
    {
        if (WebLink(_feed.Banners!.Find(b => b.Id == id)?.Link) is { } u) Shell?.OpenLink(u);
        return null;
    }

    // ---------------------------------------------------------------- opening a song

    /// <summary>Asks the site for a song. Runs off the show thread; fails with a text for the user.</summary>
    private async Task<OpenSong> OpenOnSite(int id)
    {
        var (key, rights) = await OnShow(() => (_license.Key, _rights is { } r && r.Until > DateTimeOffset.UtcNow ? r : null));
        if (key.Length == 0) throw NeedKey();
        var code = "";
        if (rights is null) (rights, code) = await RenewRights(key);
        OpenSong? song = null;
        if (rights is not null) (song, code) = await _site.Open(id, key);
        if (song is not null) return song;
        Log.Write($"xman song {id}: {code}");
        if (code is "LICENSE_REQUIRED" or "INVALID_LICENSE" or "LICENSE_REVOKED" or "OTHER_DEVICE") throw NeedKey();
        throw new UserError(code switch
        {
            "PACK_REQUIRED" => "เพลงนี้อยู่ในแพ็กที่ยังไม่เปิดขาย",
            "GONE" => "เพลงนี้ไม่มีให้เล่นแล้ว",
            "BAD_PERMIT" => "ตรวจสิทธิ์ไลเซนส์ไม่ผ่าน ลองอัปเดตโปรแกรมเป็นเวอร์ชันล่าสุดนะคะ",
            _ => "เพลงจาก XMAN ต้องต่ออินเทอร์เน็ต ตรวจการเชื่อมต่อแล้วลองใหม่นะคะ",
        });
    }

    private UserError NeedKey(string why = "เพลงนี้ร้องฟรีเมื่อมีไลเซนส์")
    {
        Post(() => Send(new { type = "license.need" }));
        return new UserError(why + " กดรับไลเซนส์ฟรีก่อนนะคะ");
    }

    private void ClearDownloads()
    {
        var folder = Path.Combine(XmanFolder, "downloads");
        try { if (Directory.Exists(folder)) foreach (var f in Directory.EnumerateFiles(folder)) File.Delete(f); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Downloads a song file and brings it into the library like any other file.</summary>
    private object? GetSong(int id)
    {
        if (!_files.TryGetValue(id, out var song)) throw new UserError("ไม่พบเพลงนี้แล้ว");
        if (_getting || _import is not null) throw new UserError("กำลังโหลดเพลงอยู่ รอให้เสร็จก่อนนะคะ");
        _getting = true;
        ClearDownloads();
        return Task.Run<object?>(async () =>
        {
            try
            {
                var open = await OpenOnSite(id);
                var kind = Path.GetExtension(open.Name).ToLowerInvariant();
                if (open.Kind != "file" || !SongKinds.Contains(kind)) throw new UserError("ไฟล์เพลงนี้เปิดไม่ได้");
                byte[] data;
                try { data = await _site.Load(open.Url, open.Sha256, 32 << 20); }
                catch (Exception e) when (e is HttpRequestException or OperationCanceledException or InvalidDataException or IOException) { Log.Write("xman song: " + e.Message); throw new UserError("โหลดเพลงไม่สำเร็จ ลองใหม่อีกครั้งนะคะ"); }
                var name = string.Concat($"{Cut(song.Title, 60)} - {Cut(song.Artist, 40)}".Split(Path.GetInvalidFileNameChars())).Trim(' ', '.', '-');
                var path = Path.Combine(Directory.CreateDirectory(Path.Combine(XmanFolder, "downloads")).FullName, (name.Length > 0 ? name : "xman-" + id) + kind);
                await File.WriteAllBytesAsync(path, data);
                return await OnShow(() =>
                {
                    ImportFiles([path]);
                    if (!_memory.Xman.Contains(id)) { _memory.Xman.Add(id); TouchMemory(); }
                    SendXman();
                    return (object?)true;
                });
            }
            finally { Post(() => _getting = false); }
        });
    }
}

using System.Security.Cryptography;
using System.Text;
using KaraokeX.App.Air;

namespace KaraokeX.App;

/// <summary>Live video to YouTube, Facebook, TikTok or any other site that takes RTMP.</summary>
internal sealed partial class Show
{
    public const string AirScreen = "air";
    private static readonly string[] AirKinds = ["youtube", "facebook", "tiktok", "other"];
    /// <summary>TikTok gives every account its own address.</summary>
    private static readonly Dictionary<string, string> AirServers = new() { ["youtube"] = "rtmps://a.rtmps.youtube.com:443/live2", ["facebook"] = "rtmps://live-api-s.facebook.com:443/rtmp/" };
    /// <summary>Where the user finds the key.</summary>
    private static readonly Dictionary<string, string> AirPages = new() { ["youtube"] = "https://studio.youtube.com/channel/UC/livestreaming", ["facebook"] = "https://www.facebook.com/live/producer", ["tiktok"] = "https://livecenter.tiktok.com/" };

    private volatile Broadcast? _air;
    private long _airAt, _airBytesAt;
    private long[] _airBytes = [];
    private int[] _airKbps = [];

    public bool IsOnAir => _air is not null;

    private AirPlace Place(string kind)
    {
        if (!AirKinds.Contains(kind)) throw new UserError("ไม่รู้จักปลายทางนี้");
        if (_set.Air.Places.Find(p => p.Kind == kind) is { } known) return known;
        var fresh = new AirPlace { Kind = kind };
        _set.Air.Places.Add(fresh);
        return fresh;
    }

    private AirFormat AirSize()
    {
        var (w, h, kbps) = _set.Air.Quality switch { "sd" => (848, 480, 1200), "fhd" => (1920, 1080, 4500), _ => (1280, 720, 3000) };
        return _set.Air.Upright ? new AirFormat(h, w, 30, kbps) : new AirFormat(w, h, 30, kbps);
    }

    private object AirInfo()
    {
        var air = _air;
        return new
        {
            on = air is not null, upright = _set.Air.Upright, quality = _set.Air.Quality, processor = _set.Air.Processor,
            places = AirKinds.Select(k =>
            {
                var p = _set.Air.Places.Find(p => p.Kind == k);
                var i = air is null ? -1 : air.Lines.ToList().FindIndex(l => l.Kind == k);
                var line = i < 0 ? null : air!.Lines[i];
                // the key itself never goes back to a screen
                return new
                {
                    kind = k, on = p?.On ?? false, key = p?.Key.Length > 0, server = p?.Server ?? "", standard = AirServers.GetValueOrDefault(k, ""), state = line?.State ?? "", fault = line?.Fault ?? "",
                    seconds = line is { LiveSince: > 0 } ? (Now - line.LiveSince) / 1000 : 0, kbps = i >= 0 && i < _airKbps.Length ? _airKbps[i] : 0, dropped = line?.Dropped ?? 0,
                };
            }),
        };
    }

    private void SendAir() => Send(new { type = "air", air = AirInfo() });

    private object? ChangePlace(Args a)
    {
        var p = Place(a.Text("kind", 20));
        if (_air is not null) throw new UserError("หยุดถ่ายทอดสดก่อน แล้วค่อยเปลี่ยนปลายทางนะคะ");
        if (a.Has("server"))
        {
            var server = a.Text("server", 500).Trim();
            if (server.Length > 0 && AirServer.Parse(server) is null) throw new UserError("ที่อยู่เซิร์ฟเวอร์ต้องขึ้นต้นด้วย rtmp:// หรือ rtmps://");
            p.Server = server;
        }
        if (a.Has("key"))
        {
            var key = a.Text("key", 1000).Trim();
            if (key.Contains("://")) throw new UserError("นี่คือที่อยู่เซิร์ฟเวอร์ ไม่ใช่คีย์สตรีม ให้คัดลอกอีกช่องหนึ่งนะคะ");
            if (key.Any(c => char.IsWhiteSpace(c) || char.IsControl(c))) throw new UserError("คีย์สตรีมต้องไม่มีช่องว่าง ลองคัดลอกใหม่อีกครั้งนะคะ");
            p.Key = key.Length == 0 ? "" : Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(key), null, DataProtectionScope.CurrentUser));
            p.On = key.Length > 0;
        }
        p.On = a.Bool("on", p.On);
        Touch();
        SendAir();
        return null;
    }

    private static string OpenKey(string box)
    {
        if (box.Length == 0) return "";
        try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(box), null, DataProtectionScope.CurrentUser)); }
        catch (Exception e) when (e is CryptographicException or FormatException) { Log.Write("stream key: " + e.Message); return ""; } // settings from another PC
    }

    private object? ChangeAir(Args a)
    {
        if (_air is not null) throw new UserError("หยุดถ่ายทอดสดก่อน แล้วค่อยเปลี่ยนนะคะ");
        _set.Air.Upright = a.Bool("upright", _set.Air.Upright);
        _set.Air.Processor = a.Bool("processor", _set.Air.Processor);
        if (a.Text("quality", 5) is "sd" or "hd" or "fhd") _set.Air.Quality = a.Text("quality", 5);
        Touch();
        SendAir();
        SendScreens();
        return null;
    }

    private static string AirName(string kind) => kind switch { "youtube" => "YouTube", "facebook" => "Facebook", "tiktok" => "TikTok", _ => "ปลายทางอื่น" };

    private object? StartAir()
    {
        if (_air is not null) return null;
        if (Shell is null) throw new UserError("ถ่ายทอดสดได้จากหน้าต่างโปรแกรมเท่านั้น");
        var to = new List<AirTarget>();
        foreach (var p in _set.Air.Places.Where(p => p.On))
        {
            var key = OpenKey(p.Key);
            if (key.Length == 0) throw new UserError($"ใส่คีย์สตรีมของ {AirName(p.Kind)} ก่อนนะคะ");
            var server = AirServer.Parse(p.Server.Length > 0 ? p.Server : AirServers.GetValueOrDefault(p.Kind, "")) ?? throw new UserError($"ใส่ที่อยู่เซิร์ฟเวอร์ของ {AirName(p.Kind)} ก่อนนะคะ");
            to.Add(new AirTarget(p.Kind, server, key));
        }
        if (to.Count == 0) throw new UserError("เลือกปลายทางอย่างน้อยหนึ่งที่ก่อนนะคะ");
        var size = AirSize();
        _airBytes = new long[to.Count];
        _airKbps = new int[to.Count];
        _airBytesAt = Now;
        _airAt = Now + 1000;
        Log.Write($"live video: start {size.Width}x{size.Height} {size.Kbps} kbit/s to {string.Join(", ", to.Select(t => t.Kind))}");
        _air = new Broadcast(Engine, size, to, () => Post(SendAir), (what, value) => Shell?.ClickAir($"kxAir?.{what}({value})"), _ => AirFailed("Windows เครื่องนี้ไม่มีตัวทำเสียง AAC ถ้าเป็น Windows รุ่น N ให้ติดตั้ง Media Feature Pack ก่อนนะคะ"));
        Shell.OpenAir(size.Width, size.Height);
        SendAir();
        SendScreens();
        return null;
    }

    private void StopAir()
    {
        if (_air is not { } air) return;
        _air = null;
        Log.Write("live video: stop");
        Shell?.CloseAir();
        Task.Run(air.Dispose);
        SendAir();
        SendScreens();
    }

    public void AirFailed(string text) => Post(() =>
    {
        if (_air is null) return;
        StopAir();
        Toast(text, "error");
    });

    private void AirTick()
    {
        _airAt = Now + 1000;
        var air = _air!;
        air.Tick();
        if (Now - air.PictureAt > 25_000) { AirFailed("ภาพสำหรับถ่ายทอดหยุดไป ลองเริ่มใหม่ หรือเลือกให้ซีพียูทำวีดีโอแทนการ์ดจอนะคะ"); return; }
        if (air.Lines.All(l => l.State == "failed")) { SendAir(); StopLost(air); return; }
        var span = Math.Max(1, Now - _airBytesAt);
        if (span > 1900)
        {
            for (var i = 0; i < air.Lines.Count; i++) { var sent = air.Lines[i].Sent; _airKbps[i] = (int)((sent - _airBytes[i]) * 8 / span); _airBytes[i] = sent; }
            _airBytesAt = Now;
        }
        SendAir();
    }

    /// <summary>No site takes the picture any more. The reason stays on the page until the next start.</summary>
    private void StopLost(Broadcast air)
    {
        var why = string.Join(" · ", air.Lines.Select(l => $"{AirName(l.Kind)}: {AirFault(l.Fault)}"));
        StopAir();
        Toast("ถ่ายทอดสดหยุดแล้ว " + why, "error");
    }

    private static string AirFault(string kind) => kind switch
    {
        "refused" => "ไม่รับคีย์นี้ คัดลอกคีย์ใหม่จากหน้าเว็บแล้วลองอีกครั้ง",
        "certificate" => "ใบรับรองของเซิร์ฟเวอร์ไม่ถูกต้อง ตรวจที่อยู่และเวลาของเครื่อง",
        "unreachable" => "ติดต่อเซิร์ฟเวอร์ไม่ได้ ตรวจอินเทอร์เน็ตและที่อยู่",
        "picture" => "ไม่มีภาพส่งออกมา",
        _ => "การเชื่อมต่อหลุด",
    };

    /// <summary>
    /// Messages of the hidden screen. They come thirty times a second and do not have to wait for the show.
    /// False: an ordinary command.
    /// </summary>
    private bool FromAir(Args a)
    {
        var cmd = a.Text("cmd", 40);
        if (!cmd.StartsWith("feed.", StringComparison.Ordinal)) return false;
        if (_air is not { } air) return true;
        try
        {
            switch (cmd)
            {
                case "feed.ready":
                    var f = air.Format;
                    Shell?.ClickAir($"kxAir.start({Json.Text(new { width = f.Width, height = f.Height, rate = f.Rate, kbps = air.Kbps, processor = _set.Air.Processor })})");
                    break;
                case "feed.head": air.Head(a.Element.GetProperty("b").GetBytesFromBase64()); break;
                case "feed.picture": air.Picture(a.Element.GetProperty("t").GetInt64(), a.Bool("key", false), a.Element.GetProperty("b").GetBytesFromBase64()); break;
                case "feed.log": Log.Write("live video page: " + a.Text("text")); break;
                case "feed.failed": Log.Write("live video page: " + a.Text("text")); AirFailed("เครื่องนี้ทำวีดีโอสำหรับถ่ายทอดไม่ได้ ลองลดความละเอียด หรือเลือกให้ซีพียูทำวีดีโอนะคะ"); break;
            }
        }
        catch (Exception e) when (e is KeyNotFoundException or InvalidOperationException or FormatException) { Log.Error("live video page", e); }
        return true;
    }
}

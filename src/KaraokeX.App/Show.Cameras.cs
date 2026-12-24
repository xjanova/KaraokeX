using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace KaraokeX.App;

/// <summary>
/// The cameras on stage. A camera of this PC is opened by the pages themselves; a phone sends its picture to each page
/// that wants it, and the show only carries the few messages with which the two find each other.
/// </summary>
internal sealed partial class Show
{
    private const int MaxPhones = 4;

    /// <summary>Came counts how often the phone came or said goodbye: a new page in the phone needs new connections.</summary>
    private sealed class PhoneCamera { public bool Live, Left; public int Width, Height, Came; }

    private readonly Dictionary<string, PhoneCamera> _phoneCameras = [];
    /// <summary>One line for each page that shows a phone: its number, the camera, and the page.</summary>
    private readonly Dictionary<string, (string Camera, IClient Page)> _cameraLines = [];
    private readonly Dictionary<string, string> _cameraFaults = [];
    private long _camerasAt = long.MaxValue;
    private string _cameraToken = "";
    /// <summary>The owner wants the code of this PC, though the site offers one.</summary>
    private bool _cameraHome;
    /// <summary>Phones the owner has taken off. One that only wakes up does not come back by itself; somebody has to open the camera again.</summary>
    private readonly HashSet<string> _sentAway = [];

    private static bool IsPhone(string id) => id.StartsWith("tel-", StringComparison.Ordinal);
    private CameraSetup CameraOf(string id) => _set.Cameras.Find(c => c.Id == id) ?? throw new UserError("ไม่พบกล้องนี้แล้ว");

    private object CameraInfo() => new
    {
        pair = PairInfo(), atOnce = _set.CameraAtOnce,
        list = _set.Cameras.Select(c =>
        {
            var phone = _phoneCameras.GetValueOrDefault(c.Id);
            return new { id = c.Id, name = c.Name, phone = IsPhone(c.Id), device = c.Device, label = c.Label, on = c.On, look = c.Look, live = phone?.Live ?? !IsPhone(c.Id), came = phone?.Came ?? 0, web = IsPhone(c.Id) && Relay.Knows(c.Id[4..]), width = phone?.Width ?? 0, height = phone?.Height ?? 0, fault = _cameraFaults.GetValueOrDefault(c.Id, "") };
        }).ToList(),
    };

    /// <summary>The code to scan: the one of the site, which brings no warning, or the one of this PC.</summary>
    private object PairInfo()
    {
        var site = Relay.Url is not null && (!_cameraHome || Cameras.Url is null);
        var url = site ? Relay.Url : Cameras.Url;
        return new { on = url is not null, url, site, lost = site && Relay.Lost, offered = Relay.Offered, problem = site ? "" : Cameras.Problem };
    }

    private void SendCameras() => Send(new { type = "cams", cams = CameraInfo() });

    [GeneratedRegex(@"\s*\([0-9a-f]{4}:[0-9a-f]{4}\)\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex UsbNumber();

    private object AddCamera(Args a)
    {
        var device = a.Text("device", 200);
        var label = a.Text("label", 200);
        if (device.Length == 0) throw new UserError("ไม่พบกล้องนี้แล้ว ตรวจสาย USB แล้วค้นหาใหม่นะคะ");
        // the same camera may get a new number from the browser; its name tells
        var c = _set.Cameras.Find(x => x.Device == device) ?? _set.Cameras.Find(x => label.Length > 0 && x.Label == label && a.Bool("moved", false));
        if (c is null)
        {
            if (_set.Cameras.Count(x => !IsPhone(x.Id)) >= 8) throw new UserError("เพิ่มกล้องได้ 8 ตัว เอากล้องที่ไม่ใช้ออกก่อนนะคะ");
            var name = UsbNumber().Replace(label, "").Trim();
            _set.Cameras.Add(c = new CameraSetup { Id = "usb-" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(device)))[..10], Name = name.Length > 0 ? name : "กล้อง USB", On = true });
        }
        c.Device = device;
        c.Label = label;
        _cameraFaults.Remove(c.Id);
        Touch();
        SendCameras();
        return new { cam = c.Id };
    }

    private void ChangeCamera(Args a)
    {
        if (a.Has("atOnce")) _set.CameraAtOnce = a.Bool("atOnce", true);
        if (a.Text("cam", 40) is { Length: > 0 } id)
        {
            var c = CameraOf(id);
            if (a.Text("name", 40).Trim() is { Length: > 0 } name) c.Name = name;
            if (a.Has("on")) { c.On = a.Bool("on", true); if (IsPhone(id)) TellPhone(id, new { t = "air", on = c.On }); }
            Merge(c.Look, a);
        }
        Touch();
        SendCameras();
    }

    private void RemoveCamera(string id)
    {
        if (_set.Cameras.RemoveAll(c => c.Id == id) == 0) return;
        _cameraFaults.Remove(id);
        // one that has left by itself needs no goodbye: it would hear it at its next visit
        if (IsPhone(id) && _phoneCameras.Remove(id, out var phone) && !phone.Left) { _sentAway.Add(id); TellPhone(id, new { t = "end" }); }
        Touch();
        SendCameras();
    }

    /// <summary>A page could not open a camera of this PC (empty text: now it could).</summary>
    private void CameraFault(string id, string text)
    {
        if (_cameraFaults.GetValueOrDefault(id, "") == text || !_set.Cameras.Exists(c => c.Id == id)) return;
        if (text.Length > 0) _cameraFaults[id] = text; else _cameraFaults.Remove(id);
        SendCameras();
    }

    // ---------------------------------------------------------------- phones

    private object? PairCameras(Args a)
    {
        var on = a.Bool("on", true);
        // a new code each time the program starts: who was here last week cannot come on stage from the street
        var renew = a.Bool("renew", false);
        if (_cameraToken.Length == 0 || renew) _cameraToken = LanServer.NewToken();
        if (a.Has("home")) _cameraHome = a.Bool("home", false);
        if (!on) foreach (var id in _phoneCameras.Keys.ToList()) RemoveCamera(id);
        // whoever came with an old code is out, on whichever way
        else if (renew) foreach (var p in _phoneCameras.Values) { p.Live = false; p.Left = true; p.Came++; }
        var (token, home) = (_cameraToken, _cameraHome);
        return Task.Run<object?>(async () =>
        {
            if (!on) { await Relay.Stop(); await Task.Delay(400); await Cameras.Stop(); } // the phones should still hear that it is over
            else if (home) { if (renew) await Relay.Stop(); await Cameras.Start(token); }
            // while both ways are open, both get a new code
            else if (!await Relay.Start(renew) || renew && Cameras.Url is not null) await Cameras.Start(token);
            return await OnShow(() => { SendCameras(); return (object?)PairInfo(); });
        });
    }

    /// <summary>The site answers again, or no more; called from the relay's threads.</summary>
    internal void CameraRoomChanged() => Post(SendCameras);

    /// <summary>The code of the site is not valid any more: another one takes its place, from the site or from this PC.</summary>
    internal void CameraRoomGone(bool again) => Post(() =>
    {
        if (!again) _cameraHome = true;
        var (token, home) = (_cameraToken, _cameraHome);
        Task.Run(async () => { if (home || !await Relay.Start(false)) await Cameras.Start(token); Post(SendCameras); });
    });

    private long _told;

    /// <summary>
    /// A word to a phone, numbered by the clock: the phone hears once what reaches it twice, and a goodbye that is still
    /// waiting from its last visit does not end the next one.
    /// </summary>
    private void TellPhone(string camera, object data)
    {
        var m = JsonSerializer.SerializeToNode(data, Json.Options)!.AsObject();
        m["n"] = _told = Math.Max(_told + 1, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        var (mark, text) = (camera[4..], m.ToJsonString(Json.Options));
        if (!Cameras.Say(mark, text)) Relay.Say(mark, text);
    }

    /// <summary>A phone said something; called from the web server's threads.</summary>
    internal void PhoneCameraSaid(string mark, Args a) => Post(() =>
    {
        var id = "tel-" + mark;
        var kind = a.Text("t", 10);
        if (kind == "hello") { PhoneCameraCame(id, a); return; }
        if (!_phoneCameras.TryGetValue(id, out var phone)) { if (kind != "bye") TellPhone(id, new { t = "who" }); return; }
        switch (kind)
        {
            case "offer":
            case "gone":
                var peer = a.Text("peer", 40);
                if (_cameraLines.TryGetValue(peer, out var line) && line.Camera == id) line.Page.Send(Json.Text(new { type = "cam.link", cam = id, peer, sdp = a.Text("sdp", 16_000), gone = kind == "gone" }));
                break;
            case "size":
                phone.Width = Math.Clamp(a.Int("w", 0), 0, 8000);
                phone.Height = Math.Clamp(a.Int("h", 0), 0, 8000);
                SendCameras();
                break;
            case "bye":
                phone.Live = false;
                phone.Left = true;
                phone.Came++;
                SendCameras();
                break;
        }
    });

    private void PhoneCameraCame(string id, Args a)
    {
        // "back": nobody pressed anything, the phone speaks up again after a sleep or a time without the internet
        if (!a.Bool("back", false)) _sentAway.Remove(id);
        else if (_sentAway.Contains(id)) { TellPhone(id, new { t = "end" }); return; }
        // only the letters had stopped, not its picture
        else if (a.Bool("still", false) && _phoneCameras.TryGetValue(id, out var known) && known.Live) { TellPhone(id, new { t = "air", on = CameraOf(id).On }); return; }
        if (_phoneCameras.Count(p => p.Key != id && p.Value.Live) >= MaxPhones) { TellPhone(id, new { t = "full" }); return; }
        if (!_phoneCameras.TryGetValue(id, out var phone)) _phoneCameras[id] = phone = new PhoneCamera();
        var c = _set.Cameras.Find(x => x.Id == id);
        var name = LanServer.Clean(a.Text("name", 60));
        if (c is null)
        {
            _set.Cameras.Add(c = new CameraSetup { Id = id, On = _set.CameraAtOnce, Name = name.Length > 0 ? name : $"มือถือ {_set.Cameras.Count(x => IsPhone(x.Id)) + 1}" });
            Toast(c.On ? $"“{c.Name}” ขึ้นจอแล้ว" : $"“{c.Name}” ต่อเป็นกล้องแล้ว กดขึ้นจอได้ที่ปุ่ม กล้อง · จอ");
        }
        else if (name.Length > 0) c.Name = name;
        phone.Live = true;
        phone.Left = false;
        phone.Came++;
        _camerasAt = Now + 2000;
        TellPhone(id, new { t = "air", on = c.On });
        SendCameras();
    }

    /// <summary>A page wants the picture of a phone, answers its offer, or does not need it any more.</summary>
    private void CameraLink(IClient page, Args a)
    {
        var id = a.Text("cam", 40);
        var peer = a.Text("peer", 40);
        if (peer.Length < 8 || !_phoneCameras.ContainsKey(id)) return;
        if (a.Bool("want", false))
        {
            if (_cameraLines.Count > 60) _cameraLines.Clear();
            _cameraLines[peer] = (id, page);
            TellPhone(id, new { t = "want", peer });
        }
        else if (!_cameraLines.TryGetValue(peer, out var line) || line.Page != page) return;
        else if (a.Bool("bye", false)) { _cameraLines.Remove(peer); TellPhone(id, new { t = "drop", peer }); }
        else TellPhone(id, new { t = "answer", peer, sdp = a.Text("sdp", 16_000) });
    }

    private void CameraScreenLeft(IClient page)
    {
        foreach (var (peer, line) in _cameraLines.Where(l => l.Value.Page == page).ToList()) { _cameraLines.Remove(peer); TellPhone(line.Camera, new { t = "drop", peer }); }
    }

    /// <summary>Phones that fell asleep or left the house.</summary>
    private void CheckCameras()
    {
        _camerasAt = _phoneCameras.Count > 0 ? Now + 2000 : long.MaxValue;
        var changed = false;
        foreach (var (id, p) in _phoneCameras)
        {
            var live = Cameras.Silence(id[4..]) < 24_000 || Relay.Silence(id[4..]) < 30_000;
            if (p.Live && !live) { p.Live = false; changed = true; }
        }
        if (changed) SendCameras();
    }
}

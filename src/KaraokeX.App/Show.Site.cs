using System.Diagnostics;

namespace KaraokeX.App;

/// <summary>The free key and new versions. Nothing here may ever get in the way of singing.</summary>
internal sealed partial class Show
{
    private readonly Site _site;
    private LicenseFile _license = new();
    private readonly string? _testKey;
    private Rights? _rights;
    private UpdateInfo? _update;
    private CancellationTokenSource? _updating;
    private int _updatePercent = -1;
    private bool _asking;
    private long _siteAt = Now + 15_000;

    private string LicensePath => Path.Combine(Options.Data, "license.json");

    private object LicenseInfo() => new { registered = _license.Key.Length > 0, key = _license.Key.Length > 4 ? "•••• " + _license.Key[^4..] : "", video = _rights?.Has("metalx") ?? false };
    private object UpdateState() => new { version = _update?.Version ?? "", notes = _update?.Notes ?? "", size = _update?.Size ?? 0, percent = _updatePercent, installed = About.Installed };
    private void SendLicense() => Send(new { type = "license", license = LicenseInfo() });
    private void SendUpdate() => Send(new { type = "update", update = UpdateState() });

    /// <summary>Quietly, between songs: is the key still ours, is there a new version?</summary>
    private void AskSite()
    {
        if (_playing || _phase == "loading") { _siteAt = Now + 60_000; return; }
        _siteAt = Now + 12 * 3_600_000;
        var key = _license.Key;
        var due = key.Length > 0 && (_rights is null || (DateTime.UtcNow - _license.Checked).Duration() > TimeSpan.FromDays(1));
        var look = _set.CheckUpdates && _updating is null;
        if (!due && !look) return;
        Task.Run(async () =>
        {
            if (due)
            {
                var answer = await _site.Validate(key);
                Post(() =>
                {
                    if (_license.Key != key || answer == KeyAnswer.Unknown) return;
                    if (answer == KeyAnswer.Yes) _license.Checked = DateTime.UtcNow;
                    else { _license = new LicenseFile(); _rights = null; Log.Write("licence: no longer on this PC"); }
                    Json.Save(LicensePath, _license);
                    SendLicense();
                });
                if (answer == KeyAnswer.Yes) await RenewRights(key);
            }
            if (!look) return;
            try { var u = await _site.NewVersion(); Post(() => { if (_updating is null) { _update = u; SendUpdate(); } }); }
            catch (Exception e) { Log.Write("update check: " + e.Message); }
        });
    }

    private sealed record OtherPc(bool Other);

    private object? Register(Args a)
    {
        var key = Site.CleanKey(a.Text("key", 200)) ?? throw new UserError("คีย์ไม่ครบหรือพิมพ์ผิด คีย์ฟรีหน้าตาแบบ FREE-XXXX-XXXX-XXXX-XXXX");
        return Register(key, a.Bool("move", false));
    }

    private Task<object?> Register(string key, bool move)
    {
        if (_asking) throw new UserError("กำลังลงทะเบียนอยู่ รอสักครู่นะคะ");
        _asking = true;
        return Task.Run<object?>(async () =>
        {
            try
            {
                var (answer, code) = await _site.Activate(key, move);
                if (answer == KeyAnswer.OtherPc) return new OtherPc(true);
                if (answer != KeyAnswer.Yes)
                {
                    Log.Write("licence: " + code);
                    throw new UserError(code switch
                    {
                        "INVALID_LICENSE" => "ไม่พบคีย์นี้ ตรวจตัวอักษรอีกครั้ง หรือกดรับคีย์ฟรีใหม่",
                        "LICENSE_REVOKED" => "คีย์นี้ถูกยกเลิกแล้ว กดรับคีย์ฟรีใหม่ได้เลย",
                        "LICENSE_EXPIRED" => "คีย์นี้หมดอายุแล้ว กดรับคีย์ฟรีใหม่ได้เลย",
                        _ => "ยังติดต่อเว็บ XMAN Studio ไม่ได้ ร้องเพลงต่อได้ตามปกติ แล้วค่อยลองใหม่นะคะ",
                    });
                }
                return await OnShow(() =>
                {
                    _license = new LicenseFile { Key = key, Since = DateTime.UtcNow, Checked = DateTime.UtcNow };
                    _rights = null;
                    _joinKey = "";
                    Json.Save(LicensePath, _license);
                    SendLicense();
                    _ = Task.Run(() => RenewRights(key));
                    return (object?)new OtherPc(false);
                });
            }
            finally { Post(() => _asking = false); }
        });
    }

    /// <summary>Gets a new permit for the key. The old one stays when the site does not answer.</summary>
    private async Task<(Rights? Rights, string Code)> RenewRights(string key)
    {
        var (token, code) = await _site.Permit(key);
        var fresh = token.Length > 0 ? Rights.Read(token, key, _testKey) : null;
        var refused = code is "INVALID_LICENSE" or "LICENSE_REVOKED" or "OTHER_DEVICE";
        if (fresh is null) Log.Write($"permit: {(token.Length > 0 ? "not genuine" : code)}");
        if (fresh is not null || refused)
            await OnShow(() =>
            {
                if (_license.Key != key) return false;
                _rights = fresh;
                _license.Permit = fresh is null ? "" : token;
                Json.Save(LicensePath, _license);
                SendLicense();
                return true;
            });
        return (fresh, fresh is null && token.Length > 0 ? "BAD_PERMIT" : code);
    }

    // ---------------------------------------------------------------- joining an XMAN account, without typing a key

    private CancellationTokenSource? _joining;
    private string _joinPage = "", _joinKey = "";

    private object? Join()
    {
        _joining?.Cancel();
        var stop = _joining = new CancellationTokenSource();
        return Task.Run<object?>(async () =>
        {
            if (await _site.Join() is not { } j) throw new UserError("ยังติดต่อเว็บ XMAN Studio ไม่ได้ ตรวจอินเทอร์เน็ตแล้วลองใหม่ หรือวางคีย์เองด้านล่าง");
            if (stop.IsCancellationRequested) return null;
            await OnShow(() => { _joinPage = j.Url; Shell?.OpenPage(j.Url); return true; });
            _ = Task.Run(() => WaitForJoin(j.Secret, j.Seconds, j.Interval, stop.Token));
            return new { code = j.Code };
        });
    }

    private async Task WaitForJoin(string secret, int seconds, int interval, CancellationToken stop)
    {
        void Tell(string state, string text = "") { if (!stop.IsCancellationRequested) Post(() => Send(new { type = "join", state, text })); }
        try
        {
            for (var end = Now + seconds * 1000L; Now < end;)
            {
                await Task.Delay(interval * 1000, stop);
                var (status, got) = await _site.Joined(secret);
                if (status == "expired") break;
                if (status != "done") continue;
                if (Site.CleanKey(got) is not { } key) { Tell("failed", "เว็บส่งคีย์มาไม่ครบ กดเชื่อมบัญชีใหม่อีกครั้งนะคะ"); return; }
                await OnShow(() => { _joinKey = key; return true; });
                try { Tell(await await OnShow(() => Register(key, false)) is OtherPc { Other: true } ? "other" : "done"); }
                catch (UserError e) { Tell("failed", e.Message); }
                return;
            }
            Tell("expired");
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { Log.Error("join", e); Tell("failed", "เชื่อมบัญชีไม่สำเร็จ ลองใหม่อีกครั้งนะคะ"); }
    }

    private object? CheckUpdate()
    {
        if (_updating is not null) return UpdateState();
        return Task.Run<object?>(async () =>
        {
            UpdateInfo? u;
            try { u = await _site.NewVersion(); }
            catch (Exception e) { Log.Write("update check: " + e.Message); throw new UserError("ตรวจอัปเดตไม่ได้ ตรวจอินเทอร์เน็ตแล้วลองใหม่นะคะ"); }
            return await OnShow(() => { _update = u; SendUpdate(); return (object?)UpdateState(); });
        });
    }

    private object? InstallUpdate()
    {
        if (_updating is not null) return null;
        if (_update is not { } u) throw new UserError("ใช้เวอร์ชันล่าสุดอยู่แล้ว");
        if (IsSinging) throw new UserError("รอให้เพลงจบก่อน แล้วค่อยอัปเดตนะคะ");
        // the zip has no installer behind it, and a file without a checksum is never started
        // updates by one click come with the free key; the download on the site is open to everybody
        if (!About.Installed || _license.Key.Length == 0 || u.Sha256.Length != 64) { Shell?.OpenPage(Site.Page); return new { page = true }; }
        var stop = _updating = new CancellationTokenSource();
        _updatePercent = 0;
        SendUpdate();
        Task.Run(async () =>
        {
            string? file = null;
            var problem = "";
            try { file = await _site.Download(u, Path.Combine(Options.Data, "updates"), p => Post(() => { if (_updating == stop) { _updatePercent = p; SendUpdate(); } }), stop.Token); }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
            catch (Exception e) { Log.Error("update", e); problem = e is InvalidDataException ? "ไฟล์อัปเดตไม่ตรงกับที่ประกาศไว้ จึงไม่ติดตั้งให้ ลองใหม่ภายหลังนะคะ" : "ดาวน์โหลดอัปเดตไม่สำเร็จ ลองใหม่อีกครั้งนะคะ"; }
            Post(() =>
            {
                _updating = null;
                _updatePercent = -1;
                stop.Dispose();
                SendUpdate();
                if (problem.Length > 0) Toast(problem, "error");
                if (file is null) return;
                if (IsSinging) { Toast("ดาวน์โหลดอัปเดตแล้ว กดอัปเดตอีกครั้งหลังเพลงจบ"); return; }
                try { Process.Start(new ProcessStartInfo(file, "/SILENT /NORESTART") { UseShellExecute = true })?.Dispose(); }
                catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { Log.Error("update start", e); Toast("เปิดตัวติดตั้งไม่ได้ ดาวน์โหลดเองได้ที่หน้าเว็บ", "error"); return; }
                Shell?.Quit();
            });
        });
        return null;
    }
}

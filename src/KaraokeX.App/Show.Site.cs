using System.Diagnostics;

namespace KaraokeX.App;

/// <summary>The free key and new versions. Nothing here may ever get in the way of singing.</summary>
internal sealed partial class Show
{
    private readonly Site _site;
    private LicenseFile _license = new();
    private UpdateInfo? _update;
    private CancellationTokenSource? _updating;
    private int _updatePercent = -1;
    private bool _asking;
    private long _siteAt = Now + 15_000;

    private string LicensePath => Path.Combine(Options.Data, "license.json");

    private object LicenseInfo() => new { registered = _license.Key.Length > 0, key = _license.Key.Length > 4 ? "•••• " + _license.Key[^4..] : "" };
    private object UpdateState() => new { version = _update?.Version ?? "", notes = _update?.Notes ?? "", size = _update?.Size ?? 0, percent = _updatePercent, installed = About.Installed };
    private void SendLicense() => Send(new { type = "license", license = LicenseInfo() });
    private void SendUpdate() => Send(new { type = "update", update = UpdateState() });

    /// <summary>Quietly, between songs: is the key still ours, is there a new version?</summary>
    private void AskSite()
    {
        if (_playing || _phase == "loading") { _siteAt = Now + 60_000; return; }
        _siteAt = Now + 12 * 3_600_000;
        var key = _license.Key;
        var due = key.Length > 0 && (DateTime.UtcNow - _license.Checked).Duration() > TimeSpan.FromDays(1);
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
                    else { _license = new LicenseFile(); Log.Write("licence: no longer on this PC"); }
                    Json.Save(LicensePath, _license);
                    SendLicense();
                });
            }
            if (!look) return;
            try { var u = await _site.NewVersion(); Post(() => { if (_updating is null) { _update = u; SendUpdate(); } }); }
            catch (Exception e) { Log.Write("update check: " + e.Message); }
        });
    }

    private object? Register(Args a)
    {
        var key = Site.CleanKey(a.Text("key", 200)) ?? throw new UserError("คีย์ไม่ครบหรือพิมพ์ผิด คีย์ฟรีหน้าตาแบบ FREE-XXXX-XXXX-XXXX-XXXX");
        var move = a.Bool("move", false);
        if (_asking) throw new UserError("กำลังลงทะเบียนอยู่ รอสักครู่นะคะ");
        _asking = true;
        return Task.Run<object?>(async () =>
        {
            try
            {
                var (answer, code) = await _site.Activate(key, move);
                if (answer == KeyAnswer.OtherPc) return new { other = true };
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
                    Json.Save(LicensePath, _license);
                    SendLicense();
                    return (object?)new { other = false };
                });
            }
            finally { Post(() => _asking = false); }
        });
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
        if (!About.Installed || u.Sha256.Length != 64) { Shell?.OpenPage(Site.Page); return new { page = true }; }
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

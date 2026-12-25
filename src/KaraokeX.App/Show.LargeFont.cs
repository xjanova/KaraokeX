namespace KaraokeX.App;

/// <summary>The large edition of our own SoundFont. It is too big for the installer, so whoever wants it fetches it here.</summary>
internal sealed partial class Show
{
    // the edition approved on 2026-12-24; another file needs another address and checksum
    private const string LargeUrl = "https://github.com/xjanova/KaraokeX/releases/download/soundfont-1/XMAN-Karaoke-GM-Large.sf2";
    private const string LargeSum = "3192425e5b74b4733dd636cc0f86ef51b3386c32684d7b3bb13bf9c56619f77d";
    private const long LargeSize = 457_046_908;

    private CancellationTokenSource? _largeStop;
    private int _largePercent = -1;

    private string LargePath => Path.Combine(Options.Data, "fonts", "XMAN-Karaoke-GM-Large.sf2");
    private FontEntry? LargeEntry => _set.Sound.Fonts.Find(f => f.Path.Equals(LargePath, StringComparison.OrdinalIgnoreCase));

    /// <summary>State: "none", "part" (stopped half way), "loading", "ready" (here, not in the list of fonts) or "listed".</summary>
    private object LargeInfo()
    {
        var here = new FileInfo(LargePath) is { Exists: true, Length: LargeSize };
        var state = _largeStop is not null ? "loading" : here ? LargeEntry is not null ? "listed" : "ready" : File.Exists(LargePath + ".part") ? "part" : "none";
        return new { state, percent = _largePercent, mb = (int)Math.Round(LargeSize / 1048576.0) };
    }
    private void SendLarge() => Send(new { type = "large", large = LargeInfo() });

    /// <summary>Puts the large font first and rests the standard one: two whole fonts at once would mix two bands.</summary>
    private object UseLarge()
    {
        if (_fonts.Open(LargePath) is null) throw new UserError(_fonts.Problem(LargePath) ?? "เปิดไฟล์นี้ไม่ได้");
        var entry = LargeEntry ?? new FontEntry { Path = LargePath };
        entry.On = true;
        _set.Sound.Fonts.Remove(entry);
        _set.Sound.Fonts.Insert(0, entry);
        SoundSetup.RestOwn(_set.Sound);
        SoundChanged();
        SendLarge();
        return SoundInfo();
    }

    private object? GetLarge()
    {
        if (_largeStop is not null) return null;
        if (new FileInfo(LargePath) is { Exists: true, Length: LargeSize }) return UseLarge();
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(LargePath)!);
            var part = new FileInfo(LargePath + ".part");
            var need = LargeSize - (part.Exists ? part.Length : 0) + (300L << 20);
            if (new DriveInfo(Path.GetPathRoot(Path.GetFullPath(LargePath))!).AvailableFreeSpace < need) throw new UserError($"ที่ว่างในไดรฟ์ไม่พอ ต้องมีอย่างน้อย {need >> 20} MB");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { Log.Error("large font", e); throw new UserError("เขียนไฟล์ลงโฟลเดอร์ข้อมูลของโปรแกรมไม่ได้"); }

        var stop = _largeStop = new CancellationTokenSource();
        _largePercent = 0;
        SendLarge();
        Task.Run(async () =>
        {
            var problem = "";
            var done = false;
            try
            {
                await _site.Fetch(new Uri(LargeUrl), LargePath, LargeSum, LargeSize, true, p => Post(() => { if (_largeStop == stop) { _largePercent = p; SendLarge(); } }), stop.Token);
                done = true;
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
            catch (Exception e)
            {
                Log.Error("large font", e);
                problem = e is InvalidDataException ? "ไฟล์เสียงที่โหลดมาไม่ตรงกับต้นฉบับ จึงไม่นำมาใช้ ลองโหลดใหม่นะคะ" : "โหลดชุดเสียงใหญ่ไม่สำเร็จ กดโหลดต่อได้ จะเริ่มจากส่วนที่ค้างไว้";
            }
            Post(() =>
            {
                _largeStop = null;
                _largePercent = -1;
                stop.Dispose();
                if (problem.Length > 0) Toast(problem, "error");
                if (!done) { SendLarge(); return; }
                // the band must not change in the middle of a song
                if (_playing || _phase == "loading") { SendLarge(); Toast("โหลด XMAN Karaoke ชุดใหญ่แล้ว จบเพลงแล้วกดใช้ได้ที่ ห้องเสียง › SoundFont"); return; }
                try { UseLarge(); Toast("ใช้ XMAN Karaoke ชุดใหญ่แล้ว"); }
                catch (UserError e) { SendLarge(); Toast(e.Message, "error"); }
            });
        });
        return null;
    }
}

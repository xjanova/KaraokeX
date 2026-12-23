using KaraokeX.Core.Library;

namespace KaraokeX.App;

/// <summary>Bringing songs into the program: folders that are used where they are, and files that are copied.</summary>
internal sealed partial class Show
{
    private CancellationTokenSource? _import;
    private List<string> _found = [];

    private object? PickSongFolder() => Task.Run<object?>(async () =>
    {
        if (Shell is not null && await Shell.PickFolder("เลือกโฟลเดอร์ที่มีไฟล์เพลง") is { } folder) await OnShow(() => { AddFolder(folder); return true; });
        return null;
    });

    private object? PickSongFiles() => Task.Run<object?>(async () =>
    {
        if (Shell is not null && await Shell.PickFiles("เลือกไฟล์เพลง", "ไฟล์เพลงคาราโอเกะ|*.emk;*.mid;*.midi;*.kar;*.rmi;*.lyr;*.cur;*.zip|ทุกไฟล์|*.*") is { Length: > 0 } files) await OnShow(() => { ImportFiles(files); return true; });
        return null;
    });

    /// <summary>Things dropped on the window: folders are added, files are copied.</summary>
    public void Dropped(IReadOnlyList<string> paths) => Post(() =>
    {
        try
        {
            var files = paths.Where(File.Exists).ToList();
            foreach (var folder in paths.Where(Directory.Exists).Take(20)) AddFolder(folder);
            if (files.Count > 0) ImportFiles(files);
        }
        catch (UserError e) { Toast(e.Message, "error"); }
    });

    private void AddFolder(string folder)
    {
        folder = Path.GetFullPath(folder);
        // a folder inside the old program stands for the whole program: its song list is there
        if (SongLibrary.FindExtreme(folder) is { } old) folder = old;
        else if (Directory.EnumerateDirectories(folder, "*", new EnumerationOptions { IgnoreInaccessible = true }).FirstOrDefault(SongLibrary.IsExtreme) is { } inside) folder = inside;
        if (_set.Folders.Contains(folder, StringComparer.OrdinalIgnoreCase) || folder.Equals(Options.Songs, StringComparison.OrdinalIgnoreCase)) throw new UserError("มีโฟลเดอร์นี้อยู่ในคลังแล้ว");
        if (_set.Folders.Count >= 40) throw new UserError("เพิ่มโฟลเดอร์ได้ไม่เกิน 40 โฟลเดอร์");
        _set.Folders.Add(folder);
        Touch();
        var fonts = _set.Sound.Fonts.Count;
        SoundSetup.FindFonts(_set.Sound, folder);
        if (_set.Sound.Fonts.Count != fonts) RebuildBank();
        Toast($"เพิ่มโฟลเดอร์ “{Path.GetFileName(folder)}” แล้ว");
        OpenLibrary();
    }

    private void ImportFiles(IReadOnlyList<string> files)
    {
        if (_import is not null) throw new UserError("กำลังนำเข้าเพลงอยู่ รอให้เสร็จก่อนนะคะ");
        var stop = _import = new CancellationTokenSource();
        SendLibrary();
        Task.Run(() =>
        {
            var work = new SongImport(Options.Songs, (done, all) => Post(() => Send(new { type = "import", done, all })), stop.Token);
            var problem = "";
            try { work.Run(files); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("import", e); problem = "คัดลอกเพลงไม่ครบ ตรวจพื้นที่ว่างของไดรฟ์แล้วลองใหม่"; }
            catch (Exception e) { Log.Error("import", e); problem = "นำเข้าเพลงไม่สำเร็จ"; }
            Log.Write($"import: {work.Added} added, {work.Already} already there, {work.Broken} broken, {work.Other} other files");
            Post(() =>
            {
                _import = null;
                stop.Dispose();
                Send(new { type = "import", done = 0, all = 0 });
                string[] parts = [work.Added > 0 ? $"เพิ่มเพลงแล้ว {work.Added:N0} เพลง" : "", work.Already > 0 ? $"มีอยู่แล้ว {work.Already:N0} เพลง" : "", work.Broken > 0 ? $"เปิดไม่ได้ {work.Broken:N0} ไฟล์" : ""];
                var text = string.Join(" · ", parts.Where(p => p.Length > 0));
                Toast(problem.Length > 0 ? problem : text.Length > 0 ? text : "ไม่พบเพลงในไฟล์ที่เลือก รองรับ .emk, .mid, .kar, NCN (.mid .lyr .cur) และ .zip", problem.Length > 0 || work.Added + work.Already == 0 ? "error" : "info");
                if (work.Added > 0) OpenLibrary(); else SendLibrary();
            });
        });
    }
}

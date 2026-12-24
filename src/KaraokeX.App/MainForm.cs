using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace KaraokeX.App;

internal static class Native
{
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(nint hwnd, int attribute, in int value, int size);
    [DllImport("kernel32.dll")] public static extern uint SetThreadExecutionState(uint flags);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32.dll")] public static extern bool ShowWindow(nint hwnd, int command);
    [DllImport("user32.dll")] public static extern bool IsIconic(nint hwnd);

    public static void DarkTitle(Form f)
    {
        var on = 1;
        DwmSetWindowAttribute(f.Handle, 20, on, 4);
        var color = 0x180A0A;
        DwmSetWindowAttribute(f.Handle, 35, color, 4);
    }
}

/// <summary>The main window.</summary>
internal sealed class MainForm : Form, IShell
{
    private readonly Show _show;
    private readonly WebScreen _screen;
    private StageForm? _stage;
    private FormWindowState _before = FormWindowState.Maximized;
    private volatile bool _full, _quitting;

    public MainForm(Show show)
    {
        _show = show;
        Text = "KaraokeX";
        BackColor = Color.FromArgb(10, 8, 24);
        MinimumSize = new Size(960, 600);
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(1440, 810);
        WindowState = FormWindowState.Maximized;
        KeyPreview = true;
        var icon = Path.Combine(AppContext.BaseDirectory, "app.ico");
        if (File.Exists(icon)) Icon = new Icon(icon);
        _screen = new WebScreen(this, show, "main");
        show.Shell = this;
    }

    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Native.DarkTitle(this); }

    protected override async void OnShown(EventArgs e)
    {
        base.OnShown(e);
        try { await _screen.Open(); }
        catch (Exception x)
        {
            Log.Error("main window", x);
            MessageBox.Show(this, "เปิดหน้าจอโปรแกรมไม่ได้\nลองปิดแล้วเปิดใหม่ ถ้ายังไม่ได้ให้ติดตั้ง Microsoft Edge WebView2 Runtime", "KaraokeX", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    protected override void OnActivated(EventArgs e) { base.OnActivated(e); _screen.Focus(); }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_quitting && e.CloseReason == CloseReason.UserClosing && _show.IsSinging
            && MessageBox.Show(this, "กำลังร้องเพลงอยู่ ปิดโปรแกรมเลยไหม", "KaraokeX", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
        {
            e.Cancel = true;
            return;
        }
        base.OnFormClosing(e);
        if (e.Cancel) return;
        _stage?.Close();
        _screen.Dispose();
    }

    // ---------------------------------------------------------------- what the show asks for

    private Task<T> Ui<T>(Func<T> f)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (IsDisposed || !IsHandleCreated) { done.SetCanceled(); return done.Task; }
        BeginInvoke(() => { try { done.SetResult(f()); } catch (Exception e) { done.SetException(e); } });
        return done.Task;
    }

    public Task<string?> PickFile(string title, string filter) => Ui(() =>
    {
        using var d = new OpenFileDialog { Title = title, Filter = filter, CheckFileExists = true };
        return d.ShowDialog(this) == DialogResult.OK ? d.FileName : null;
    });

    public Task<string[]?> PickFiles(string title, string filter) => Ui(() =>
    {
        using var d = new OpenFileDialog { Title = title, Filter = filter, CheckFileExists = true, Multiselect = true };
        return d.ShowDialog(this) == DialogResult.OK ? d.FileNames : null;
    });

    public Task<string?> PickFolder(string title) => Ui(() =>
    {
        using var d = new FolderBrowserDialog { Description = title, UseDescriptionForTitle = true, ShowNewFolderButton = false };
        return d.ShowDialog(this) == DialogResult.OK ? d.SelectedPath : null;
    });

    public Task<string?> SaveFile(string title, string filter, string name) => Ui(() =>
    {
        using var d = new SaveFileDialog { Title = title, Filter = filter, FileName = name, InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyMusic), OverwritePrompt = true };
        return d.ShowDialog(this) == DialogResult.OK ? d.FileName : null;
    });

    public bool IsFullscreen => _full;

    public void Fullscreen(bool? on)
    {
        var want = on ?? !_full;
        if (want == _full) return;
        _full = want;
        BeginInvoke(() =>
        {
            SuspendLayout();
            if (want)
            {
                _before = WindowState;
                WindowState = FormWindowState.Normal;   // a maximized window would stop at the taskbar
                FormBorderStyle = FormBorderStyle.None;
                WindowState = FormWindowState.Maximized;
            }
            else
            {
                WindowState = FormWindowState.Normal;
                FormBorderStyle = FormBorderStyle.Sizable;
                WindowState = _before;
            }
            ResumeLayout();
        });
    }

    public List<object> Screens() => [.. Screen.AllScreens.Select((s, i) => (object)new { index = i, width = s.Bounds.Width, height = s.Bounds.Height, primary = s.Primary, open = _stage is { IsDisposed: false } && _stage.Index == i })];

    public bool OpenStage(int screen)
    {
        var all = Screen.AllScreens;
        if (screen < 0 || screen >= all.Length || all.Length < 2) return false;
        BeginInvoke(async () =>
        {
            _stage?.Close();
            _stage = new StageForm(_show, all[screen], screen);
            _stage.Show();
            try { await _stage.Open(); } catch (Exception e) { Log.Error("second screen", e); _stage.Close(); }
            Activate();
        });
        return true;
    }

    public void CloseStage() => BeginInvoke(() => { _stage?.Close(); _stage = null; });

    public void KeepAwake(bool on)
    {
        if (!IsHandleCreated || IsDisposed) return;
        BeginInvoke(() => Native.SetThreadExecutionState(0x80000000 | (on ? 0x3u : 0)));
    }

    public void OpenFolder(string path) => BeginInvoke(() => { if (Directory.Exists(path)) Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose(); });

    public void OpenPage(string url)
    {
        if (url.StartsWith(App.Site.Home, StringComparison.Ordinal)) Browse(url);
    }

    public void OpenLink(Uri url) { if (url.Scheme == Uri.UriSchemeHttps) Browse(url.AbsoluteUri); }

    private void Browse(string url)
    {
        BeginInvoke(() =>
        {
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose(); }
            catch (System.ComponentModel.Win32Exception e) { Log.Error("browser", e); MessageBox.Show(this, "เปิดเบราว์เซอร์ไม่ได้ เปิดหน้านี้เองได้ที่\n" + url, "KaraokeX", MessageBoxButtons.OK, MessageBoxIcon.Information); }
        });
    }

    public void Quit() { _quitting = true; BeginInvoke(Close); }
}

/// <summary>The audience's screen: words, score and band, without any controls.</summary>
internal sealed class StageForm : Form
{
    private readonly WebScreen _screen;
    public int Index { get; }

    public StageForm(Show show, Screen on, int index)
    {
        Index = index;
        Text = "KaraokeX จอที่สอง";
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        Bounds = on.Bounds;
        BackColor = Color.FromArgb(10, 8, 24);
        ShowInTaskbar = false;
        _screen = new WebScreen(this, show, "stage");
    }

    protected override bool ShowWithoutActivation => true;
    public Task Open() => _screen.Open();
    protected override void OnFormClosed(FormClosedEventArgs e) { _screen.Dispose(); base.OnFormClosed(e); }
}

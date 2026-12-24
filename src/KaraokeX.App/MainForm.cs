using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace KaraokeX.App;

internal static class Native
{
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(nint hwnd, int attribute, in int value, int size);
    [DllImport("kernel32.dll")] public static extern uint SetThreadExecutionState(uint flags);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32.dll")] public static extern bool ShowWindow(nint hwnd, int command);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int width, int height, uint flags);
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
    private readonly Dictionary<string, StageForm> _stages = [];
    private nint _handle;
    private FormWindowState _before = FormWindowState.Maximized;
    private volatile bool _full, _quitting;
    private AirForm? _air;
    private bool _awake;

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

    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); _handle = Handle; Native.DarkTitle(this); }

    protected override async void OnShown(EventArgs e)
    {
        base.OnShown(e);
        SystemEvents.DisplaySettingsChanged += MonitorsChanged;
        try { await _screen.Open(); _show.MonitorsChanged(); }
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
        if (!_quitting && e.CloseReason == CloseReason.UserClosing && _show.IsOnAir
            && MessageBox.Show(this, "กำลังถ่ายทอดสดอยู่ ปิดโปรแกรมแล้วไลฟ์จะจบทันที ปิดเลยไหม", "KaraokeX", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
        {
            e.Cancel = true;
            return;
        }
        base.OnFormClosing(e);
        if (e.Cancel) return;
        _air?.Close();
        SystemEvents.DisplaySettingsChanged -= MonitorsChanged;
        foreach (var s in _stages.Values.ToList()) s.Close();
        _screen.Dispose();
    }

    /// <summary>A television was plugged in, switched off or turned: move the windows, and tell the show.</summary>
    private void MonitorsChanged(object? sender, EventArgs e)
    {
        if (IsDisposed) return;
        var all = Monitors.All();
        foreach (var (id, s) in _stages.ToList())
            if (all.Find(m => m.Id == id) is { } m) s.Fill(m.Bounds); else s.Close();
        _air?.PutAway();
        _show.MonitorsChanged();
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

    public List<MonitorInfo> Screens() => Monitors.All();

    /// <summary>The monitor this window stands on; nothing may cover it.</summary>
    public string OwnScreen()
    {
        if (_handle == 0) return "";
        var here = Screen.FromHandle(_handle).Bounds;
        return Monitors.All().Find(m => m.Bounds == here)?.Id ?? "";
    }

    public void OpenStage(string id)
    {
        if (!IsHandleCreated || IsDisposed) return;
        BeginInvoke(async () =>
        {
            if (_stages.ContainsKey(id) || Monitors.All().Find(m => m.Id == id) is not { } monitor) return;
            var stage = _stages[id] = new StageForm(_show, monitor);
            stage.FormClosed += (_, _) => { if (_stages.GetValueOrDefault(id) == stage) _stages.Remove(id); };
            var active = ActiveForm == this;
            stage.Show();
            try { await stage.Open(); } catch (Exception e) { Log.Error("stage screen", e); stage.Close(); }
            if (active) Activate();
        });
    }

    public void CloseStage(string id)
    {
        if (IsHandleCreated && !IsDisposed) BeginInvoke(() => { if (_stages.TryGetValue(id, out var s)) s.Close(); });
    }

    /// <summary>Writes its number and name on every monitor for a moment.</summary>
    public void NameScreens()
    {
        if (IsHandleCreated && !IsDisposed) BeginInvoke(() => { var n = 0; foreach (var m in Monitors.All()) new NameForm(++n, m).Show(); });
    }

    public void KeepAwake(bool on)
    {
        if (!IsHandleCreated || IsDisposed) return;
        BeginInvoke(() => { _awake = on; StayAwake(); });
    }

    private void StayAwake() => Native.SetThreadExecutionState(0x80000000 | (_awake || _air is not null ? 0x3u : 0));

    public void OpenAir(int width, int height)
    {
        if (!IsHandleCreated || IsDisposed) return;
        BeginInvoke(async () =>
        {
            _air?.Close();
            var air = _air = new AirForm(_show, new Size(width, height));
            air.FormClosed += (_, _) => { if (_air == air) _air = null; StayAwake(); };
            air.Show();
            StayAwake();
            try { await air.Open(); } catch (Exception e) { Log.Error("air screen", e); air.Close(); _show.AirFailed("เปิดภาพสำหรับถ่ายทอดไม่ได้"); }
        });
    }

    public void CloseAir() { if (IsHandleCreated && !IsDisposed) BeginInvoke(() => _air?.Close()); }

    public void ClickAir(string script)
    {
        if (IsHandleCreated && !IsDisposed) BeginInvoke(async () => { try { if (_air is { } a) await a.Run(script); } catch (Exception e) { Log.Error("air start", e); } });
    }

    public void OpenFolder(string path) => BeginInvoke(() => { if (Directory.Exists(path)) Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose(); });

    /// <summary>The page of Windows where programs are allowed to use the camera.</summary>
    public void OpenCameraPrivacy() => Browse("ms-settings:privacy-webcam");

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

/// <summary>A screen for the audience, without any controls. What it shows is decided in the show.</summary>
internal sealed class StageForm : Form
{
    private readonly WebScreen _screen;
    private Rectangle _place;

    public StageForm(Show show, MonitorInfo on)
    {
        _place = on.Bounds;
        Text = "KaraokeX " + on.Name;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        Bounds = on.Bounds;
        BackColor = Color.FromArgb(10, 8, 24);
        ShowInTaskbar = false;
        _screen = new WebScreen(this, show, "stage", on.Id);
    }

    protected override bool ShowWithoutActivation => true;
    public Task Open() => _screen.Open();
    public void Fill(Rectangle place) => Bounds = _place = place;
    protected override void OnShown(EventArgs e) { base.OnShown(e); Bounds = _place; }
    /// <summary>Windows wants to resize a window that comes to a monitor with another scale. This one always fills it.</summary>
    protected override void OnDpiChanged(DpiChangedEventArgs e) { base.OnDpiChanged(e); Bounds = _place; }
    protected override void OnFormClosed(FormClosedEventArgs e) { _screen.Dispose(); base.OnFormClosed(e); }
}

/// <summary>The screen that is broadcast. It lies outside of all monitors, so nobody in the room sees it.</summary>
internal sealed class AirForm : Form
{
    private readonly WebScreen _screen;
    private readonly Size _size;

    public AirForm(Show show, Size size)
    {
        _size = size;
        Text = "KaraokeX live";
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        ShowInTaskbar = false;
        BackColor = Color.Black;
        _screen = new WebScreen(this, show, "stage", App.Show.AirScreen);
    }

    protected override bool ShowWithoutActivation => true;
    protected override CreateParams CreateParams { get { var p = base.CreateParams; p.ExStyle |= 0x08000080; return p; } } // never active, not in Alt+Tab
    /// <summary>Windows moves windows about when monitors come and go.</summary>
    public void PutAway()
    {
        var all = SystemInformation.VirtualScreen;
        Native.SetWindowPos(Handle, 1, all.Left - _size.Width - 400, all.Top - _size.Height - 400, _size.Width, _size.Height, 0x0410); // not active, no limit by the size of a monitor
    }
    public Task Open() => _screen.Open();
    public Task Run(string script) => _screen.Click(script);
    protected override void OnShown(EventArgs e) { base.OnShown(e); PutAway(); }
    protected override void OnDpiChanged(DpiChangedEventArgs e) { base.OnDpiChanged(e); PutAway(); }
    protected override void OnFormClosed(FormClosedEventArgs e) { _screen.Dispose(); base.OnFormClosed(e); Dispose(); }
}

/// <summary>A big number in the corner of a monitor, so that the user knows which one is meant.</summary>
internal sealed class NameForm : Form
{
    private readonly System.Windows.Forms.Timer _end = new() { Interval = 2600 };

    public NameForm(int number, MonitorInfo on)
    {
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        var h = on.Bounds.Height / 4;
        Bounds = new Rectangle(on.Bounds.Left + h / 6, on.Bounds.Top + h / 6, h * 2, h);
        BackColor = Color.FromArgb(26, 22, 69);
        ForeColor = Color.White;
        Opacity = 0.92;
        ShowInTaskbar = false;
        TopMost = true;
        Controls.Add(new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, Text = on.Name, Font = new Font("Leelawadee UI", h * 0.11f, FontStyle.Regular, GraphicsUnit.Pixel), AutoEllipsis = true });
        Controls.Add(new Label { Dock = DockStyle.Left, Width = h, TextAlign = ContentAlignment.MiddleCenter, Text = number.ToString(), Font = new Font("Leelawadee UI", h * 0.7f, FontStyle.Bold, GraphicsUnit.Pixel) });
        _end.Tick += (_, _) => Close();
        _end.Start();
    }

    protected override bool ShowWithoutActivation => true;
    protected override CreateParams CreateParams { get { var p = base.CreateParams; p.ExStyle |= 0x08000000 | 0x20; return p; } } // never active, clicks go through
    protected override void OnFormClosed(FormClosedEventArgs e) { _end.Dispose(); base.OnFormClosed(e); Dispose(); }
}

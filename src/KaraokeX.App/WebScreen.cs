using System.Drawing;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace KaraokeX.App;

/// <summary>One browser view inside a window, connected to the show.</summary>
internal sealed class WebScreen : IClient, IDisposable
{
    private const string Host = "https://kx.app/", UserHost = "https://user.kx.app/";
    /// <summary>Who may show something inside the screen: the video page of our site, and the YouTube player in it.</summary>
    private static readonly string[] Guests = ["xman4289.com", "www.youtube-nocookie.com", "www.youtube.com"];
    private static Task<CoreWebView2Environment>? _environment;

    private readonly Control _parent;
    private readonly Show _show;
    private readonly string _role, _name;
    private WebView2? _view;
    private bool _disposed;

    /// <summary>The hidden screen whose picture is broadcast.</summary>
    public bool OnAir => _name == Show.AirScreen;

    /// <summary>role: main or stage; name: which screen it is, see <see cref="ScreenSetup"/>.</summary>
    public WebScreen(Control parent, Show show, string role, string name = "main") { _parent = parent; _show = show; _role = role; _name = name; }

    public static string? RuntimeVersion()
    {
        try { return CoreWebView2Environment.GetAvailableBrowserVersionString(); }
        catch (WebView2RuntimeNotFoundException) { return null; }
    }

    public async Task Open()
    {
        var view = new WebView2 { Dock = DockStyle.Fill, DefaultBackgroundColor = Color.FromArgb(255, 10, 8, 24) };
        _view = view;
        _parent.Controls.Add(view);
        _environment ??= CoreWebView2Environment.CreateAsync(null, Path.Combine(_show.Options.Data, "browser"), new CoreWebView2EnvironmentOptions
        {
            // the second feature would hide this PC's address from a phone that wants to send its picture here
            AdditionalBrowserArguments = "--disable-features=msSmartScreenProtection,WebRtcHideLocalIpsWithMdns --autoplay-policy=no-user-gesture-required --auto-accept-this-tab-capture " + (Environment.GetEnvironmentVariable("KARAOKEX_BROWSER_ARGS") ?? ""),
        });
        await view.EnsureCoreWebView2Async(await _environment);
        if (_disposed) return;
        var core = view.CoreWebView2;
        var s = core.Settings;
        s.AreDefaultContextMenusEnabled = s.IsStatusBarEnabled = s.IsZoomControlEnabled = s.IsPinchZoomEnabled = s.IsSwipeNavigationEnabled = false;
        s.IsGeneralAutofillEnabled = s.IsPasswordAutosaveEnabled = false;
        s.AreBrowserAcceleratorKeysEnabled = s.AreDevToolsEnabled = _show.Options.DevPort > 0;
        core.SetVirtualHostNameToFolderMapping("kx.app", _show.Options.Web, CoreWebView2HostResourceAccessKind.DenyCors);
        // only pictures lie there; the pages read them too, for the background behind a singer
        core.SetVirtualHostNameToFolderMapping("user.kx.app", _show.UserFolder, CoreWebView2HostResourceAccessKind.Allow);
        core.NavigationStarting += (_, e) => { if (!e.Uri.StartsWith(Host, StringComparison.Ordinal)) e.Cancel = true; };
        core.FrameNavigationStarting += (_, e) =>
        {
            if (e.Uri.StartsWith("about:", StringComparison.Ordinal)) return;
            if (!Uri.TryCreate(e.Uri, UriKind.Absolute, out var u) || !(u.Scheme == Uri.UriSchemeHttps && Guests.Contains(u.Host) || _show.Options.DevPort > 0 && u.IsLoopback)) e.Cancel = true;
        };
        core.NewWindowRequested += (_, e) => e.Handled = true;
        core.PermissionRequested += (_, e) =>
        {
            // our own pages may use the cameras; the microphone is the program's business and nobody else's
            var ok = e.PermissionKind == CoreWebView2PermissionKind.Autoplay || e.PermissionKind == CoreWebView2PermissionKind.Camera && e.Uri.StartsWith(Host, StringComparison.Ordinal);
            e.State = ok ? CoreWebView2PermissionState.Allow : CoreWebView2PermissionState.Deny;
            e.Handled = true;
        };
        // only the hidden screen may film itself, and only itself
        core.ScreenCaptureStarting += (_, e) => { if (!OnAir || !e.OriginalSourceFrameInfo.Source.StartsWith(Host, StringComparison.Ordinal)) e.Cancel = true; };
        core.DownloadStarting += (_, e) => e.Cancel = true;
        core.WebMessageReceived += (_, e) =>
        {
            if (!e.Source.StartsWith(Host, StringComparison.Ordinal)) return;
            // files dropped on the page arrive with their real paths
            if (e.AdditionalObjects is { Count: > 0 } dropped) { _show.Dropped([.. dropped.OfType<CoreWebView2File>().Select(f => f.Path).Where(p => p.Length > 0).Take(20000)]); return; }
            _show.Receive(this, e.WebMessageAsJson);
        };
        core.ProcessFailed += (_, e) => Failed(e.ProcessFailedKind);
        _show.Connect(this);
        core.Navigate($"{Host}index.html?role={_role}&screen={Uri.EscapeDataString(_name)}");
        // on a monitor with larger letters the picture would otherwise be a cut-out of another size
        if (OnAir) view.ZoomFactor = 96.0 / view.DeviceDpi; else view.Focus();
    }

    /// <summary>Runs a line of our own as if somebody had clicked: a page may only film itself after a click.</summary>
    public async Task Click(string script)
    {
        if (_disposed || _view?.CoreWebView2 is not { } core) return;
        await core.CallDevToolsProtocolMethodAsync("Runtime.evaluate", Json.Text(new { expression = script, userGesture = true }));
    }

    /// <summary>The picture crashed (driver, memory). The music runs in this process and goes on; bring the picture back.</summary>
    private void Failed(CoreWebView2ProcessFailedKind kind)
    {
        Log.Write($"browser view failed: {kind}");
        if (_disposed || kind is not (CoreWebView2ProcessFailedKind.BrowserProcessExited or CoreWebView2ProcessFailedKind.RenderProcessExited or CoreWebView2ProcessFailedKind.RenderProcessUnresponsive)) return;
        var whole = kind == CoreWebView2ProcessFailedKind.BrowserProcessExited;
        _parent.BeginInvoke(async () =>
        {
            await Task.Delay(400);
            if (_disposed) return;
            try
            {
                if (!whole) { _view!.Reload(); return; }
                _show.Disconnect(this);
                _parent.Controls.Remove(_view);
                _view!.Dispose();
                _environment = null;
                await Open();
            }
            catch (Exception e) { Log.Error("browser restart", e); }
        });
    }

    public void Send(string json)
    {
        var v = _view;
        if (v is null || _disposed || !v.IsHandleCreated) return;
        try { v.BeginInvoke(() => { try { if (!_disposed) v.CoreWebView2?.PostWebMessageAsJson(json); } catch (Exception e) when (e is InvalidOperationException or System.Runtime.InteropServices.COMException) { } }); }
        catch (InvalidOperationException) { } // the window is closing
    }

    public void Focus() => _view?.Focus();

    public void Dispose()
    {
        _disposed = true;
        _show.Disconnect(this);
        _view?.Dispose();
    }
}

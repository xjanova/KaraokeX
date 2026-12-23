using System.Diagnostics;
using System.Globalization;
using System.Runtime;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Forms;

namespace KaraokeX.App;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        // Thai Windows counts years from the Buddha's birth; file names, logs and numbers must not depend on that
        CultureInfo.CurrentCulture = CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
        var options = Options.Parse(args);
        Log.Open(options.Data);
        Log.Write($"start {About.Version} build {About.Build}, Windows {Environment.OSVersion.Version}, {Environment.ProcessorCount} threads");
        AppDomain.CurrentDomain.UnhandledException += (_, e) => { if (e.ExceptionObject is Exception x) Log.Error("fatal", x); };
        TaskScheduler.UnobservedTaskException += (_, e) => { Log.Error("task", e.Exception); e.SetObserved(); };

        // two copies would fight over the microphone and the settings
        var id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(options.Data.ToLowerInvariant())))[..16];
        using var single = new Mutex(true, @"Local\KaraokeX-" + id, out var first);
        if (!first) { ShowRunning(); return 0; }

        GCSettings.LatencyMode = GCLatencyMode.SustainedLowLatency;
        if (options.Headless) return RunHeadless(options);

        ApplicationConfiguration.Initialize();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => Log.Error("window", e.Exception);
        if (WebScreen.RuntimeVersion() is null)
        {
            if (MessageBox.Show("เครื่องนี้ยังไม่มี Microsoft Edge WebView2 Runtime ซึ่งโปรแกรมใช้แสดงหน้าจอ\nเปิดหน้าดาวน์โหลดของ Microsoft เลยไหม", "KaraokeX", MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                Process.Start(new ProcessStartInfo("https://go.microsoft.com/fwlink/p/?LinkId=2124703") { UseShellExecute = true })?.Dispose();
            return 1;
        }

        using var show = new Show(options);
        var form = new MainForm(show);
        var dev = options.DevPort > 0 ? DevServer.Start(show, options.DevPort) : null;
        show.Start();
        Application.Run(form);
        dev?.StopAsync().Wait(1000);
        Log.Write("end");
        return 0;
    }

    private static int RunHeadless(Options options)
    {
        using var show = new Show(options);
        var dev = DevServer.Start(show, options.DevPort > 0 ? options.DevPort : 5199);
        show.Start();
        using var quit = new ManualResetEventSlim();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; quit.Set(); };
        AppDomain.CurrentDomain.ProcessExit += (_, _) => quit.Set();
        quit.Wait();
        dev.StopAsync().Wait(1000);
        return 0;
    }

    private static void ShowRunning()
    {
        using var me = Process.GetCurrentProcess();
        foreach (var p in Process.GetProcessesByName(me.ProcessName))
            using (p)
            {
                if (p.Id == me.Id || p.MainWindowHandle == 0) continue;
                if (Native.IsIconic(p.MainWindowHandle)) Native.ShowWindow(p.MainWindowHandle, 9);
                Native.SetForegroundWindow(p.MainWindowHandle);
                return;
            }
    }
}

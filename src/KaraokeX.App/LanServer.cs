using System.Collections.Concurrent;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace KaraokeX.App;

/// <summary>
/// A small web server for the phones in the same house. Off until the host switches it on, only reachable with the
/// secret in the QR code, and limited in what and how often it accepts.
/// </summary>
internal abstract class LanServer(Show show, int firstPort, int maxBody) : IDisposable
{
    private sealed class Bucket { public double Tokens = 16; public long At = Environment.TickCount64; }

    protected Show Show { get; } = show;
    private readonly ConcurrentDictionary<string, Bucket> _buckets = new();
    private readonly SemaphoreSlim _switch = new(1, 1);
    private WebApplication? _app;
    private string _token = "";
    private int _port;

    public string? Url { get; private set; }
    protected string Problem { get; private set; } = "";

    public static string NewToken() => RandomNumberGenerator.GetString("abcdefghjkmnpqrstuvwxyz23456789", 14);

    /// <summary>The pages and answers of this server.</summary>
    protected abstract void Map(WebApplication app);
    /// <summary>With a certificate the server speaks https.</summary>
    protected virtual X509Certificate2? Certificate() => null;
    protected abstract string Policy { get; }
    protected abstract string PageAddress(string host, string token);
    /// <summary>What a request takes from the caller's allowance of 5 a second.</summary>
    protected virtual double Cost(HttpRequest request) => 1;

    public async Task Start(string token)
    {
        await _switch.WaitAsync();
        try
        {
            _token = token;
            Problem = "";
            if (_app is not null) { SetUrl(); return; }
            var certificate = Certificate();
            for (var port = firstPort; port < firstPort + 10; port++)
            {
                var app = Build(port, certificate);
                try { await app.StartAsync(); }
                catch (Exception e) when (e is IOException or SocketException) { await app.DisposeAsync(); continue; }
                _app = app;
                _port = port;
                SetUrl();
                Log.Write($"{GetType().Name} on port {port}");
                return;
            }
            Problem = "เปิดหน้าสำหรับมือถือไม่ได้ พอร์ตถูกใช้หมด";
        }
        finally { _switch.Release(); }
    }

    private void SetUrl()
    {
        var ip = Addresses().FirstOrDefault();
        Url = ip is null ? null : PageAddress($"{ip}:{_port}", _token);
        if (Url is null) Problem = "เครื่องนี้ยังไม่ได้ต่อเครือข่าย Wi-Fi หรือสาย LAN";
    }

    public async Task Stop()
    {
        await _switch.WaitAsync();
        try
        {
            Url = null;
            if (_app is null) return;
            using var limit = new CancellationTokenSource(1500);
            try { await _app.StopAsync(limit.Token); } catch (OperationCanceledException) { }
            await _app.DisposeAsync();
            _app = null;
        }
        finally { _switch.Release(); }
    }

    /// <summary>The addresses other devices on the home network can reach, the likeliest first: real adapters that have a router.</summary>
    protected static List<IPAddress> Addresses() => [.. NetworkInterface.GetAllNetworkInterfaces()
        .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel))
        .Select(n => (Net: n, Props: n.GetIPProperties()))
        .Where(x => x.Props.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any)))
        .OrderBy(x => x.Net.Description.Contains("virtual", StringComparison.OrdinalIgnoreCase) || x.Net.Description.Contains("vpn", StringComparison.OrdinalIgnoreCase) ? 1 : 0)
        .SelectMany(x => x.Props.UnicastAddresses).Select(a => a.Address).Where(a => a.AddressFamily == AddressFamily.InterNetwork)];

    private WebApplication Build(int port, X509Certificate2? certificate)
    {
        var b = WebApplication.CreateSlimBuilder(new WebApplicationOptions { ContentRootPath = AppContext.BaseDirectory });
        b.Logging.ClearProviders();
        if (certificate is not null) b.WebHost.UseKestrelHttpsConfiguration();
        b.WebHost.ConfigureKestrel(k =>
        {
            k.Listen(IPAddress.Any, port, o => { if (certificate is not null) o.UseHttps(certificate); });
            k.AddServerHeader = false;
            k.Limits.MaxRequestBodySize = maxBody;
            k.Limits.MaxConcurrentConnections = 300;
            k.Limits.RequestHeadersTimeout = TimeSpan.FromSeconds(8);
            k.Limits.KeepAliveTimeout = TimeSpan.FromSeconds(30);
        });
        var app = b.Build();
        app.Use(async (http, next) =>
        {
            var h = http.Response.Headers;
            h["X-Content-Type-Options"] = "nosniff";
            h["Referrer-Policy"] = "no-referrer";
            h["X-Frame-Options"] = "DENY";
            h["Content-Security-Policy"] = Policy;
            if (!Allow(http.Connection.RemoteIpAddress?.ToString() ?? "?", Cost(http.Request))) { http.Response.StatusCode = 429; return; }
            try { await next(); }
            catch (UserError e) { http.Response.StatusCode = 400; await http.Response.WriteAsJsonAsync(new { error = e.Message }, Json.Options); }
            catch (Exception e) when (e is BadHttpRequestException or System.Text.Json.JsonException) { http.Response.StatusCode = 400; }
            catch (OperationCanceledException) when (http.RequestAborted.IsCancellationRequested) { }
            catch (Exception e) when (!http.Response.HasStarted) { Log.Error("phone", e); http.Response.StatusCode = 500; }
        });
        Map(app);
        return app;
    }

    /// <summary>A name for a phone made from its secret id: the id itself is never stored or passed on.</summary>
    protected static string Mark(string id) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(id)))[..16];

    protected bool Known(string token) => CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(token), Encoding.UTF8.GetBytes(_token));

    /// <summary>A name typed on a phone, without control characters and marks that turn the text around.</summary>
    public static string Clean(string? name) =>
        string.Concat((name ?? "").EnumerateRunes().Where(r => !Rune.IsControl(r) && r.Value is not (0xFFFD or >= 0x202A and <= 0x202E or >= 0x2066 and <= 0x2069)).Take(24)).Trim();

    /// <summary>A few quick taps are fine, a flood is not.</summary>
    private bool Allow(string ip, double cost)
    {
        if (_buckets.Count > 2000) _buckets.Clear();
        var b = _buckets.GetOrAdd(ip, _ => new Bucket());
        lock (b)
        {
            var now = Environment.TickCount64;
            b.Tokens = Math.Min(16, b.Tokens + (now - b.At) / 1000.0 * 5);
            b.At = now;
            if (b.Tokens < cost) return false;
            b.Tokens -= cost;
            return true;
        }
    }

    public void Dispose() { Task.Run(Stop).Wait(2500); }
}

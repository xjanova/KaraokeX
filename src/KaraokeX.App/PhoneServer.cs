using System.Collections.Concurrent;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace KaraokeX.App;

/// <summary>
/// The page that guests open on their phones to send gifts and book songs. Off until the host switches it
/// on, only reachable with the secret in the QR code, and limited in what and how often it accepts.
/// </summary>
internal sealed class PhoneServer(Show show) : IDisposable
{
    private const int FirstPort = 5805, StartCoins = 1000;

    private sealed class Guest { public int Coins = StartCoins; public string Name = "", Mark = ""; public int Avatar; public long Seen; public readonly Queue<string> Orders = new(); }
    private sealed class Bucket { public double Tokens = 16; public long At = Environment.TickCount64; }

    private readonly ConcurrentDictionary<string, Guest> _guests = new();
    private readonly ConcurrentDictionary<string, Bucket> _buckets = new();
    private readonly SemaphoreSlim _switch = new(1, 1);
    private WebApplication? _app;
    private string _token = "";

    public string? Url { get; private set; }
    private string _problem = "";

    public static string NewToken() => RandomNumberGenerator.GetString("abcdefghjkmnpqrstuvwxyz23456789", 14);

    public object Info() => new { on = Url is not null, url = Url, problem = _problem, guests = _guests.Count };

    /// <summary>Every finished song gives the audience a little more to spend.</summary>
    public void SongEnded() { foreach (var g in _guests.Values) lock (g) g.Coins = Math.Min(5000, g.Coins + 100); }

    public async Task Start(string token)
    {
        await _switch.WaitAsync();
        try
        {
            _token = token;
            _problem = "";
            if (_app is not null) { Url = Address(); return; }
            for (var port = FirstPort; port < FirstPort + 10; port++)
            {
                var app = Build(port);
                try { await app.StartAsync(); }
                catch (Exception e) when (e is IOException or SocketException) { await app.DisposeAsync(); continue; }
                _app = app;
                _port = port;
                Url = Address();
                if (Url is null) _problem = "เครื่องนี้ยังไม่ได้ต่อเครือข่าย Wi-Fi หรือสาย LAN";
                Log.Write($"phone page on port {port}");
                return;
            }
            _problem = "เปิดหน้าสำหรับมือถือไม่ได้ พอร์ตถูกใช้หมด";
        }
        finally { _switch.Release(); }
    }

    private int _port;

    private string? Address()
    {
        var ip = LocalAddress();
        return ip is null ? null : $"http://{ip}:{_port}/k/{_token}/";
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

    /// <summary>The address other devices on the home network can reach: a real adapter that has a router.</summary>
    private static IPAddress? LocalAddress() => NetworkInterface.GetAllNetworkInterfaces()
        .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel))
        .Select(n => (Net: n, Props: n.GetIPProperties()))
        .Where(x => x.Props.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any)))
        .OrderBy(x => x.Net.Description.Contains("virtual", StringComparison.OrdinalIgnoreCase) || x.Net.Description.Contains("vpn", StringComparison.OrdinalIgnoreCase) ? 1 : 0)
        .SelectMany(x => x.Props.UnicastAddresses).Select(a => a.Address).FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork);

    private WebApplication Build(int port)
    {
        var b = WebApplication.CreateSlimBuilder(new WebApplicationOptions { ContentRootPath = AppContext.BaseDirectory });
        b.Logging.ClearProviders();
        b.WebHost.ConfigureKestrel(k =>
        {
            k.Listen(IPAddress.Any, port);
            k.AddServerHeader = false;
            k.Limits.MaxRequestBodySize = 4096;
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
            h["Content-Security-Policy"] = "default-src 'self'; img-src 'self' data:; style-src 'self' 'unsafe-inline'";
            if (!Allow(http.Connection.RemoteIpAddress?.ToString() ?? "?", http.Request.Path.StartsWithSegments("/k") ? 1 : 0.1)) { http.Response.StatusCode = 429; return; }
            try { await next(); }
            catch (UserError e) { http.Response.StatusCode = 400; await http.Response.WriteAsJsonAsync(new { error = e.Message }, Json.Options); }
            catch (Exception e) when (e is BadHttpRequestException or System.Text.Json.JsonException) { http.Response.StatusCode = 400; }
            catch (Exception e) when (!http.Response.HasStarted) { Log.Error("phone", e); http.Response.StatusCode = 500; }
        });
        foreach (var folder in (string[])["phone", "img", "fonts"])
        {
            var path = Path.Combine(show.Options.Web, folder);
            if (Directory.Exists(path)) app.UseStaticFiles(new StaticFileOptions { FileProvider = new PhysicalFileProvider(path), RequestPath = "/" + folder,
                // the page must be the one of this version; pictures and fonts hardly ever change
                OnPrepareResponse = c => c.Context.Response.Headers.CacheControl = folder == "phone" ? "no-cache" : "public, max-age=86400" });
        }

        app.MapGet("/k/{token}/", (string token, HttpContext http) =>
        {
            if (!Known(token)) return Results.NotFound();
            http.Response.Headers.CacheControl = "no-store";
            return Results.File(Path.Combine(show.Options.Web, "phone", "index.html"), "text/html; charset=utf-8");
        });
        app.MapPost("/k/{token}/state", async (string token, Hello m) =>
        {
            if (!Known(token)) return Results.NotFound();
            var g = Who(m.Guest, m.Name, m.Avatar);
            return Results.Json(new { coins = g.Coins, show = await show.PhoneState(g.Mark), gifts = Show.Gifts.Select(x => new { id = x.Id, name = x.Name, price = x.Price }) }, Json.Options);
        });
        app.MapPost("/k/{token}/gift", async (string token, GiftOrder m) =>
        {
            if (!Known(token)) return Results.NotFound();
            var g = Who(m.Guest, m.Name, m.Avatar);
            var gift = Show.Gifts.FirstOrDefault(x => x.Id == m.Gift);
            if (gift.Id is null) throw new UserError("ไม่รู้จักของขวัญนี้");
            var count = Math.Clamp(m.Count, 1, 20);
            var order = (m.Order ?? "")[..Math.Min(40, (m.Order ?? "").Length)];
            lock (g)
            {
                // the phone asks again when the answer was lost on the way: do not send and charge twice
                if (order.Length > 0 && g.Orders.Contains(order)) return Results.Json(new { coins = g.Coins }, Json.Options);
                if (g.Coins < gift.Price * count) throw new UserError("เหรียญไม่พอ รอเพลงจบแล้วจะได้เหรียญเพิ่มนะ");
                g.Coins -= gift.Price * count;
                if (order.Length > 0) { g.Orders.Enqueue(order); if (g.Orders.Count > 8) g.Orders.Dequeue(); }
            }
            await show.PhoneGift(gift.Id, count, g.Name, g.Avatar);
            return Results.Json(new { coins = g.Coins }, Json.Options);
        });
        app.MapPost("/k/{token}/search", async (string token, Query m) =>
            !Known(token) ? Results.NotFound() : Results.Json(await show.PhoneSearch((m.Q ?? "")[..Math.Min(80, (m.Q ?? "").Length)]), Json.Options));
        app.MapPost("/k/{token}/book", async (string token, Book m) =>
        {
            if (!Known(token)) return Results.NotFound();
            var g = Who(m.Guest, m.Name, m.Avatar);
            await show.PhoneBook((m.Code ?? "")[..Math.Min(20, (m.Code ?? "").Length)], g.Name, g.Avatar, g.Mark);
            return Results.Json(new { ok = true }, Json.Options);
        });
        app.MapPost("/k/{token}/cancel", async (string token, Cancel m) =>
        {
            if (!Known(token)) return Results.NotFound();
            await show.PhoneCancel(m.Uid, Mark(m.Guest ?? ""));
            return Results.Json(new { ok = true }, Json.Options);
        });
        return app;
    }

    private sealed record Hello(string? Guest, string? Name, int Avatar);
    private sealed record GiftOrder(string? Guest, string? Name, int Avatar, string? Gift, int Count, string? Order);
    private sealed record Query(string? Q);
    private sealed record Book(string? Guest, string? Name, int Avatar, string? Code);
    private sealed record Cancel(string? Guest, int Uid);

    private static string Mark(string id) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(id)))[..16];

    private bool Known(string token) => CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(token), Encoding.UTF8.GetBytes(_token));

    private Guest Who(string? id, string? name, int avatar)
    {
        id ??= "";
        if (id.Length is < 8 or > 40) throw new UserError("โหลดหน้านี้ใหม่อีกครั้งนะ");
        if (_guests.Count > 400) foreach (var old in _guests.OrderBy(g => g.Value.Seen).Take(100)) _guests.TryRemove(old.Key, out _);
        var g = _guests.GetOrAdd(id, _ => new Guest { Mark = Mark(id) });
        var clean = string.Concat((name ?? "").EnumerateRunes().Where(r => !Rune.IsControl(r) && r.Value is not (0xFFFD or >= 0x202A and <= 0x202E or >= 0x2066 and <= 0x2069)).Take(24)).Trim();
        g.Name = clean.Length > 0 ? clean : "แขกรับเชิญ";
        g.Avatar = Math.Clamp(avatar, 0, 63);
        g.Seen = Environment.TickCount64;
        return g;
    }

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

using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace KaraokeX.App;

/// <summary>
/// The page that turns a phone into a camera. Browsers give a page the camera only over https, and nobody signs an
/// address inside a home, so the certificate is made on this PC: the phone warns once, and the words beside the code
/// say what to press. Only short messages pass through here; the picture travels straight from the phone to the screens.
/// </summary>
internal sealed class CameraServer(Show show) : LanServer(show, 5825, 200_000)
{
    private const int MaxText = 16_000, MaxLines = 12;

    /// <summary>What waits for one phone. A message stays until the phone has said that it got it.</summary>
    private sealed class Line
    {
        private readonly List<(long Id, string Data, long At)> _waiting = [];
        private TaskCompletionSource _news = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private long _last = Environment.TickCount64 * 1000; // goes on counting after a restart
        public long Seen = Environment.TickCount64;
        public long Heard;

        public void Add(string data)
        {
            lock (_waiting)
            {
                if (_waiting.Count >= 40) _waiting.RemoveAt(0);
                _waiting.Add((++_last, data, Environment.TickCount64));
                _news.TrySetResult();
            }
        }

        public async Task<List<(long Id, string Data)>> Get(long after, int wait, CancellationToken gone)
        {
            Task news;
            lock (_waiting)
            {
                _waiting.RemoveAll(m => m.Id <= after || Environment.TickCount64 - m.At > 120_000);
                if (_waiting.Count == 0 && _news.Task.IsCompleted) _news = new(TaskCreationOptions.RunContinuationsAsynchronously);
                news = _news.Task;
            }
            if (!news.IsCompleted && wait > 0) await Task.WhenAny(news, Task.Delay(wait, gone));
            lock (_waiting) return [.. _waiting.Select(m => (m.Id, m.Data))];
        }
    }

    private readonly ConcurrentDictionary<string, Line> _lines = new();

    public object Info() => new { on = Url is not null, url = Url, problem = Problem };

    protected override string Policy => "default-src 'self'; img-src 'self' data:; style-src 'self' 'unsafe-inline'; media-src 'self' blob: mediastream:";
    // LINE opens links in its own browser, which has no camera; this asks it for the real one
    protected override string PageAddress(string host, string token) => $"https://{host}/c/{token}/?openExternalBrowser=1";
    protected override X509Certificate2 Certificate() => HomeCertificate.Get(Show.Options.Data, Addresses());

    /// <summary>Something for one phone.</summary>
    public void Say(string mark, object data) { if (_lines.TryGetValue(mark, out var l)) l.Add(Json.Text(data)); }

    /// <summary>Milliseconds since the phone was last heard; a phone that nobody knows was never heard.</summary>
    public long Silence(string mark) => _lines.TryGetValue(mark, out var l) ? Environment.TickCount64 - Volatile.Read(ref l.Seen) : long.MaxValue;

    public void Forget(string mark) => _lines.TryRemove(mark, out _);

    protected override void Map(WebApplication app)
    {
        var folder = Path.Combine(Show.Options.Web, "phone");
        app.MapGet("/c/{token}/", (string token, HttpContext http) => Page(token, http, "cam.html", "text/html; charset=utf-8"));
        app.MapGet("/c/{token}/cam.js", (string token, HttpContext http) => Page(token, http, "cam.js", "text/javascript; charset=utf-8"));
        app.MapGet("/c/{token}/cam.css", (string token, HttpContext http) => Page(token, http, "cam.css", "text/css; charset=utf-8"));
        app.MapPost("/c/{token}/link", async (string token, Letter m, HttpContext http) =>
        {
            if (!Known(token)) return Results.NotFound();
            if (m.Me is not { Length: >= 16 and <= 40 }) return Results.BadRequest();
            var mark = Mark(m.Me);
            if (!_lines.TryGetValue(mark, out var line))
            {
                if (_lines.Count >= MaxLines) foreach (var old in _lines.Where(l => Silence(l.Key) > 60_000)) _lines.TryRemove(old.Key, out _);
                if (_lines.Count >= MaxLines) throw new UserError("กล้องต่ออยู่เต็มแล้ว ให้เจ้าของเครื่องเอากล้องที่ไม่ใช้ออกก่อน");
                line = _lines.GetOrAdd(mark, _ => new Line());
            }
            Volatile.Write(ref line.Seen, Environment.TickCount64);
            var said = m.Send ?? [];
            foreach (var text in said.Take(20))
            {
                if (text is not { Length: > 1 and <= MaxText }) continue;
                var a = new Args(System.Text.Json.JsonSerializer.Deserialize<System.Text.Json.JsonElement>(text));
                if (a.Element.ValueKind != System.Text.Json.JsonValueKind.Object) continue;
                // the phone sends again when the answer was lost on the way
                var n = a.Element.TryGetProperty("n", out var number) && number.TryGetInt64(out var value) ? value : 0;
                lock (line) { if (n > 0 && n <= line.Heard) continue; line.Heard = n; }
                Show.PhoneCameraSaid(mark, a);
            }
            var news = await line.Get(m.After, said.Length > 0 ? 0 : 15_000, http.RequestAborted);
            Volatile.Write(ref line.Seen, Environment.TickCount64);
            return Results.Json(new { success = true, data = new { messages = news.Select(x => new { id = x.Id, data = x.Data }), after = news.Count > 0 ? news[^1].Id : m.After, interval = 0 } }, Json.Options);
        });

        IResult Page(string token, HttpContext http, string name, string type)
        {
            if (!Known(token)) return Results.NotFound();
            http.Response.Headers.CacheControl = "no-store";
            http.Response.Headers["Permissions-Policy"] = "camera=(self)";
            return Results.File(Path.Combine(folder, name), type);
        }
    }

    private sealed record Letter(string? Me, long After, string[]? Send);
}

/// <summary>A certificate for the addresses of this PC in the home network. It is kept, so that a phone warns only once.</summary>
internal static class HomeCertificate
{
    public static X509Certificate2 Get(string folder, List<IPAddress> here)
    {
        var path = Path.Combine(folder, "camera.cert");
        if (here.Count == 0) here = [IPAddress.Loopback];
        try
        {
            if (File.Exists(path))
            {
                var old = X509CertificateLoader.LoadPkcs12(ProtectedData.Unprotect(File.ReadAllBytes(path), null, DataProtectionScope.CurrentUser), null);
                var known = old.Extensions.OfType<X509SubjectAlternativeNameExtension>().SelectMany(x => x.EnumerateIPAddresses()).ToHashSet();
                if (old.NotAfter > DateTime.Now.AddDays(3) && known.Contains(here[0])) return old;
                old.Dispose();
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or CryptographicException) { Log.Write("camera certificate: " + e.Message); }

        using var key = RSA.Create(2048);
        var ask = new CertificateRequest("CN=KaraokeX", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var names = new SubjectAlternativeNameBuilder();
        foreach (var a in here) names.AddIpAddress(a);
        ask.CertificateExtensions.Add(names.Build());
        ask.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        ask.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, true));
        ask.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], false)); // for a web server
        using var made = ask.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(390)); // phones refuse longer ones
        var file = made.Export(X509ContentType.Pfx);
        try { File.WriteAllBytes(path, ProtectedData.Protect(file, null, DataProtectionScope.CurrentUser)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or CryptographicException) { Log.Error("camera certificate", e); }
        return X509CertificateLoader.LoadPkcs12(file, null); // Windows cannot serve with a key that exists only in memory
    }
}

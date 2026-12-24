using System.Collections.Concurrent;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.FileProviders;

namespace KaraokeX.App;

/// <summary>The page that guests open on their phones to send gifts and book songs.</summary>
internal sealed class PhoneServer(Show show) : LanServer(show, 5805, 4096)
{
    private const int StartCoins = 1000;

    private sealed class Guest { public int Coins = StartCoins; public string Name = "", Mark = ""; public int Avatar; public long Seen; public readonly Queue<string> Orders = new(); }

    private readonly ConcurrentDictionary<string, Guest> _guests = new();

    public object Info() => new { on = Url is not null, url = Url, problem = Problem, guests = _guests.Count };

    /// <summary>Every finished song gives the audience a little more to spend.</summary>
    public void SongEnded() { foreach (var g in _guests.Values) lock (g) g.Coins = Math.Min(5000, g.Coins + 100); }

    protected override string Policy => "default-src 'self'; img-src 'self' data:; style-src 'self' 'unsafe-inline'";
    protected override string PageAddress(string host, string token) => $"http://{host}/k/{token}/";
    protected override double Cost(HttpRequest request) => request.Path.StartsWithSegments("/k") ? 1 : 0.1;

    protected override void Map(WebApplication app)
    {
        foreach (var folder in (string[])["phone", "img", "fonts"])
        {
            var path = Path.Combine(Show.Options.Web, folder);
            if (Directory.Exists(path)) app.UseStaticFiles(new StaticFileOptions { FileProvider = new PhysicalFileProvider(path), RequestPath = "/" + folder,
                // the page must be the one of this version; pictures and fonts hardly ever change
                OnPrepareResponse = c => c.Context.Response.Headers.CacheControl = folder == "phone" ? "no-cache" : "public, max-age=86400" });
        }

        app.MapGet("/k/{token}/", (string token, HttpContext http) =>
        {
            if (!Known(token)) return Results.NotFound();
            http.Response.Headers.CacheControl = "no-store";
            return Results.File(Path.Combine(Show.Options.Web, "phone", "index.html"), "text/html; charset=utf-8");
        });
        app.MapPost("/k/{token}/state", async (string token, Hello m) =>
        {
            if (!Known(token)) return Results.NotFound();
            var g = Who(m.Guest, m.Name, m.Avatar);
            return Results.Json(new { coins = g.Coins, show = await Show.PhoneState(g.Mark), gifts = Show.Gifts.Select(x => new { id = x.Id, name = x.Name, price = x.Price }) }, Json.Options);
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
            await Show.PhoneGift(gift.Id, count, g.Name, g.Avatar);
            return Results.Json(new { coins = g.Coins }, Json.Options);
        });
        app.MapPost("/k/{token}/search", async (string token, Query m) =>
            !Known(token) ? Results.NotFound() : Results.Json(await Show.PhoneSearch((m.Q ?? "")[..Math.Min(80, (m.Q ?? "").Length)]), Json.Options));
        app.MapPost("/k/{token}/book", async (string token, Book m) =>
        {
            if (!Known(token)) return Results.NotFound();
            var g = Who(m.Guest, m.Name, m.Avatar);
            await Show.PhoneBook((m.Code ?? "")[..Math.Min(20, (m.Code ?? "").Length)], g.Name, g.Avatar, g.Mark);
            return Results.Json(new { ok = true }, Json.Options);
        });
        app.MapPost("/k/{token}/cancel", async (string token, Cancel m) =>
        {
            if (!Known(token)) return Results.NotFound();
            await Show.PhoneCancel(m.Uid, Mark(m.Guest ?? ""));
            return Results.Json(new { ok = true }, Json.Options);
        });
    }

    private sealed record Hello(string? Guest, string? Name, int Avatar);
    private sealed record GiftOrder(string? Guest, string? Name, int Avatar, string? Gift, int Count, string? Order);
    private sealed record Query(string? Q);
    private sealed record Book(string? Guest, string? Name, int Avatar, string? Code);
    private sealed record Cancel(string? Guest, int Uid);

    private Guest Who(string? id, string? name, int avatar)
    {
        id ??= "";
        if (id.Length is < 8 or > 40) throw new UserError("โหลดหน้านี้ใหม่อีกครั้งนะ");
        if (_guests.Count > 400) foreach (var old in _guests.OrderBy(g => g.Value.Seen).Take(100)) _guests.TryRemove(old.Key, out _);
        var g = _guests.GetOrAdd(id, _ => new Guest { Mark = Mark(id) });
        g.Name = Clean(name) is { Length: > 0 } n ? n : "แขกรับเชิญ";
        g.Avatar = Math.Clamp(avatar, 0, 63);
        g.Seen = Environment.TickCount64;
        return g;
    }
}

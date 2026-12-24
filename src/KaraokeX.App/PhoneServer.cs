using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.FileProviders;

namespace KaraokeX.App;

/// <summary>The page that guests open on their phones to send gifts, book songs and look at their trophies.</summary>
internal sealed class PhoneServer(Show show) : LanServer(show, 5805, 4096)
{
    public object Info() => new { on = Url is not null, url = Url, problem = Problem };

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

        // the page draws its own QR codes; nothing else of that folder is its business
        app.MapGet("/vendor/qrcode.mjs", (HttpContext http) =>
        {
            http.Response.Headers.CacheControl = "no-cache";
            return Results.File(Path.Combine(Show.Options.Web, "vendor", "qrcode.mjs"), "text/javascript; charset=utf-8");
        });
        app.MapGet("/k/{token}/", (string token, HttpContext http) =>
        {
            if (!Known(token)) return Results.NotFound();
            http.Response.Headers.CacheControl = "no-store";
            return Results.File(Path.Combine(Show.Options.Web, "phone", "index.html"), "text/html; charset=utf-8");
        });
        app.MapPost("/k/{token}/state", async (string token, Hello m, HttpContext http) =>
            !Known(token) ? Results.NotFound() : Results.Json(await Show.PhoneState(Who(http, m.Guest, m.Name, m.Avatar, m.Renamed), m.Heard, Short(m.To, 40)), Json.Options));
        app.MapPost("/k/{token}/gift", async (string token, GiftOrder m, HttpContext http) =>
            !Known(token) ? Results.NotFound() : Results.Json(new { coins = await Show.PhoneGift(Who(http, m.Guest, m.Name, m.Avatar), Short(m.Gift, 20), m.Count, Short(m.To, 40), Short(m.Order, 40)) }, Json.Options));
        app.MapPost("/k/{token}/ask", async (string token, Wish m, HttpContext http) =>
        {
            if (!Known(token)) return Results.NotFound();
            await Show.PhoneAsk(Who(http, m.Guest, m.Name, m.Avatar), m.Coins);
            return Results.Json(new { ok = true }, Json.Options);
        });
        app.MapPost("/k/{token}/honours", async (string token, Hello m, HttpContext http) =>
            !Known(token) ? Results.NotFound() : Results.Json(await Show.PhoneHonours(Who(http, m.Guest, m.Name, m.Avatar)), Json.Options));
        app.MapPost("/k/{token}/link", async (string token, Link m, HttpContext http) =>
            !Known(token) ? Results.NotFound() : Results.Json(await Show.PhoneLink(Who(http, m.Guest, m.Name, m.Avatar), Short(m.Code, 20), m.Sure), Json.Options));
        app.MapPost("/k/{token}/search", async (string token, Query m) =>
            !Known(token) ? Results.NotFound() : Results.Json(await Show.PhoneSearch(Short(m.Q, 80)), Json.Options));
        app.MapPost("/k/{token}/book", async (string token, Book m, HttpContext http) =>
        {
            if (!Known(token)) return Results.NotFound();
            await Show.PhoneBook(Who(http, m.Guest, m.Name, m.Avatar), Short(m.Code, 20));
            return Results.Json(new { ok = true }, Json.Options);
        });
        app.MapPost("/k/{token}/cancel", async (string token, Cancel m) =>
        {
            if (!Known(token)) return Results.NotFound();
            await Show.PhoneCancel(m.Uid, Mark(m.Guest ?? ""));
            return Results.Json(new { ok = true }, Json.Options);
        });
    }

    private sealed record Hello(string? Guest, string? Name, int Avatar, bool Renamed, long Heard, string? To);
    private sealed record GiftOrder(string? Guest, string? Name, int Avatar, string? Gift, int Count, string? To, string? Order);
    private sealed record Wish(string? Guest, string? Name, int Avatar, int Coins);
    private sealed record Link(string? Guest, string? Name, int Avatar, string? Code, bool Sure);
    private sealed record Query(string? Q);
    private sealed record Book(string? Guest, string? Name, int Avatar, string? Code);
    private sealed record Cancel(string? Guest, int Uid);

    private static string Short(string? s, int most) => s is null ? "" : s.Length > most ? s[..most] : s;

    private static Show.Caller Who(HttpContext http, string? id, string? name, int avatar, bool renamed = false)
    {
        if (id is not { Length: >= 8 and <= 40 }) throw new UserError("โหลดหน้านี้ใหม่อีกครั้งนะ");
        return new(Mark(id), Clean(name), Math.Clamp(avatar, 0, 63), renamed, http.Connection.RemoteIpAddress?.ToString() ?? "");
    }
}

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace KaraokeX.App;

// What the site sends: news banners and the songs of XMAN Studio. All lists may be missing.
public sealed record Picture(string? Url, string? Sha256, long Bytes, int Width, int Height);
public sealed record Banner(int Id, string? Title, string? Body, Picture? Image, string? Link, string? Button, long? StartsAt, long? EndsAt, int Sort);
public sealed record Feed(List<Banner>? Banners, List<string>? Rules);
public sealed record XmanSong(int Id, string? Code, string? Title, string? Artist, string? Kind, int Seconds, Picture? Cover, int Sort);
public sealed record Category(string? Slug, string? Name, string? NameEn, string? Description, string? Kind, string? Region, string? Status, int PriceMonth, int PriceYear, Picture? Cover, int Count, int Sort, List<XmanSong>? Songs);
public sealed record Catalog(List<Category>? Categories);

/// <summary>An answer kept on this PC, so that it is there without the internet too.</summary>
public sealed class Kept
{
    public string Tag { get; set; } = "";
    public DateTime At { get; set; }
    public string Body { get; set; } = "";
}

/// <summary>Where a song can be played from or downloaded, for a short time.</summary>
internal sealed record OpenSong(string Kind, string Url, string Sha256, long Bytes, string Name);

internal sealed partial class Site
{
    public static readonly JsonSerializerOptions Snake = new(JsonSerializerDefaults.Web) { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower, NumberHandling = JsonNumberHandling.AllowReadingFromString };

    private Uri Content(string path) => new(_root, "api/v1/karaokex/" + path);

    /// <summary>Only addresses on the site itself are ever opened or loaded.</summary>
    public bool IsOurs(string? url) => Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == _root.Scheme && u.Authority.Equals(_root.Authority, StringComparison.OrdinalIgnoreCase) && u.UserInfo.Length == 0;

    /// <summary>Null when nothing has changed since <paramref name="tag"/>. Throws when the site cannot be asked.</summary>
    public async Task<Kept?> Fetch(string path, string tag)
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var ask = new HttpRequestMessage(HttpMethod.Get, Content(path));
        if (tag.Length > 0 && EntityTagHeaderValue.TryParse(tag, out var t)) ask.Headers.IfNoneMatch.Add(t);
        using var r = await _http.SendAsync(ask, HttpCompletionOption.ResponseHeadersRead, stop.Token);
        if (r.StatusCode == HttpStatusCode.NotModified) return null;
        r.EnsureSuccessStatusCode();
        if (r.Content.Headers.ContentType?.MediaType != "application/json") throw new InvalidDataException("not json");
        return new Kept { Tag = r.Headers.ETag?.ToString() ?? "", At = DateTime.UtcNow, Body = System.Text.Encoding.UTF8.GetString(await ReadSome(r, 8 << 20, stop.Token)) };
    }

    private static async Task<byte[]> ReadSome(HttpResponseMessage r, long most, CancellationToken stop)
    {
        if (r.Content.Headers.ContentLength > most) throw new InvalidDataException("too large");
        await using var from = await r.Content.ReadAsStreamAsync(stop);
        var all = new MemoryStream();
        var buffer = new byte[1 << 16];
        for (int n; (n = await from.ReadAsync(buffer, stop)) > 0;)
        {
            if (all.Length + n > most) throw new InvalidDataException("too large");
            all.Write(buffer, 0, n);
        }
        return all.ToArray();
    }

    /// <summary>A picture or a song file, exactly as announced.</summary>
    public async Task<byte[]> Load(string url, string sha256, long most)
    {
        if (!IsOurs(url) || sha256.Length != 64) throw new InvalidDataException("no usable address or checksum");
        using var stop = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        using var r = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, stop.Token);
        r.EnsureSuccessStatusCode();
        if (!IsOurs(r.RequestMessage?.RequestUri?.AbsoluteUri)) throw new InvalidDataException("sent to another site");
        var data = await ReadSome(r, most, stop.Token);
        if (!Convert.ToHexStringLower(SHA256.HashData(data)).Equals(sha256, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("does not match its checksum");
        return data;
    }

    /// <summary>The signed permit; an empty text with the reason when the site gives none.</summary>
    public async Task<(string Token, string Code)> Permit(string key)
    {
        var (status, answer) = await PostTo(Content("entitlement"), new() { ["license_key"] = key, ["machine_id"] = Machine.Id, ["app_version"] = About.Version });
        return answer is not { } a ? ("", "HTTP " + status) : (Text(a, "token"), Text(a, "error_code"));
    }

    public async Task<(OpenSong? Song, string Code)> Open(int id, string key)
    {
        var (status, answer) = await PostTo(Content($"songs/{id}/open"), new() { ["license_key"] = key, ["machine_id"] = Machine.Id });
        if (answer is not { } a) return (null, "HTTP " + status);
        if (status == 404) return (null, "GONE");
        var kind = Text(a, "kind");
        var url = Text(a, kind == "video" ? "player_url" : "url");
        if (kind is not ("video" or "file") || !IsOurs(url)) return (null, Text(a, "error_code") is { Length: > 0 } c ? c : "HTTP " + status);
        return (new OpenSong(kind, url, Text(a, "sha256"), a.TryGetProperty("bytes", out var b) && b.TryGetInt64(out var n) ? n : 0, Text(a, "name")), "");
    }

    /// <summary>Starts joining this PC to an XMAN account: a code to compare, and the page where it is confirmed.</summary>
    public async Task<(string Code, string Secret, string Url, int Seconds, int Interval)?> Join()
    {
        var (_, answer) = await PostTo(Content("connect"), new() { ["machine_id"] = Machine.Id, ["machine_fingerprint"] = Machine.Fingerprint, ["app_version"] = About.Version });
        if (answer is not { } a || Text(a, "code") is not { Length: > 0 and < 20 } code || Text(a, "secret") is not { Length: > 0 } secret || !IsOurs(Text(a, "url"))) return null;
        int Number(string name, int standard, int low, int high) => a.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) ? Math.Clamp(n, low, high) : standard;
        return (code, secret, Text(a, "url"), Number("expires_in", 600, 60, 3600), Number("interval", 3, 2, 30));
    }

    /// <summary>pending, done (with the key) or expired; empty when the site did not answer.</summary>
    public async Task<(string Status, string Key)> Joined(string secret)
    {
        var (_, answer) = await PostTo(Content("connect/poll"), new() { ["secret"] = secret, ["machine_id"] = Machine.Id });
        return answer is { } a ? (Text(a, "status"), Text(a, "license_key")) : ("", "");
    }
}

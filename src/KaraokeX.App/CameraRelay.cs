using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace KaraokeX.App;

internal sealed partial class Site
{
    /// <summary>
    /// One question to the camera page of the site, which answers at once. Status 0: it could not be reached. Code: the
    /// site's own word for what is wrong; a gateway in between, or a site that is just being renewed, has none.
    /// </summary>
    public async Task<(int Status, string Code, JsonElement Data)> Live(string what, object body, CancellationToken stop)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
        limit.CancelAfter(TimeSpan.FromSeconds(8));
        try
        {
            using var ask = new HttpRequestMessage(HttpMethod.Post, Content("live/" + what)) { Content = JsonContent.Create(body) };
            using var r = await _http.SendAsync(ask, HttpCompletionOption.ResponseHeadersRead, limit.Token);
            if (r.Content.Headers.ContentType?.MediaType != "application/json") return ((int)r.StatusCode, "", default);
            var a = JsonSerializer.Deserialize<JsonElement>(await ReadSome(r, 16 << 20, limit.Token));
            if (a.ValueKind != JsonValueKind.Object) return ((int)r.StatusCode, "", default);
            return ((int)r.StatusCode, new Args(a).Text("error_code", 40), a.TryGetProperty("data", out var d) && d.ValueKind == JsonValueKind.Object ? d : default);
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or JsonException or IOException or InvalidDataException) { return (0, "", default); }
    }
}

/// <summary>
/// The other way for a phone to become a camera: its page stands on the XMAN Studio site, so the phone shows no warning
/// and Windows asks nothing about the firewall. Only the letters with which phone and screen find each other go through
/// the site; the picture stays in the house. The site cannot call this PC, so the program asks it for letters.
/// </summary>
internal sealed partial class CameraRelay(Show show, Site site) : IDisposable
{
    // Gap: letters are collected for a moment, so that the site is not flooded; Quiet: nobody came for a while
    private const int Gap = 600, Quiet = 10_000, MaxText = 16_000, MaxWaiting = 200;

    /// <summary>One code, and the phones that came with it.</summary>
    private sealed class Room(string name, string secret, string url)
    {
        public string Name => name;
        public string Secret => secret;
        public string Url => url;
        public readonly long Since = Environment.TickCount64;
        public readonly CancellationTokenSource Over = new();
        public readonly List<(string To, string Data)> Out = [];
        /// <summary>The phones of the last minute, and for how many seconds each of them was silent when the site last answered.</summary>
        public volatile Dictionary<string, int> Phones = [];
        public volatile bool Lost;
        public long Busy = Environment.TickCount64;
        /// <summary>Until then the phones from before a time without the internet still count as being here.</summary>
        public long Grace;
        private readonly SemaphoreSlim _news = new(0, 1);

        public void Call() { try { _news.Release(); } catch (SemaphoreFullException) { } }
        public Task News(int ms) => _news.WaitAsync(ms, Over.Token);
    }

    private readonly SemaphoreSlim _switch = new(1, 1);
    private Room? _room;

    /// <summary>What the phones scan; null while this way is closed.</summary>
    public string? Url => Volatile.Read(ref _room)?.Url;
    /// <summary>The site does not answer at the moment. Pictures that are on stage stay there.</summary>
    public bool Lost => Volatile.Read(ref _room)?.Lost ?? false;
    /// <summary>False once the site has said that it does not offer this.</summary>
    public bool Offered { get; private set; } = true;

    public bool Knows(string mark) => Volatile.Read(ref _room)?.Phones.ContainsKey(mark) ?? false;

    /// <summary>
    /// Milliseconds since the site heard the phone. Without the internet the number stands still: the phone cannot be
    /// asked, but its picture still comes.
    /// </summary>
    public long Silence(string mark) => Volatile.Read(ref _room) is { } r && r.Phones.TryGetValue(mark, out var s) ? s * 1000L : long.MaxValue;

    /// <summary>Somebody looks at the code: whoever scans it now should not have to wait.</summary>
    public void Wake() { if (Volatile.Read(ref _room) is { } r) { Volatile.Write(ref r.Busy, Environment.TickCount64); r.Call(); } }

    /// <summary>Something for one phone.</summary>
    public void Say(string mark, string text)
    {
        if (Volatile.Read(ref _room) is not { } r || !r.Phones.ContainsKey(mark)) return;
        lock (r.Out) { if (r.Out.Count >= MaxWaiting) r.Out.RemoveAt(0); r.Out.Add((mark.ToLowerInvariant(), text)); }
        r.Call();
    }

    [GeneratedRegex("^[a-z0-9]{6,32}$")] private static partial Regex RoomName();
    [GeneratedRegex("^[0-9a-f]{16}$")] private static partial Regex PhoneMark();

    /// <returns>False when the site gives no room; then there is the code of this PC.</returns>
    public async Task<bool> Start(bool renew)
    {
        await _switch.WaitAsync();
        try
        {
            if (renew && Interlocked.Exchange(ref _room, null) is { } old) _ = Close(old, 0);
            if (Volatile.Read(ref _room) is not null) return true;
            var (status, code, data) = await site.Live("open", new { machine_id = Machine.Id }, default);
            Offered = status is not (404 or 503);
            if (status != 200 || data.ValueKind != JsonValueKind.Object) { Log.Write($"camera page on the site: no room (HTTP {status} {code})"); return false; }
            var a = new Args(data);
            var (name, secret, url) = (a.Text("room", 40), a.Text("secret", 200), a.Text("url"));
            if (!RoomName().IsMatch(name) || secret.Length < 20 || !site.IsOurs(url)) { Log.Write("camera page on the site: an answer that cannot be used"); return false; }
            // LINE opens links in its own browser, which has no camera; this asks it for the real one
            var room = new Room(name, secret, url + (url.Contains('?') ? '&' : '?') + "openExternalBrowser=1");
            Volatile.Write(ref _room, room);
            _ = Task.Run(() => Talk(room));
            Log.Write("camera page on the site: open");
            return true;
        }
        finally { _switch.Release(); }
    }

    /// <summary>The code is not valid any more. Goodbyes that were just said still arrive: a quiet phone asks every few seconds.</summary>
    public async Task Stop()
    {
        await _switch.WaitAsync();
        try { if (Interlocked.Exchange(ref _room, null) is { } r) { r.Call(); _ = Close(r, 6000); } }
        finally { _switch.Release(); }
    }

    private async Task Close(Room r, int after)
    {
        if (after > 0) await Task.Delay(after);
        await r.Over.CancelAsync();
        await site.Live("close", new { room = r.Name, secret = r.Secret }, default);
    }

    private async Task Talk(Room r)
    {
        var heard = new Dictionary<string, long>();
        long after = 0;
        var misses = 0;
        try
        {
            while (true)
            {
                (string To, string Data)[] now;
                lock (r.Out) { now = [.. r.Out.Take(50)]; r.Out.RemoveRange(0, now.Length); }
                var (status, code, data) = await site.Live("host", new { room = r.Name, secret = r.Secret, after, send = now.Select(x => new { to = x.To, data = x.Data }) }, r.Over.Token);
                r.Over.Token.ThrowIfCancellationRequested();
                if (code is "ROOM_GONE" or "BAD_SECRET") { Gone(r); return; }
                if (status != 200 || data.ValueKind != JsonValueKind.Object)
                {
                    // what the site refuses it would refuse every time; everything else is said again
                    if (status is not (400 or 413 or 422)) lock (r.Out) r.Out.InsertRange(0, now);
                    if (++misses == 3) { Log.Write($"camera page on the site: no answer (HTTP {status} {code})"); Tell(r, true); }
                    await Task.Delay(Math.Min(15_000, 1500 * misses), r.Over.Token);
                    continue;
                }
                if (misses > 0) r.Grace = Environment.TickCount64 + 15_000;
                misses = 0;
                if (r.Lost) { Log.Write("camera page on the site: back"); Tell(r, false); }
                after = Hear(r, data, heard, after);
                var quiet = r.Phones.Count == 0 && Environment.TickCount64 - Volatile.Read(ref r.Busy) > 180_000;
                var wait = quiet ? Quiet : Math.Clamp(new Args(data).Int("interval", 2000), Gap, 5000);
                await Task.Delay(Gap, r.Over.Token);
                await r.News(wait - Gap);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { Log.Error("camera page on the site", e); Gone(r); }
    }

    /// <returns>The number of the last letter, which the site need not send again.</returns>
    private long Hear(Room r, JsonElement data, Dictionary<string, long> heard, long after)
    {
        var phones = new Dictionary<string, int>();
        foreach (var g in Each(data, "guests"))
            if (Mark(g) is { } mark) phones[mark] = Math.Max(0, new Args(g).Int("idle", 0));
        var letters = new List<(string Mark, Args Said)>();
        foreach (var m in Each(data, "messages"))
        {
            after = Math.Max(after, Number(m, "id"));
            if (Mark(m) is not { } mark || !m.TryGetProperty("data", out var d) || d.ValueKind != JsonValueKind.String || d.GetString() is not { Length: > 1 and <= MaxText } text) continue;
            JsonElement said;
            try { said = JsonSerializer.Deserialize<JsonElement>(text); } catch (JsonException) { continue; }
            if (said.ValueKind != JsonValueKind.Object) continue;
            phones.TryAdd(mark, 0);
            // a phone says it again when the answer was lost on the way
            var n = Number(said, "n");
            if (n > 0 && n <= heard.GetValueOrDefault(mark)) continue;
            heard[mark] = n;
            letters.Add((mark, new Args(said)));
        }
        // after a time without the internet the site knows nobody any more, but the phones speak up within seconds
        if (Environment.TickCount64 < r.Grace) foreach (var (mark, idle) in r.Phones) phones[mark] = Math.Min(idle, phones.GetValueOrDefault(mark, idle));
        r.Phones = phones; // before the letters: an answer goes only to a phone that is known here
        if (phones.Count > 0) Volatile.Write(ref r.Busy, Environment.TickCount64);
        // once the owner has closed it, only the goodbyes still go out
        if (r == Volatile.Read(ref _room)) foreach (var (mark, said) in letters) show.PhoneCameraSaid(mark, said);
        return Math.Max(after, Number(data, "after"));
    }

    private static long Number(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) ? n : 0;
    private static string? Mark(JsonElement e) => new Args(e).Text("from", 20) is var m && PhoneMark().IsMatch(m) ? m.ToUpperInvariant() : null;
    private static IEnumerable<JsonElement> Each(JsonElement data, string name) =>
        data.TryGetProperty(name, out var list) && list.ValueKind == JsonValueKind.Array ? list.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.Object).Take(500) : []; // 12 phones with 40 letters each

    private void Tell(Room r, bool lost) { r.Lost = lost; if (r == Volatile.Read(ref _room)) show.CameraRoomChanged(); }

    /// <summary>The site has forgotten the room, after a long sleep of this PC perhaps.</summary>
    private void Gone(Room r)
    {
        if (Interlocked.CompareExchange(ref _room, null, r) != r) return;
        Log.Write("camera page on the site: the room is gone");
        // one that did not last a minute would not last the next time either
        show.CameraRoomGone(Environment.TickCount64 - r.Since > 60_000);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _room, null) is not { } r) return;
        r.Over.Cancel();
        Task.Run(() => site.Live("close", new { room = r.Name, secret = r.Secret }, default)).Wait(1500);
    }
}

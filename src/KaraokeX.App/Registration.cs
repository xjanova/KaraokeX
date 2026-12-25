using System.Net;
using System.Net.Http.Json;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace KaraokeX.App;

/// <summary>The free key of this PC. The program works fully without one; the key only registers the copy.</summary>
public sealed class LicenseFile
{
    public string Key { get; set; } = "";
    public DateTime Since { get; set; }
    public DateTime Checked { get; set; }
    /// <summary>What the key opens, signed by the site; see <see cref="Rights"/>.</summary>
    public string Permit { get; set; } = "";
}

internal enum KeyAnswer { Yes, No, OtherPc, Unknown }

internal sealed record UpdateInfo(string Version, string Url, string Notes, string Sha256, long Size);

/// <summary>Talks to the XMAN Studio site: the free key and new versions here, news and songs in Content.cs.</summary>
internal sealed partial class Site : IDisposable
{
    public const string Home = "https://xman4289.com/";
    public const string Page = Home + "products/karaokex";

    private readonly Uri _root;
    private readonly HttpClient _http;

    public Site(string root)
    {
        _root = new Uri(root);
        _http = new HttpClient(new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(10) }) { Timeout = Timeout.InfiniteTimeSpan };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("KaraokeX/" + About.Version);
        _http.DefaultRequestHeaders.Accept.ParseAdd("application/json, */*;q=0.5");
    }

    private Uri Api(string path) => new(_root, "api/v1/product/karaokex/" + path);

    [GeneratedRegex("^[A-Z0-9]{2,12}(-[A-Z0-9]{2,12}){2,7}$")] private static partial Regex KeyShape();

    /// <summary>What people paste has spaces, line ends and small letters in it.</summary>
    public static string? CleanKey(string text)
    {
        var key = string.Concat(text.Where(c => !char.IsWhiteSpace(c) && c is not ('\u200b' or '\ufeff'))).Replace('–', '-').Replace('—', '-').ToUpperInvariant();
        return key.Length <= 64 && KeyShape().IsMatch(key) ? key : null;
    }

    public async Task<(KeyAnswer Answer, string Code)> Activate(string key, bool move)
    {
        var body = new Dictionary<string, string> { ["license_key"] = key, ["machine_id"] = Machine.Id, ["machine_fingerprint"] = Machine.Fingerprint, ["app_version"] = About.Version };
        if (move) body["force_rebind"] = "1";
        var (status, answer) = await Post("activate", body);
        if (answer is not { } a) return (KeyAnswer.Unknown, "HTTP " + status);
        if (Flag(a, "success")) return (KeyAnswer.Yes, "");
        var code = Text(a, "error_code");
        return code switch
        {
            "ALREADY_ACTIVATED_OTHER_DEVICE" => (KeyAnswer.OtherPc, code),
            "INVALID_LICENSE" or "LICENSE_REVOKED" or "LICENSE_EXPIRED" => (KeyAnswer.No, code),
            _ => (KeyAnswer.Unknown, code.Length > 0 ? code : "HTTP " + status),
        };
    }

    /// <summary>Only a clear answer from the site itself counts; a broken or busy site never takes a key away.</summary>
    public async Task<KeyAnswer> Validate(string key)
    {
        var (status, answer) = await Post("validate", new() { ["license_key"] = key, ["machine_id"] = Machine.Id });
        if (answer is not { } a) return KeyAnswer.Unknown;
        if (a.TryGetProperty("is_valid", out var valid) && valid.ValueKind is JsonValueKind.True or JsonValueKind.False) return valid.GetBoolean() ? KeyAnswer.Yes : KeyAnswer.No;
        return status == 404 && Text(a, "error_code") is "LICENSE_NOT_FOUND" or "INVALID_LICENSE" ? KeyAnswer.No : KeyAnswer.Unknown;
    }

    /// <summary>Null when there is nothing newer. Throws when the site cannot be asked.</summary>
    public async Task<UpdateInfo?> NewVersion()
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        using var r = await _http.GetAsync(Api("update/check?platform=windows&current_version=" + About.Version), stop.Token);
        // the product is not on the site yet, or it is closed for the moment: nothing to offer
        if (r.StatusCode == HttpStatusCode.NotFound) return null;
        r.EnsureSuccessStatusCode();
        var a = await r.Content.ReadFromJsonAsync<JsonElement>(stop.Token);
        if (a.ValueKind != JsonValueKind.Object || !Flag(a, "has_update")) return null;
        var latest = Text(a, "latest_version").TrimStart('v', 'V');
        if (!Version.TryParse(latest, out var v) || v <= Version.Parse(About.Version)) return null;
        var size = a.TryGetProperty("file_size", out var s) && s.ValueKind == JsonValueKind.Number && s.TryGetInt64(out var n) ? n : 0;
        var notes = Text(a, "changelog");
        return new UpdateInfo(latest, Text(a, "download_url"), notes.Length > 4000 ? notes[..4000] : notes, Text(a, "sha256").ToLowerInvariant(), size);
    }

    /// <summary>Downloads the installer. It is only handed out when it is exactly the file the site announced.</summary>
    public async Task<string> Download(UpdateInfo u, string folder, Action<int> progress, CancellationToken stop)
    {
        if (!Uri.TryCreate(u.Url, UriKind.Absolute, out var url) || url.Scheme != _root.Scheme || !url.Host.Equals(_root.Host, StringComparison.OrdinalIgnoreCase) || u.Sha256.Length != 64)
            throw new InvalidDataException("the update has no usable address or checksum");
        Directory.CreateDirectory(folder);
        foreach (var old in Directory.EnumerateFiles(folder, "KaraokeX-Setup-*")) try { File.Delete(old); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        var target = Path.Combine(folder, $"KaraokeX-Setup-{Version.Parse(u.Version)}.exe");
        await Fetch(url, target, u.Sha256, u.Size, false, progress, stop);
        return target;
    }

    /// <summary>Downloads one file. It gets its name only when its checksum is right.</summary>
    /// <param name="resume">Carry on with what an earlier try left behind.</param>
    public async Task Fetch(Uri url, string target, string sha256, long size, bool resume, Action<int> progress, CancellationToken stop)
    {
        var part = target + ".part";
        long done = resume && File.Exists(part) ? new FileInfo(part).Length : 0;
        if (done > size) done = 0;
        if (done == 0 || done < size)
        {
            using var ask = new HttpRequestMessage(HttpMethod.Get, url);
            if (done > 0) ask.Headers.Range = new(done, null);
            using var r = await _http.SendAsync(ask, HttpCompletionOption.ResponseHeadersRead, stop);
            r.EnsureSuccessStatusCode();
            if (r.StatusCode != HttpStatusCode.PartialContent) done = 0; // the whole file comes again
            var all = r.Content.Headers.ContentLength + done ?? size;
            await using var from = await r.Content.ReadAsStreamAsync(stop);
            await using var to = new FileStream(part, done > 0 ? FileMode.Append : FileMode.Create, FileAccess.Write);
            var buffer = new byte[1 << 17];
            var shown = -1;
            while (true)
            {
                using var wait = CancellationTokenSource.CreateLinkedTokenSource(stop);
                wait.CancelAfter(TimeSpan.FromSeconds(45)); // a dead line must not hang forever
                var n = await from.ReadAsync(buffer, wait.Token);
                if (n == 0) break;
                if ((done += n) > 1L << 30) throw new InvalidDataException("the file is too large");
                await to.WriteAsync(buffer.AsMemory(0, n), stop);
                var percent = all > 0 ? (int)Math.Min(100, done * 100 / all) : 0;
                if (percent != shown) progress(shown = percent);
            }
        }
        string sum;
        await using (var f = File.OpenRead(part)) sum = Convert.ToHexStringLower(await SHA256.HashDataAsync(f, stop));
        if (sum != sha256) { File.Delete(part); throw new InvalidDataException("the file does not match its checksum"); }
        File.Move(part, target, true);
    }

    private Task<(int Status, JsonElement? Answer)> Post(string path, Dictionary<string, string> body) => PostTo(Api(path), body);

    private async Task<(int Status, JsonElement? Answer)> PostTo(Uri to, object body)
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        try
        {
            using var r = await _http.PostAsJsonAsync(to, body, stop.Token);
            if ((int)r.StatusCode is 429 or >= 500 || r.Content.Headers.ContentType?.MediaType != "application/json") return ((int)r.StatusCode, null);
            var a = await r.Content.ReadFromJsonAsync<JsonElement>(stop.Token);
            return ((int)r.StatusCode, a.ValueKind == JsonValueKind.Object ? a : null);
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or JsonException or IOException or NotSupportedException) { Log.Write($"site {to.AbsolutePath}: {e.Message}"); return (0, null); }
    }

    private static bool Flag(JsonElement a, string name) => a.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
    public static string Text(JsonElement a, string name) => a.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
    public void Dispose() => _http.Dispose();
}

/// <summary>Version and build of this copy, set by the build.</summary>
internal static class About
{
    public static string Version { get; } = typeof(About).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";
    public static string Build { get; } = (System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(About).Assembly)?.InformationalVersion ?? "").Split('+') is [_, var b, ..] ? b : "dev";
    /// <summary>The installer leaves its own remover beside the program; the zip does not.</summary>
    public static bool Installed { get; } = File.Exists(Path.Combine(AppContext.BaseDirectory, "unins000.exe"));
}

/// <summary>Names this PC with a hash; nothing readable about the PC leaves it.</summary>
internal static partial class Machine
{
    private static readonly Lazy<(string, string)> Ids = new(() =>
    {
        var guid = "";
        try { using var k = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64).OpenSubKey(@"SOFTWARE\Microsoft\Cryptography"); guid = k?.GetValue("MachineGuid") as string ?? ""; }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException) { }
        var board = BoardId();
        if (guid.Length == 0 && board.Length == 0) guid = Environment.MachineName;
        return (Hash("KaraokeX|" + guid + "|" + board), Hash("KaraokeX-board|" + (board.Length > 0 ? board : guid)));
    });
    public static string Id => Ids.Value.Item1;
    public static string Fingerprint => Ids.Value.Item2;

    private static string Hash(string s) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(s)));

    [LibraryImport("kernel32.dll")] private static partial uint GetSystemFirmwareTable(uint provider, uint table, byte[]? buffer, uint size);

    /// <summary>The UUID in the SMBIOS "system" record (type 1).</summary>
    private static string BoardId()
    {
        const uint rsmb = 0x52534D42;
        var size = GetSystemFirmwareTable(rsmb, 0, null, 0);
        if (size is < 16 or > 1 << 20) return "";
        var t = new byte[size];
        if (GetSystemFirmwareTable(rsmb, 0, t, size) != size) return "";
        for (var i = 8; i + 4 <= t.Length;)
        {
            int type = t[i], length = t[i + 1];
            if (length < 4) break;
            if (type == 1 && length >= 24 && i + 24 <= t.Length)
            {
                var id = t.AsSpan(i + 8, 16);
                return id.IndexOfAnyExcept((byte)0) < 0 || id.IndexOfAnyExcept((byte)255) < 0 ? "" : Convert.ToHexString(id);
            }
            i += length;
            while (i + 1 < t.Length && (t[i] != 0 || t[i + 1] != 0)) i++;
            i += 2;
        }
        return "";
    }
}

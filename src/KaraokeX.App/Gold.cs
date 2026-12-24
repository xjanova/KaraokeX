using System.Net;
using System.Text.Json;

namespace KaraokeX.App;

/// <summary>What the site says about gold: whether there is any, how much a baht buys, and a line for the host to read.</summary>
internal sealed record GoldOffer(bool Enabled, int PerBaht, string Page, string Note)
{
    public static readonly GoldOffer None = new(false, 0, "", "");
}

/// <summary>The room of this party on the site. Kept on this PC, so that it is found again after a crash.</summary>
public sealed class GoldRoom
{
    /// <summary>The host wants gifts of gold.</summary>
    public bool On { get; set; }
    public string Room { get; set; } = "";
    public string Secret { get; set; } = "";
    public string Url { get; set; } = "";
    /// <summary>Number of the last event that was shown here.</summary>
    public long After { get; set; }

    public void Repair() { Room ??= ""; Secret ??= ""; Url ??= ""; }
}

internal sealed partial class Site
{
    /// <summary>Null when nothing has changed since <paramref name="tag"/>. Throws when the site cannot be asked.</summary>
    public async Task<(GoldOffer Offer, string Tag)?> Offer(string tag)
    {
        Kept? fresh;
        try { fresh = await Fetch("gold", tag); }
        catch (HttpRequestException e) when (e.StatusCode == HttpStatusCode.NotFound) { return (GoldOffer.None, ""); } // a site without gold
        if (fresh is null) return null;
        var a = JsonSerializer.Deserialize<JsonElement>(fresh.Body);
        if (Data(a) is not { } d) throw new InvalidDataException("no offer in the answer");
        var page = Text(d, "page");
        return (new GoldOffer(Flag(d, "enabled") && IsOurs(page), (int)Math.Clamp(Number(d, "per_baht"), 0, 100_000), page, Text(d, "note")), fresh.Tag);
    }

    /// <summary>One call about the room. The code tells why the site refused; it is empty when the site could not be asked.</summary>
    public async Task<(JsonElement? Data, string Code)> Gold(string what, object body)
    {
        var (_, answer) = await PostTo(Content("gold/" + what), body);
        if (answer is not { } a) return (null, "");
        return Data(a) is { } d ? (d, "") : (null, Text(a, "error_code") is { Length: > 0 } code ? code : "NO_ANSWER");
    }

    private static JsonElement? Data(JsonElement a) => a.ValueKind == JsonValueKind.Object && Flag(a, "success") && a.TryGetProperty("data", out var d) && d.ValueKind == JsonValueKind.Object ? d : null;
    public static long Number(JsonElement a, string name) => a.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) ? n : 0;
    /// <summary>The objects of a list; nothing when it is missing.</summary>
    public static IEnumerable<JsonElement> List(JsonElement a, string name, int most) => a.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array ? v.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Object).Take(most) : [];
}

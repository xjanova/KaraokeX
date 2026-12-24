using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace KaraokeX.App;

/// <summary>
/// What this PC's key opens, signed by the XMAN Studio site. The program only holds the public half, so it can
/// check a permit but nobody can write one. The site checks again before it hands out any song.
/// </summary>
internal sealed record Rights(string[] Features, string[] Packs, DateTimeOffset Until)
{
    /// <summary>Public half of the site's signing key (GET /api/v1/karaokex/key).</summary>
    private const string SiteKey = """
        -----BEGIN PUBLIC KEY-----
        MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEqdWApxrajftPJH437yFLFrcNf7vu
        kMMV2vT6n96nPcblvKst448fqmKqj1pUf/XbO9gJF/VLs8GAMfwIXDpGHg==
        -----END PUBLIC KEY-----
        """;

    public bool Has(string feature) => Features.Contains(feature);

    private sealed record Permit(int V, string Product, string Key, string Machine, string[]? Features, string[]? Packs, long Iat, long Exp);

    /// <summary>Null unless the permit is genuine, still runs, and belongs to this key on this PC.</summary>
    public static Rights? Read(string token, string licenseKey, string? testKey)
    {
        var pem = testKey ?? SiteKey;
        if (pem.Length == 0 || licenseKey.Length == 0 || token.Length is 0 or > 16_000 || token.Split('.') is not [var body, var signature]) return null;
        try
        {
            using var key = ECDsa.Create();
            key.ImportFromPem(pem);
            if (!key.VerifyData(Encoding.ASCII.GetBytes(body), Base64Url.DecodeFromChars(signature), HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence)) return null;
            var p = JsonSerializer.Deserialize<Permit>(Base64Url.DecodeFromChars(body), Json.Options);
            if (p is not { V: 1, Product: "karaokex" } || p.Machine != Machine.Id || p.Key != Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(licenseKey)))) return null;
            var until = DateTimeOffset.FromUnixTimeSeconds(p.Exp);
            return until <= DateTimeOffset.UtcNow ? null : new Rights(p.Features ?? [], p.Packs ?? [], until);
        }
        catch (Exception e) when (e is CryptographicException or FormatException or JsonException or ArgumentException) { Log.Write("permit: " + e.Message); return null; }
    }
}

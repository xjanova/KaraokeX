namespace KaraokeX.App;

/// <summary>Command line. Everything has a default; the switches exist for tests and special set-ups.</summary>
internal sealed record Options
{
    public string? Library { get; init; }
    public string Data { get; init; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KaraokeX");
    /// <summary>Imported songs are kept where people look for music, not among the program's own files.</summary>
    public string Songs { get; init; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyMusic), "KaraokeX");
    public string Web { get; init; } = Path.Combine(AppContext.BaseDirectory, "web");
    /// <summary>Test port on this PC only: the interface can then be opened in a normal browser. 0 = off.</summary>
    public int DevPort { get; init; }
    /// <summary>Another site for tests; only heard together with the test port.</summary>
    public string Site { get; init; } = App.Site.Home;
    /// <summary>File with the public key of that other site.</summary>
    public string? SiteKey { get; init; }
    public bool NoDevice { get; init; }
    public bool Headless { get; init; }
    public bool Silent { get; init; }
    /// <summary>For tests: a computed voice sings the tune ("exact", "good", "average").</summary>
    public string? Voice { get; init; }

    private static Options InFolder(Options o, string data) => o with { Data = data, Songs = Path.Combine(data, "songs") };

    public static Options Parse(string[] args)
    {
        var o = new Options();
        for (var i = 0; i < args.Length; i++)
        {
            string Next() => i + 1 < args.Length ? args[++i] : "";
            o = args[i] switch
            {
                "--library" => o with { Library = Next() },
                "--data" => InFolder(o, Path.GetFullPath(Next())),
                "--web" => o with { Web = Path.GetFullPath(Next()) },
                "--dev" => o with { DevPort = int.TryParse(Next(), out var p) ? p : 0 },
                "--site" => o with { Site = Next() },
                "--site-key" => o with { SiteKey = Next() },
                "--no-device" => o with { NoDevice = true },
                "--headless" => o with { Headless = true },
                "--silent" => o with { Silent = true },
                "--voice" => o with { Voice = Next() },
                _ => o,
            };
        }
        return o.DevPort > 0 ? o : o with { Site = App.Site.Home, SiteKey = null };
    }
}

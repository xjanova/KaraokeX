using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;

namespace KaraokeX.App;

/// <summary>
/// Somebody who sings, sends gifts or holds coins: a name of the singers' list, or a phone that has told its name.
/// Kept for good, so that everybody finds their level and trophies again on the next evening.
/// </summary>
public sealed class Person
{
    public const int MostSilver = 9_999_999;

    /// <summary>The id of the singer in the settings, or one of its own.</summary>
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public int Avatar { get; set; }
    /// <summary>The phones of this person, by the marks made from their secret ids.</summary>
    public List<string> Phones { get; set; } = [];
    public DateTime Since { get; set; }
    public DateTime Seen { get; set; }

    /// <summary>Silver coins are play money of this PC. They never turn into anything else.</summary>
    public int Silver { get; set; }
    /// <summary>From singing; decides the level.</summary>
    public long Xp { get; set; }
    /// <summary>From gifts that came in; decides the rank.</summary>
    public long Points { get; set; }

    /// <summary>What the missions look at, by the name of the counter.</summary>
    public Dictionary<string, long> Counts { get; set; } = [];
    public HashSet<string> Codes { get; set; } = [];
    public HashSet<string> Artists { get; set; } = [];
    /// <summary>Kinds of gifts that came in and went out, and from and to whom.</summary>
    public HashSet<string> Got { get; set; } = [];
    public HashSet<string> Gave { get; set; } = [];
    public HashSet<string> Fans { get; set; } = [];
    public HashSet<string> To { get; set; } = [];
    /// <summary>Trophies and when they were won.</summary>
    public Dictionary<string, DateTime> Won { get; set; } = [];
    /// <summary>The last evening with a song, and the last one as number one.</summary>
    public DateTime Night { get; set; }
    public DateTime Champion { get; set; }

    [JsonIgnore] public int Level => Ranks.Level(Xp);
    [JsonIgnore] public int Rank => Ranks.Rank(Points);
    /// <summary>When a phone of this person last called, in ticks of this run.</summary>
    [JsonIgnore] public long Contact { get; set; } = long.MinValue / 2;
    /// <summary>When this person last asked for coins and got an answer, in ticks of this run.</summary>
    [JsonIgnore] public long Answered { get; set; } = long.MinValue / 2;
    /// <summary>What the phone of this person has still to be told; numbered, so that nothing is told twice.</summary>
    [JsonIgnore] public List<(long No, object What)> News { get; } = [];
    /// <summary>The last gifts sent from the phone: one that is sent again because the answer got lost must not cost twice.</summary>
    [JsonIgnore] public Queue<string> Orders { get; } = new();
    /// <summary>The XMAN account that takes this person's gold, shortened by the site; empty = none.</summary>
    [JsonIgnore] public string Account { get; set; } = "";

    /// <summary>Nothing would be lost if this person were forgotten.</summary>
    [JsonIgnore] public bool Empty => Xp == 0 && Points == 0 && Won.Count == 0 && Gave.Count == 0;

    public long Count(string counter) => counter switch
    {
        "level" => Level, "rank" => Rank, "codes" => Codes.Count, "artists" => Artists.Count,
        "gotKinds" => Got.Count, "gaveKinds" => Gave.Count, "fans" => Fans.Count, "to" => To.Count,
        _ => Counts.GetValueOrDefault(counter),
    };

    public void Add(string counter, long n = 1) => Counts[counter] = Counts.GetValueOrDefault(counter) + n;
    public void Most(string counter, long n) { if (n > Counts.GetValueOrDefault(counter)) Counts[counter] = n; }
    public void Earn(long n) => Silver = (int)Math.Clamp(Silver + n, 0, MostSilver);

    public void Tell(object what)
    {
        if (Phones.Count == 0) return;
        // the numbers start at the clock, so that they go on after a restart of the program
        News.Add((Math.Max(News.Count > 0 ? News[^1].No + 1 : 0, DateTimeOffset.UtcNow.ToUnixTimeSeconds()), what));
        if (News.Count > 20) News.RemoveAt(0);
    }

    /// <summary>Hands out every trophy whose mission is done and returns the new ones.</summary>
    internal List<Trophy> Check()
    {
        var fresh = Trophies.All.Where(t => !Won.ContainsKey(t.Id) && Count(t.Counter) >= t.Goal).ToList();
        foreach (var t in fresh) Won[t.Id] = DateTime.Now;
        return fresh;
    }

    internal void Repair()
    {
        Name ??= ""; Phones?.RemoveAll(m => m is null); Phones ??= []; Counts ??= []; Codes ??= []; Artists ??= []; Got ??= []; Gave ??= []; Fans ??= []; To ??= []; Won ??= [];
        Avatar = Math.Clamp(Avatar, 0, 63);
        Silver = Math.Clamp(Silver, 0, MostSilver);
        Xp = Math.Clamp(Xp, 0, 1_000_000_000_000);
        Points = Math.Clamp(Points, 0, 1_000_000_000_000);
    }
}

/// <summary>One time the host put coins into a purse, or took some out.</summary>
public sealed class TopUp
{
    public DateTime At { get; set; }
    public string Name { get; set; } = "";
    public int Coins { get; set; }
}

/// <summary>Everybody this PC knows, and the rules for their silver coins.</summary>
public sealed class People
{
    private const int MostPeople = 2000;

    /// <summary>What was sung before there were levels has been counted.</summary>
    public bool Started { get; set; }
    public List<Person> All { get; set; } = [];
    public CoinRules Rules { get; set; } = new();
    public List<TopUp> TopUps { get; set; } = [];

    public Person? ById(string? id) => string.IsNullOrEmpty(id) ? null : All.Find(p => p.Id == id);
    public Person? ByPhone(string mark) => mark.Length == 0 ? null : All.Find(p => p.Phones.Contains(mark));

    /// <param name="keep">Who must not be forgotten when the list is full.</param>
    public Person Add(string id, int silver, Func<Person, bool> keep)
    {
        if (All.Count >= MostPeople)
        {
            // names that came by once and did nothing go first, then those who have not been here for a year
            var old = All.Where(p => !keep(p) && (p.Empty || p.Seen < DateTime.Now.AddYears(-1))).OrderByDescending(p => p.Empty).ThenBy(p => p.Seen).FirstOrDefault()
                ?? throw new UserError("รายชื่อคนในเครื่องนี้เต็มแล้ว ลบชื่อเก่าออกก่อนนะคะ");
            All.Remove(old);
        }
        var p = new Person { Id = id, Since = DateTime.Now, Seen = DateTime.Now, Silver = Math.Clamp(silver, 0, Person.MostSilver) };
        All.Add(p);
        return p;
    }

    /// <summary>Counters that keep the best one; all others are added up.</summary>
    private static readonly HashSet<string> Bests = ["mostNight", "longest", "best", "row", "rowNow", "combo", "pitch", "timing", "sustain", "vibrato", "round", "oneSong", "tonight"];

    /// <summary>One person was here under two names, for example in the singers' list and on a phone: everything goes to <paramref name="into"/>.</summary>
    public void Merge(Person from, Person into)
    {
        into.Phones = [.. into.Phones.Union(from.Phones)];
        into.Earn(from.Silver);
        into.Xp += from.Xp;
        into.Points += from.Points;
        foreach (var (k, v) in from.Counts) if (Bests.Contains(k)) into.Most(k, v); else into.Add(k, v);
        if (from.Night == into.Night && from.Night != default) into.Add("nights", -1); // both sang on the same evening
        into.Codes.UnionWith(from.Codes);
        into.Artists.UnionWith(from.Artists);
        into.Got.UnionWith(from.Got);
        into.Gave.UnionWith(from.Gave);
        into.Fans.UnionWith(from.Fans);
        into.To.UnionWith(from.To);
        foreach (var (k, v) in from.Won) into.Won[k] = into.Won.TryGetValue(k, out var had) && had < v ? had : v;
        if (from.Since < into.Since) into.Since = from.Since;
        if (from.Seen > into.Seen) into.Seen = from.Seen;
        if (from.Night > into.Night) into.Night = from.Night;
        if (from.Champion > into.Champion) into.Champion = from.Champion;
        All.Remove(from);
        foreach (var p in All) { if (p.Fans.Remove(from.Id)) p.Fans.Add(into.Id); if (p.To.Remove(from.Id)) p.To.Add(into.Id); }
        into.Fans.Remove(into.Id);
        into.To.Remove(into.Id);
        into.Check();
    }

    public void Repair()
    {
        All ??= []; Rules ??= new(); TopUps ??= [];
        Rules.Repair();
        TopUps.RemoveAll(t => t is null);
        if (TopUps.Count > 200) TopUps.RemoveRange(0, TopUps.Count - 200);
        All.RemoveAll(p => p?.Id is not { Length: > 0 });
        All = [.. All.DistinctBy(p => p.Id)];
        var marks = new HashSet<string>();
        foreach (var p in All) { p.Repair(); p.Phones.RemoveAll(m => !marks.Add(m)); }
    }
}

/// <summary>How silver coins come into the party. The host decides, and may lock it with a number.</summary>
public sealed class CoinRules
{
    /// <summary>For somebody new.</summary>
    public int Welcome { get; set; } = 1000;
    /// <summary>For every point of a song's score.</summary>
    public int PerPoint { get; set; } = 3;
    /// <summary>For everybody with a phone here, after each song.</summary>
    public int Audience { get; set; } = 100;
    /// <summary>Guests may ask for coins from their phones.</summary>
    public bool Ask { get; set; } = true;
    /// <summary>Salt and hash of the host's number; empty = no lock.</summary>
    public string Pin { get; set; } = "";

    public void Repair()
    {
        Welcome = Math.Clamp(Welcome, 0, 100_000); PerPoint = Math.Clamp(PerPoint, 0, 100); Audience = Math.Clamp(Audience, 0, 10_000);
        Pin ??= "";
    }

    private static byte[] Hash(string pin, byte[] salt) => Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(pin), salt, 100_000, HashAlgorithmName.SHA256, 24);

    public void SetPin(string pin)
    {
        if (pin.Length == 0) { Pin = ""; return; }
        var salt = RandomNumberGenerator.GetBytes(12);
        Pin = Convert.ToBase64String(salt) + "." + Convert.ToBase64String(Hash(pin, salt));
    }

    public bool IsPin(string pin)
    {
        try { return Pin.Split('.') is [var salt, var hash] && CryptographicOperations.FixedTimeEquals(Convert.FromBase64String(hash), Hash(pin, Convert.FromBase64String(salt))); }
        catch (FormatException) { return false; }
    }
}

namespace KaraokeX.App;

/// <summary>One finished song, for the ranking and the history.</summary>
public sealed class Performance
{
    public DateTime At { get; set; }
    public string Code { get; set; } = "";
    public string Title { get; set; } = "";
    public string Artist { get; set; } = "";
    public string Singer { get; set; } = "";
    /// <summary>Who that is, see <see cref="People"/>; empty when nobody was chosen.</summary>
    public string Person { get; set; } = "";
    public int Avatar { get; set; }
    public int Total { get; set; }
    public int Stars { get; set; }
    public int Combo { get; set; }
    public int Gifts { get; set; }
    public bool Exact { get; set; }
    public bool Sang { get; set; }
}

/// <summary>Somebody who sent gifts on one evening.</summary>
public sealed class Giver
{
    public DateTime At { get; set; }
    public string Person { get; set; } = "";
    public string Name { get; set; } = "";
    public int Avatar { get; set; }
    public int Points { get; set; }
}

public sealed class SongPrefs
{
    public int Key { get; set; }
    public float Tempo { get; set; } = 1;
}

/// <summary>What the family has done with the program: favourites, history, remembered keys.</summary>
public sealed class Memory
{
    public List<string> Favourites { get; set; } = [];
    public List<Performance> History { get; set; } = [];
    public Dictionary<string, SongPrefs> Songs { get; set; } = [];
    public List<QueueItem> Queue { get; set; } = [];
    /// <summary>Song files of XMAN Studio that were downloaded already.</summary>
    public List<int> Xman { get; set; } = [];
    public List<Giver> Givers { get; set; } = [];

    public void Repair()
    {
        Favourites ??= []; History ??= []; Songs ??= []; Queue ??= []; Xman ??= []; Givers ??= [];
        History.RemoveAll(p => p is null); Givers.RemoveAll(g => g is null); Queue.RemoveAll(q => q is null);
        foreach (var p in History) p.Person ??= "";
        foreach (var g in Givers) g.Person ??= "";
        foreach (var q in Queue) q.Person ??= "";
        if (Givers.Count > 1000) Givers.RemoveRange(0, Givers.Count - 1000);
        if (History.Count > 3000) History.RemoveRange(0, History.Count - 3000);
    }

    /// <summary>A karaoke night ends in the morning, so the day changes at six.</summary>
    internal static DateTime Night(DateTime t) => t.AddHours(-6).Date;

    public List<Performance> Tonight(int limit)
    {
        var today = Night(DateTime.Now);
        return [.. History.Where(p => p.Sang && Night(p.At) == today).OrderByDescending(p => p.Total).ThenByDescending(p => p.Gifts).ThenBy(p => p.At).Take(limit)];
    }

    public List<Giver> GiversTonight() { var today = Night(DateTime.Now); return [.. Givers.Where(g => Night(g.At) == today).OrderByDescending(g => g.Points)]; }

    public void Gave(string person, string name, int avatar, int points)
    {
        var g = GiversTonight().Find(x => person.Length > 0 ? x.Person == person : x.Person.Length == 0 && x.Name == name);
        if (g is null) Givers.Add(g = new Giver { Person = person });
        g.At = DateTime.Now;
        g.Name = name;
        g.Avatar = avatar;
        g.Points = (int)Math.Min(1_000_000_000L, (long)g.Points + points);
    }
}

public sealed class QueueItem
{
    public int Uid { get; set; }
    public string Code { get; set; } = "";
    public string Title { get; set; } = "";
    public string Artist { get; set; } = "";
    public string Key { get; set; } = "";
    public string Singer { get; set; } = "";
    public string Person { get; set; } = "";
    public int Avatar { get; set; }
    public bool Phone { get; set; }
    /// <summary>Number of a video on the XMAN Studio site; 0 = a song of the library.</summary>
    public int Video { get; set; }
    /// <summary>Which phone booked it; a mark made from its secret id, not the id itself.</summary>
    public string Guest { get; set; } = "";
}

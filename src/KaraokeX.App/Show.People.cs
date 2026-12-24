using KaraokeX.Core.Scoring;

namespace KaraokeX.App;

/// <summary>
/// Who sings and who sends gifts. A song brings experience for the level, gifts bring the rank, and both together
/// finish the missions behind the trophies.
/// </summary>
internal sealed partial class Show
{
    private readonly People _people;
    private bool _dirtyPeople;

    private string PeoplePath => Path.Combine(Options.Data, "people.json");
    private void TouchPeople() { _dirtyPeople = true; if (_saveAt == 0) _saveAt = Now + 1500; }

    /// <summary>Gives every name of the singers' list a person, and counts once what was sung before there were levels.</summary>
    private void StartPeople()
    {
        _people.Repair();
        // the host has forgotten the number: a file of this name in the data folder takes the lock away
        var reset = Path.Combine(Options.Data, "reset-pin.txt");
        if (File.Exists(reset))
        {
            _people.Rules.SetPin("");
            TouchPeople();
            try { File.Delete(reset); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("reset pin", e); }
        }
        foreach (var s in _set.Singers) Follow(s);
        if (_people.Started) return;
        _people.Started = true;
        // the old history only has names
        var names = _set.Singers.Where(s => s.Name.Length > 0).DistinctBy(s => s.Name).ToDictionary(s => s.Name, s => s.Id);
        foreach (var s in _memory.History)
        {
            if (s.Person.Length > 0 || _people.ById(names.GetValueOrDefault(s.Singer ?? "")) is not { } p) continue;
            s.Person = p.Id;
            if (!s.Sang) continue;
            Count(p, s, 0);
            p.Xp += Ranks.Xp(s.Total, 1, 90);
            p.Points += Math.Max(0, s.Gifts);
            p.Most("oneSong", s.Gifts);
        }
        foreach (var g in _memory.Givers) if (g.Person.Length == 0) g.Person = names.GetValueOrDefault(g.Name ?? "", "");
        foreach (var q in _memory.Queue) if (q.Person.Length == 0) q.Person = names.GetValueOrDefault(q.Singer ?? "", "");
        foreach (var p in _people.All) p.Check();
        TouchPeople();
        TouchMemory();
    }

    // ---------------------------------------------------------------- who is who

    /// <summary>The person behind a name of the singers' list.</summary>
    private Person Follow(Singer s)
    {
        var p = _people.ById(s.Id);
        if (p is null) { p = _people.Add(s.Id, _people.Rules.Welcome, Needed); TouchPeople(); }
        if (p.Name != s.Name || p.Avatar != s.Avatar) { p.Name = s.Name; p.Avatar = s.Avatar; TouchPeople(); }
        return p;
    }

    private Person Known(string id) => _people.ById(id) ?? throw new UserError("ไม่พบคนนี้แล้ว");
    private bool Listed(Person p) => _set.Singers.Exists(s => s.Id == p.Id);
    /// <summary>The phone of this person is on the guests' page, or was a moment ago.</summary>
    private static bool Here(Person p) => Now - p.Contact < 20 * 60_000;
    /// <summary>Stays even when the list of people is full: the names of the house, and whoever is here right now.</summary>
    private bool Needed(Person p) => Listed(p) || Here(p) || _now?.Person == p.Id || _queue.Exists(q => q.Person == p.Id);

    /// <summary>Whoever is on stage, if that is somebody we know.</summary>
    private Person? Star => _phase == "idle" ? null : _people.ById(_now?.Person);

    /// <summary>Everybody a gift can be meant for, the likeliest first.</summary>
    private IEnumerable<Person> Around()
    {
        var tonight = _memory.Tonight(200).Select(s => s.Person);
        return new[] { _phase == "idle" ? "" : _now?.Person ?? "" }.Concat(_queue.Select(q => q.Person)).Concat(tonight).Concat(_people.All.Where(Here).Select(p => p.Id)).Concat(_set.Singers.Select(s => s.Id))
            .Distinct().Select(id => _people.ById(id)).OfType<Person>();
    }

    private object Card(Person p) => new { id = p.Id, name = p.Name, avatar = p.Avatar, level = p.Level, rank = p.Rank, silver = p.Silver, trophies = p.Won.Count, phone = p.Phones.Count > 0, listed = Listed(p), account = p.Account };
    private List<object> Cards() => [.. _people.All.Where(p => !p.Empty || Needed(p)).OrderByDescending(p => p.Seen).Take(300).Select(Card)];
    private void SendPeople() => Send(new { type = "people", people = Cards() });
    private void SendPerson(Person p) => Send(new { type = "person", person = Card(p) });

    private void Rename(Person p, string name, int avatar)
    {
        if (p.Name == name && p.Avatar == avatar) return;
        p.Name = name;
        p.Avatar = avatar;
        TouchPeople();
        SendPerson(p);
        if (_set.Singers.Find(s => s.Id == p.Id) is { } s) { s.Name = name; s.Avatar = avatar; Singers(); }
        var waiting = _queue.FindAll(q => q.Person == p.Id);
        foreach (var q in waiting) { q.Singer = name; q.Avatar = avatar; }
        if (waiting.Count > 0) QueueChanged();
        if (_now?.Person == p.Id) { _now.Singer = name; _now.Avatar = avatar; SendState(); }
    }

    /// <summary>Two entries are the same human being, for example a name of the list and a phone.</summary>
    private void Unite(Person from, Person into)
    {
        Unlink(from); // an account must not get the gold of somebody else without being asked again
        _people.Merge(from, into);
        if (_set.Singers.RemoveAll(s => s.Id == from.Id) > 0)
        {
            // one of the two was a name of the list, so the one that stays is too
            if (!Listed(into)) _set.Singers.Add(new Singer { Id = into.Id, Name = into.Name, Avatar = into.Avatar });
            if (_set.Singer == from.Id) _set.Singer = into.Id;
        }
        foreach (var s in _memory.History) if (s.Person == from.Id) s.Person = into.Id;
        foreach (var g in _memory.Givers) if (g.Person == from.Id) { g.Person = into.Id; g.Name = into.Name; g.Avatar = into.Avatar; }
        foreach (var q in _queue) if (q.Person == from.Id) { q.Person = into.Id; q.Singer = into.Name; q.Avatar = into.Avatar; }
        if (_now?.Person == from.Id) { _now.Person = into.Id; _now.Singer = into.Name; _now.Avatar = into.Avatar; }
        _asks.RemoveAll(a => a.Who == from);
        TouchPeople();
        TouchMemory();
        Singers();
        SendPeople();
        SendCoins();
        QueueChanged();
        SendState();
    }

    private object? MergePeople(Args a)
    {
        Host();
        Person from = Known(a.Text("from", 40)), into = Known(a.Text("into", 40));
        if (from == into) throw new UserError("เลือกคนละชื่อนะคะ");
        Unite(from, into);
        return PersonInfo(into);
    }

    private object? DeletePerson(Args a)
    {
        Host();
        var p = Known(a.Text("person", 40));
        if (Star == p) throw new UserError("คนนี้กำลังร้องอยู่ รอให้เพลงจบก่อนนะคะ");
        Unlink(p);
        _people.All.Remove(p);
        _set.Singers.RemoveAll(s => s.Id == p.Id);
        if (_set.Singer == p.Id) _set.Singer = "";
        foreach (var s in _memory.History) if (s.Person == p.Id) s.Person = "";
        foreach (var g in _memory.Givers) if (g.Person == p.Id) g.Person = "";
        foreach (var q in _queue) if (q.Person == p.Id) q.Person = "";
        _asks.RemoveAll(x => x.Who == p);
        TouchPeople();
        TouchMemory();
        Singers();
        SendPeople();
        SendCoins();
        QueueChanged();
        return null;
    }

    // ---------------------------------------------------------------- what a song brings

    /// <summary>What the missions want to know about one song.</summary>
    private static void Count(Person p, Performance s, double seconds)
    {
        Attend(p, s.At);
        p.Add("songs");
        p.Add("tonight");
        p.Most("mostNight", p.Count("tonight"));
        p.Most("longest", (long)seconds / 60);
        p.Codes.Add(s.Code);
        if (s.Artist is { Length: > 0 }) p.Artists.Add(s.Artist);
        foreach (var n in (int[])[3, 4, 5]) if (s.Stars >= n) p.Add("stars" + n);
        p.Most("best", s.Total);
        if (s.Stars == 5) { p.Add("rowNow"); p.Most("row", p.Count("rowNow")); } else p.Counts["rowNow"] = 0;
        p.Most("combo", s.Combo);
        if (s.Total < 20) p.Add("fun");
        if (s.At.Hour is >= 1 and < 4) p.Add("late"); else if (s.At.Hour is >= 4 and < 6) p.Add("dawn");
    }

    private static void Attend(Person p, DateTime at)
    {
        var night = Memory.Night(at);
        if (p.Night == night) return;
        p.Night = night;
        p.Add("nights");
        p.Counts["tonight"] = 0;
    }

    /// <summary>Experience, coins and missions for whoever sang. Returns what the result page tells about it.</summary>
    private object Reward(Person p, ScoreResult r, Performance s, double seconds, int coins)
    {
        int level = p.Level, rank = p.Rank;
        var before = p.Xp;
        p.Xp += Ranks.Xp(r.Total, r.Share, seconds);
        p.Earn(coins);
        p.Seen = s.At;
        // ending a song after the best line is no mission done
        if (r.Share >= 0.7)
        {
            var own = _memory.History.Where(h => h != s && h.Sang && h.Person == p.Id && h.Code == s.Code).Select(h => h.Total).DefaultIfEmpty(int.MaxValue - 5).Max();
            if (s.Total >= own + 5) p.Add("better");
            Count(p, s, seconds);
            if (_key != 0) p.Add("keyed");
            if (r.Exact)
            {
                p.Most("pitch", r.Pitch); p.Most("timing", r.Timing); p.Most("sustain", r.Sustain); p.Most("vibrato", r.Vibrato);
                p.Most("round", Math.Min(Math.Min(r.Pitch, r.Timing), Math.Min(r.Sustain, r.Vibrato)));
            }
        }
        var won = Honour(p, level, rank, false);
        return new { person = p.Id, xp = p.Xp - before, before, now = p.Xp, was = level, level = p.Level, from = Ranks.From(p.Level), next = Ranks.From(p.Level + 1), rank = p.Rank, title = Ranks.Name(p.Rank), trophies = won };
    }

    /// <summary>The first place counts on evenings with at least three singers, once an evening.</summary>
    private void Crown(List<Performance> tonight)
    {
        if (tonight.Count == 0 || _people.ById(tonight[0].Person) is not { } p) return;
        var night = Memory.Night(DateTime.Now);
        if (p.Champion == night || tonight.Select(s => s.Person.Length > 0 ? s.Person : s.Singer).Where(x => x.Length > 0).Distinct().Count() < 3) return;
        int level = p.Level, rank = p.Rank;
        p.Champion = night;
        p.Add("champion");
        Honour(p, level, rank, true);
    }

    /// <summary>A film was watched to its end: there is no score, but it counts for the missions.</summary>
    private void FilmSung(Person p)
    {
        int level = p.Level, rank = p.Rank;
        Attend(p, DateTime.Now);
        p.Add("films");
        p.Seen = DateTime.Now;
        Honour(p, level, rank, true);
    }

    // ---------------------------------------------------------------- telling about it

    private static object TrophyCard(Trophy t) => new { id = t.Id, name = t.Name, text = t.Text, grade = t.Grade };

    /// <summary>Hands out trophies and tells the phone of this person what is new; the screens too when <paramref name="aloud"/>.</summary>
    private List<object> Honour(Person p, int level, int rank, bool aloud)
    {
        var won = p.Check();
        if (p.Level > level) p.Tell(new { kind = "level", level = p.Level });
        if (p.Rank > rank) p.Tell(new { kind = "rank", rank = p.Rank, title = Ranks.Name(p.Rank) });
        foreach (var t in won) p.Tell(new { kind = "trophy", id = t.Id, name = t.Name, text = t.Text, grade = t.Grade });
        List<object> cards = [.. won.Select(TrophyCard)];
        TouchPeople();
        SendPerson(p);
        if (aloud && (p.Level > level || p.Rank > rank || won.Count > 0))
            Send(new { type = "honour", person = p.Id, name = p.Name, avatar = p.Avatar, level = p.Level > level ? p.Level : 0, rank = p.Rank > rank ? p.Rank : 0, title = Ranks.Name(p.Rank), trophies = cards });
        return cards;
    }

    /// <summary>Everybody, the highest rank first.</summary>
    private object PeopleList() => _people.All.Where(p => !p.Empty || Needed(p)).OrderByDescending(p => p.Points).ThenByDescending(p => p.Xp).ThenBy(p => p.Name).Take(500)
        .Select(p => new { id = p.Id, name = p.Name, avatar = p.Avatar, level = p.Level, rank = p.Rank, title = Ranks.Name(p.Rank), points = p.Points, silver = p.Silver, trophies = p.Won.Count, songs = p.Count("songs"), phone = p.Phones.Count > 0, here = Here(p), listed = Listed(p) });

    private static object LevelInfo(Person p) => new { level = p.Level, xp = p.Xp, from = Ranks.From(p.Level), next = Ranks.From(p.Level + 1) };
    private static object RankInfo(Person p)
    {
        var next = p.Rank < Ranks.Tiers.Length ? Ranks.Tiers[p.Rank] : default;
        return new { rank = p.Rank, title = Ranks.Name(p.Rank), points = p.Points, from = Ranks.Tiers[p.Rank - 1].Points, next = next.Points, coming = next.Name ?? "" };
    }

    /// <summary>The missions with the progress of one person. A secret one gives nothing away until it is done.</summary>
    private static object Missions(Person p) => Trophies.Groups.Select(g => new
    {
        id = g.Id, name = g.Name,
        list = Trophies.All.Where(t => t.Group == g.Id).Select(t =>
        {
            var won = p.Won.TryGetValue(t.Id, out var at);
            var hidden = t.Secret && !won;
            return new { id = t.Id, name = hidden ? "ภารกิจลับ" : t.Name, text = hidden ? "ทำสำเร็จแล้วถึงจะรู้" : t.Text, grade = t.Grade, goal = hidden ? 0 : t.Goal, have = hidden ? 0 : Math.Min(t.Goal, p.Count(t.Counter)), won = won ? at.ToString("yyyy-MM-dd") : "" };
        }),
    });

    private object PersonInfo(Person p) => new
    {
        card = Card(p), level = LevelInfo(p), rank = RankInfo(p), since = p.Since.ToString("yyyy-MM-dd"), here = Here(p),
        songs = p.Count("songs"), nights = p.Count("nights"), best = p.Count("best"), stars = p.Count("stars5"), champion = p.Count("champion"), got = p.Count("got"), gave = p.Count("gave"), fans = p.Count("fans"),
        all = Trophies.All.Length, missions = Missions(p),
        // the same name twice is mostly the same human being, once in the list and once on a phone
        same = _people.All.Where(x => x != p && x.Name.Equals(p.Name, StringComparison.CurrentCultureIgnoreCase)).Take(4).Select(Card),
    };
}

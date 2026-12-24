namespace KaraokeX.App;

/// <summary>
/// Gifts and the silver coins that pay for them. Silver is play money of this PC: only the host fills the purses, songs
/// bring some, and gifts use it up. It never turns into gold and never leaves this PC.
/// </summary>
internal sealed partial class Show
{
    /// <summary>A guest asks the host for coins.</summary>
    private sealed record Wish(int No, Person Who, int Coins);

    private readonly List<Wish> _asks = [];
    /// <summary>New phones that got the welcome coins, by address: whoever clears the page again and again must not get rich.</summary>
    private readonly Dictionary<string, (int Count, long At)> _welcomed = [];
    private (string Code, string Person, long Until) _pair = ("", "", 0);
    private int _askNo, _pinMisses;
    private long _openUntil, _pinWait;

    // ---------------------------------------------------------------- gifts

    /// <summary>Somebody pays with silver, and the gift goes on stage.</summary>
    /// <param name="from">Null = a guest without a name; the purse of the house pays.</param>
    /// <param name="to">Null = whoever is on stage.</param>
    private void Give(string id, int count, Person? from, Person? to)
    {
        var g = Gifts.FirstOrDefault(x => x.Id == id);
        if (g.Id is null) throw new UserError("ไม่รู้จักของขวัญนี้");
        count = Math.Clamp(count, 1, 99);
        var price = g.Price * count;
        if ((from?.Silver ?? _set.Coins) < price) throw new UserError(from is null ? "เหรียญของบ้านไม่พอ กดเติมเหรียญก่อนนะคะ" : $"เหรียญของ {from.Name} ไม่พอ ร้องเพลงเพิ่มหรือให้เจ้าของเครื่องเติมให้นะคะ");
        if (from is null) { _set.Coins -= price; Touch(); } else { from.Earn(-price); TouchPeople(); }
        Deliver(g, count, price, from, from?.Name ?? "ผู้ชม", from?.Avatar ?? 0, from?.Id ?? "", to, false);
    }

    /// <summary>A paid gift: shown, heard, and counted for both sides.</summary>
    /// <param name="fan">Tells one giver from another: the person, or what the site calls a stranger.</param>
    private void Deliver((string Id, string Name, int Price, string Sound) g, int count, int points, Person? from, string name, int avatar, string fan, Person? to, bool gold)
    {
        var star = Star;
        var stage = to is null || to == star;
        to ??= star;
        if (stage && _phase is "singing" or "loading") { _gifts[g.Id] = _gifts.GetValueOrDefault(g.Id) + count; _giftPoints += points; }
        PlayClip(g.Sound, 0.9f);
        _memory.Gave(from?.Id ?? "", name, avatar, points);
        TouchMemory();
        Send(new { type = "gift", gift = g.Id, name = g.Name, count, from = name, avatar, person = from?.Id ?? "", to = to?.Id ?? "", receiver = to?.Name ?? "", stage, gold, points = _giftPoints, coins = _set.Coins, givers = Givers() });

        // a gift to oneself is only a show: nobody climbs by it
        if (from is not null && from != to)
        {
            int level = from.Level, rank = from.Rank;
            from.Add("gave", count);
            from.Add("spent", points);
            from.Gave.Add(g.Id);
            if (to is not null) from.To.Add(to.Id);
            if (g.Id == "boat") from.Add("boats", count);
            Honour(from, level, rank, true);
        }
        else if (from is not null) SendPerson(from);
        if (to is not null && from != to)
        {
            int level = to.Level, rank = to.Rank;
            to.Points += points;
            to.Add("got", count);
            to.Got.Add(g.Id);
            if (fan.Length > 0 && to.Fans.Count < 5000) to.Fans.Add(fan);
            if (stage && _phase is "singing" or "loading") to.Most("oneSong", _giftPoints);
            to.Tell(new { kind = "gift", gift = g.Id, name = g.Name, count, from = name, gold });
            Honour(to, level, rank, true);
        }
    }

    /// <summary>Who gave most this evening.</summary>
    private object Givers() => _memory.GiversTonight().Take(6).Select(g => new { person = g.Person, name = g.Name, avatar = g.Avatar, points = g.Points }).ToList();

    /// <summary>A song that was really played gives everybody with a phone a little to spend.</summary>
    private void AudienceCoins()
    {
        var some = false;
        foreach (var p in _people.All)
        {
            if (!Here(p) || p.Silver >= 5000 || _people.Rules.Audience == 0) continue;
            p.Earn(Math.Min(_people.Rules.Audience, 5000 - p.Silver));
            some = true;
        }
        if (!some) return;
        TouchPeople();
        SendPeople();
    }

    // ---------------------------------------------------------------- the host and the purses

    private bool Locked => _people.Rules.Pin.Length > 0 && Now >= _openUntil;

    /// <summary>Only the host may go on. The lock stays open a few minutes after the number was right.</summary>
    private void Host()
    {
        if (Locked) throw new UserError("ใส่รหัสเจ้าของเครื่องก่อนนะคะ");
        if (_people.Rules.Pin.Length > 0) _openUntil = Now + 300_000;
    }

    private object CoinInfo() => new
    {
        welcome = _people.Rules.Welcome, perPoint = _people.Rules.PerPoint, audience = _people.Rules.Audience, ask = _people.Rules.Ask, pin = _people.Rules.Pin.Length > 0, locked = Locked, folder = Locked ? "" : Options.Data,
        wishes = _asks.Select(w => new { no = w.No, person = w.Who.Id, name = w.Who.Name, avatar = w.Who.Avatar, coins = w.Coins }),
        log = _people.TopUps.AsEnumerable().Reverse().Take(30).Select(t => new { at = t.At.ToString("yyyy-MM-ddTHH:mm"), name = t.Name, coins = t.Coins }),
    };
    private object SendCoins() { var c = CoinInfo(); Send(new { type = "coins", coins = c }); return c; }

    private void Fill(Person p, int coins)
    {
        var before = p.Silver;
        p.Earn(coins);
        if (p.Silver == before) return;
        _people.TopUps.Add(new TopUp { At = DateTime.Now, Name = p.Name, Coins = p.Silver - before });
        p.Tell(new { kind = "coins", coins = p.Silver - before });
        TouchPeople();
        SendPerson(p);
    }

    private object? TopUp(Args a)
    {
        Host();
        var coins = Math.Clamp(a.Int("coins", 0), -1_000_000, 1_000_000);
        if (coins == 0) throw new UserError("ใส่จำนวนเหรียญก่อนนะคะ");
        if (a.Bool("everybody", false))
        {
            var here = _people.All.FindAll(Here);
            if (here.Count == 0) throw new UserError("ยังไม่มีใครเปิดหน้ามือถืออยู่ ให้แขกสแกน QR ก่อนนะคะ");
            foreach (var p in here) Fill(p, Math.Abs(coins));
        }
        else if (a.Text("person", 40) is { Length: > 0 } id) Fill(Known(id), coins);
        else
        {
            var before = _set.Coins;
            _set.Coins = Math.Clamp(_set.Coins + coins, 0, Person.MostSilver);
            if (_set.Coins != before) _people.TopUps.Add(new TopUp { At = DateTime.Now, Name = "", Coins = _set.Coins - before });
            Touch();
            TouchPeople();
            SendState();
        }
        if (_people.TopUps.Count > 200) _people.TopUps.RemoveRange(0, _people.TopUps.Count - 200);
        return SendCoins();
    }

    private object? ChangeRules(Args a)
    {
        Host();
        var r = _people.Rules;
        r.Welcome = a.Int("welcome", r.Welcome);
        r.PerPoint = a.Int("perPoint", r.PerPoint);
        r.Audience = a.Int("audience", r.Audience);
        r.Ask = a.Bool("ask", r.Ask);
        r.Repair();
        if (!r.Ask) _asks.Clear();
        TouchPeople();
        return SendCoins();
    }

    /// <summary>The host says yes (with a number of coins) or no to a guest who asked.</summary>
    private object? AnswerWish(Args a)
    {
        Host();
        var no = a.Int("wish", 0);
        if (_asks.Find(w => w.No == no) is not { } wish) return CoinInfo(); // answered on another screen
        _asks.Remove(wish);
        wish.Who.Answered = Now;
        var coins = Math.Clamp(a.Int("coins", 0), 0, 1_000_000);
        if (coins > 0) Fill(wish.Who, coins); else wish.Who.Tell(new { kind = "refused" });
        return SendCoins();
    }

    private object? ChangePin(Args a)
    {
        Host();
        var pin = a.Text("pin", 40).Trim();
        if (pin.Length is > 0 and < 4) throw new UserError("ตั้งรหัสอย่างน้อย 4 ตัวนะคะ");
        _people.Rules.SetPin(pin);
        _openUntil = pin.Length > 0 ? Now + 300_000 : 0;
        TouchPeople();
        return SendCoins();
    }

    private object? Unlock(Args a)
    {
        if (!Locked) return CoinInfo();
        if (Now < _pinWait) throw new UserError($"ใส่รหัสผิดหลายครั้ง รออีก {(_pinWait - Now) / 1000 + 1} วินาทีนะคะ");
        if (!_people.Rules.IsPin(a.Text("pin", 40).Trim()))
        {
            if (++_pinMisses % 5 == 0) _pinWait = Now + 30_000L * (_pinMisses / 5);
            throw new UserError("รหัสไม่ถูกต้อง");
        }
        _pinMisses = 0;
        _openUntil = Now + 300_000;
        return SendCoins();
    }

    private object? LockCoins() { _openUntil = 0; return SendCoins(); }

    /// <summary>A code that ties the phone which scans it to one person.</summary>
    private object? PairPhone(Args a)
    {
        Host();
        var p = Known(a.Text("person", 40));
        if (Phone.Url is not { } url) throw new UserError("เปิดหน้าสำหรับมือถือก่อนนะคะ");
        _pair = (LanServer.NewToken()[..10], p.Id, Now + 600_000);
        return new { url = $"{url}?me={_pair.Code}", seconds = 600 };
    }

    // ---------------------------------------------------------------- the phones; called from the web server's threads

    /// <summary>A phone: the mark of its secret id, the name typed there, and whether that name was just changed.</summary>
    internal sealed record Caller(string Mark, string Name, int Avatar, bool Renamed, string Address);

    /// <summary>The person of a phone. A new phone becomes somebody as soon as it has a name.</summary>
    private Person? Who(Caller c)
    {
        var p = _people.ByPhone(c.Mark);
        if (p is null)
        {
            if (c.Name.Length == 0) return null;
            var (n, at) = _welcomed.GetValueOrDefault(c.Address);
            if (n == 0 || Now - at > 12 * 3_600_000) (n, at) = (0, Now);
            p = _people.Add(Guid.NewGuid().ToString("N")[..8], n < 3 ? _people.Rules.Welcome : 0, Needed);
            if (_welcomed.Count > 1000) _welcomed.Clear();
            _welcomed[c.Address] = (n + 1, at);
            p.Name = c.Name;
            p.Avatar = c.Avatar;
            p.Phones.Add(c.Mark);
            TouchPeople();
            SendPerson(p);
        }
        else if (c.Renamed && c.Name.Length > 0) Rename(p, c.Name, c.Avatar);
        if (DateTime.Now - p.Seen > TimeSpan.FromMinutes(10)) { p.Seen = DateTime.Now; TouchPeople(); }
        p.Contact = Now;
        return p;
    }

    private Person Somebody(Caller c) => Who(c) ?? throw new UserError("ใส่ชื่อก่อนนะ");

    /// <param name="heard">Number of the last news this phone has shown.</param>
    /// <param name="to">Whom the phone wants to give something, for example after scanning the code of that person.</param>
    internal Task<object> PhoneState(Caller c, long heard, string to) => OnShow(() =>
    {
        var p = Who(c);
        var star = Star;
        var near = Around().Where(x => x != p).Take(40).ToList();
        if (_people.ById(to) is { } meant && meant != p && !near.Contains(meant)) near.Add(meant);
        return (object)new
        {
            coins = p?.Silver ?? _people.Rules.Welcome, ask = _people.Rules.Ask, asked = p is not null && _asks.Exists(w => w.Who == p),
            me = p is null ? null : new { id = p.Id, name = p.Name, avatar = p.Avatar, level = LevelInfo(p), rank = RankInfo(p), trophies = p.Won.Count, all = Trophies.All.Length },
            to = near.Select(x => new { id = x.Id, name = x.Name, avatar = x.Avatar, rank = x.Rank, stage = x == star }).ToList(),
            news = p?.News.Where(n => n.No > heard).Select(n => new { no = n.No, what = n.What }).ToList() ?? [],
            gifts = Gifts.Select(g => new { id = g.Id, name = g.Name, price = g.Price }),
            show = PhoneView(c.Mark, star), gold = GoldUrl is { } url ? new { url, account = p?.Account ?? "" } : null,
        };
    });

    private object PhoneView(string mark, Person? star) => new
    {
        now = _phase is "singing" or "loading" or "result" ? new { title = _now?.Title, artist = _now?.Artist, singer = _now?.Singer, person = star?.Id ?? "", avatar = star?.Avatar ?? _now?.Avatar ?? 0, level = star?.Level ?? 0, rank = star?.Rank ?? 0 } : null,
        songs = _set.PhoneSongs, count = _queue.Count, points = _giftPoints, theme = _set.Ui["theme"]?.ToString() ?? "neon",
        // the start of the queue, and this guest's own songs wherever they are
        queue = _queue.Select((q, i) => (q, n: i + 1, mine: q.Guest == mark)).Where(x => x.n <= 12 || x.mine)
            .Select(x => new { x.n, title = x.q.Title, singer = x.q.Singer, x.mine, uid = x.mine ? x.q.Uid : 0 }).ToList(),
    };

    /// <summary>Returns the coins that are left.</summary>
    internal Task<int> PhoneGift(Caller c, string gift, int count, string to, string order) => OnShow(() =>
    {
        var p = Somebody(c);
        // the phone asks again when the answer was lost on the way: do not send and charge twice
        if (order.Length > 0 && p.Orders.Contains(order)) return p.Silver;
        Give(gift, Math.Clamp(count, 1, 20), p, to.Length > 0 ? _people.ById(to) ?? throw new UserError("ไม่พบคนนี้แล้ว เลือกผู้รับใหม่นะ") : null);
        if (order.Length > 0) { p.Orders.Enqueue(order); if (p.Orders.Count > 8) p.Orders.Dequeue(); }
        return p.Silver;
    });

    internal Task PhoneAsk(Caller c, int coins) => OnShow(() =>
    {
        var p = Somebody(c);
        if (!_people.Rules.Ask) throw new UserError("เจ้าของเครื่องปิดการขอเหรียญจากมือถือไว้ ไปขอที่เครื่องได้เลยนะ");
        if (_asks.Exists(w => w.Who == p)) throw new UserError("ขอไว้แล้ว รอเจ้าของเครื่องกดให้นะ");
        if (Now - p.Answered < 60_000) throw new UserError("เพิ่งขอไปเมื่อกี้ รอสักนาทีแล้วค่อยขอใหม่นะ");
        if (_asks.Count >= 40) throw new UserError("มีคนขอเหรียญอยู่เยอะมาก รอสักครู่แล้วลองใหม่นะ");
        _asks.Add(new Wish(++_askNo, p, Math.Clamp(coins, 10, 10_000)));
        SendCoins();
        return true;
    });

    internal Task<object> PhoneHonours(Caller c) => OnShow(() => { var p = Somebody(c); return (object)new { won = p.Won.Count, all = Trophies.All.Length, missions = Missions(p) }; });

    /// <summary>The phone scanned the code of a person. First it only hears the name, then it says that it is right.</summary>
    internal Task<object> PhoneLink(Caller c, string code, bool sure) => OnShow(() =>
    {
        if (_pair.Code.Length == 0 || code != _pair.Code || Now > _pair.Until || _people.ById(_pair.Person) is not { } p) throw new UserError("QR นี้หมดเวลาแล้ว ให้เจ้าของเครื่องเปิดอันใหม่ให้นะ");
        var old = _people.ByPhone(c.Mark);
        // what this phone has earned until now comes along, unless it belongs to another name of the house
        var joins = old is not null && old != p && !Listed(old) && old.Phones.Count == 1 && old != Star;
        if (!sure) return (object)new { name = p.Name, avatar = p.Avatar, joins = joins ? old!.Name : "" };
        _pair = ("", "", 0);
        if (old != p)
        {
            if (joins) Unite(old!, p);
            else { old?.Phones.Remove(c.Mark); p.Phones.Add(c.Mark); TouchPeople(); }
            SendPerson(p);
            Send(new { type = "paired", person = p.Id });
        }
        return new { name = p.Name, avatar = p.Avatar };
    });
}

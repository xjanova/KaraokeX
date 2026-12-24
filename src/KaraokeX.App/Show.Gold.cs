using System.Text.Json;
using System.Text.RegularExpressions;

namespace KaraokeX.App;

/// <summary>
/// Gold is bought with real money, so this program never holds, sends or spends any. Guests log in on the site of XMAN
/// Studio and give it there. The host may open a room; the site then tells what was given, and it is shown here.
/// </summary>
internal sealed partial class Show
{
    /// <summary>A gift paid on the site that waits for its turn.</summary>
    private sealed record GoldGift(string Room, long Id, string Gift, int Count, int Coins, string Name, string Giver, string From, string To);

    private readonly GoldRoom _gold;
    private readonly Queue<GoldGift> _goldGifts = new();
    private GoldOffer _offer = GoldOffer.None;
    private string _offerTag = "", _goldProblem = "", _goldPeople = "";
    private bool _offerBusy, _goldBusy, _goldLive, _dirtyGold;
    private int _goldTurn, _goldWait;
    private long _offerAt = Now + 5_000, _offerAsked = -1_000_000, _goldAt, _goldShowAt, _goldOpened = -1_000_000, _goldSeen;

    [GeneratedRegex("^[A-Za-z0-9_-]{1,40}$")] private static partial Regex PlainId();

    private string GoldPath => Path.Combine(Options.Data, "gold.json");
    private void TouchGold() { _dirtyGold = true; if (_saveAt == 0) _saveAt = Now + 1500; }

    /// <summary>The page where gold can be given to this party; null while there is none.</summary>
    private string? GoldUrl => _gold.On && _goldLive && _offer.Enabled ? _gold.Url : null;

    private object GoldInfo() => new { offered = _offer.Enabled, on = _gold.On, url = GoldUrl ?? "", perBaht = _offer.PerBaht, note = Cut(_offer.Note, 600), problem = _gold.On ? _goldProblem : "" };
    private object SendGold() { var g = GoldInfo(); Send(new { type = "gold", gold = g }); return g; }

    /// <summary>Is there gold on the site? By itself once an hour, and when somebody opens the page about coins.</summary>
    private object AskOffer(bool wanted)
    {
        _offerAt = Now + 3_600_000;
        if (_offerBusy || Now - _offerAsked < 20_000 || !wanted && !_set.News && !_gold.On) return GoldInfo();
        _offerAsked = Now;
        _offerBusy = true;
        var tag = _offerTag;
        Task.Run(async () =>
        {
            (GoldOffer, string)? fresh = null;
            var failed = false;
            try { fresh = await _site.Offer(tag); } catch (Exception e) { failed = true; Log.Write("gold: " + e.Message); }
            Post(() =>
            {
                _offerBusy = false;
                if (failed) _offerAt = Now + 300_000;
                if (fresh is not { } f) return;
                (_offer, _offerTag) = f;
                if (_gold.On) _goldAt = Now;
                SendGold();
            });
        });
        return GoldInfo();
    }

    private object? SwitchGold(Args a)
    {
        Host();
        var on = a.Bool("on", !_gold.On);
        if (on == _gold.On) return GoldInfo();
        if (on && !_offer.Enabled) throw new UserError("ตอนนี้ XMAN Studio ยังไม่ได้เปิดเหรียญทองค่ะ");
        if (on && _license.Key.Length == 0) throw NeedKey("เหรียญทองใช้ได้เมื่อมีไลเซนส์");
        if (!on) CloseRoom();
        _gold.On = on;
        _goldTurn++;
        _goldAt = on ? Now : 0;
        TouchGold();
        return SendGold();
    }

    /// <summary>Nobody may pay for a party that is over.</summary>
    private Task CloseRoom()
    {
        var body = new { room = _gold.Room, secret = _gold.Secret };
        ForgetGoldRoom();
        return body.room.Length > 0 ? Task.Run(() => _site.Gold("close", body)) : Task.CompletedTask;
    }

    private void ForgetGoldRoom()
    {
        (_gold.Room, _gold.Secret, _gold.Url, _gold.After, _goldSeen, _goldPeople, _goldLive, _goldProblem) = ("", "", "", 0, 0, "", false, "");
        TouchGold();
    }

    // ---------------------------------------------------------------- the room

    /// <summary>Opens the room, or asks what has been given and tells who is here and who sings.</summary>
    private void CallRoom()
    {
        _goldAt = 0;
        if (!_gold.On || !_offer.Enabled) return;
        if (_goldBusy || _goldGifts.Count > 100) { _goldAt = Now + 1_000; return; }
        if (_license.Key.Length == 0) { NoGold("INVALID_LICENSE"); return; }
        var (turn, room, people) = (_goldTurn, _gold.Room, _goldPeople);
        var body = new Dictionary<string, object?>();
        if (room.Length == 0)
        {
            _goldOpened = Now;
            (body["machine_id"], body["license_key"], body["name"]) = (Machine.Id, _license.Key, "");
        }
        else
        {
            (body["room"], body["secret"], body["after"]) = (room, _gold.Secret, _goldSeen);
            body["singing"] = Star is { Name.Length: > 0 } s && PlainId().IsMatch(s.Id) ? new { person = s.Id, name = Cut(s.Name, 24), song = Cut(_now?.Title, 120) } : null;
            var here = Around().Where(p => p.Name.Length > 0 && PlainId().IsMatch(p.Id)).Take(60).Select(p => new { person = p.Id, name = Cut(p.Name, 24) }).ToList();
            people = Json.Text(here);
            if (people != _goldPeople) body["people"] = here;
        }
        _goldBusy = true;
        Task.Run(async () =>
        {
            var (data, code) = await _site.Gold(room.Length == 0 ? "open" : "state", body);
            Post(() =>
            {
                _goldBusy = false;
                if (turn != _goldTurn)
                {
                    // switched off while the room was being opened
                    if (room.Length == 0 && data is { } late) _ = Task.Run(() => _site.Gold("close", new { room = Site.Text(late, "room"), secret = Site.Text(late, "secret") }));
                }
                else if (data is not { } d) NoGold(code);
                else if (room.Length == 0) RoomOpened(d);
                else { _goldPeople = people; RoomSaid(room, d); }
            });
        });
    }

    private void RoomOpened(JsonElement d)
    {
        var (room, secret, url) = (Site.Text(d, "room"), Site.Text(d, "secret"), Site.Text(d, "url"));
        if (!PlainId().IsMatch(room) || secret.Length is 0 or > 200 || !_site.IsOurs(url)) { NoGold("NO_ANSWER"); return; }
        ForgetGoldRoom();
        (_gold.Room, _gold.Secret, _gold.Url) = (room, secret, url);
        _goldAt = Now;
    }

    private void RoomSaid(string room, JsonElement d)
    {
        _goldWait = 0;
        var some = 0;
        foreach (var e in Site.List(d, "events", 200))
        {
            var id = Site.Number(e, "id");
            if (id <= _goldSeen) continue;
            _goldSeen = id;
            some++;
            if (Site.Text(e, "type") == "linked") Send(new { type = "linked", person = Site.Text(e, "person"), account = LanServer.Clean(Site.Text(e, "account")) });
            if (Site.Text(e, "type") != "gift") continue; // a newer site may tell more than this version knows
            _goldGifts.Enqueue(new GoldGift(room, id, Site.Text(e, "gift"), (int)Math.Clamp(Site.Number(e, "count"), 1, 99), (int)Math.Clamp(Site.Number(e, "coins"), 1, 10_000_000),
                LanServer.Clean(Site.Text(e, "from")), Site.Text(e, "from_ref"), Site.Text(e, "from_person"), Site.Text(e, "to")));
        }
        if (_goldGifts.Count == 0 && _gold.After != _goldSeen) { _gold.After = _goldSeen; TouchGold(); }

        var accounts = Site.List(d, "linked", 500).Where(x => Site.Text(x, "person").Length > 0).DistinctBy(x => Site.Text(x, "person")).ToDictionary(x => Site.Text(x, "person"), x => LanServer.Clean(Site.Text(x, "account")));
        foreach (var p in _people.All)
        {
            var account = accounts.GetValueOrDefault(p.Id, "");
            if (p.Account == account) continue;
            p.Account = account;
            SendPerson(p);
        }
        if (!_goldLive || _goldProblem.Length > 0) { _goldLive = true; _goldProblem = ""; SendGold(); }
        _goldAt = Now + (some >= 50 ? 300 : Math.Clamp(Site.Number(d, "interval"), 2_000, 30_000));
    }

    /// <summary>The site did not do what was asked: try again later, or say what the host can do.</summary>
    private void NoGold(string code)
    {
        _goldWait = Math.Clamp(_goldWait * 2, 4_000, 120_000);
        var problem = _goldWait < 8_000 ? _goldProblem : "ติดต่อเว็บ XMAN Studio ไม่ได้ กำลังลองใหม่ให้เอง ของขวัญที่ส่งไว้จะขึ้นจอเมื่อต่อได้"; // once is no problem yet
        if (code.Length > 0) Log.Write("gold: " + code);
        switch (code)
        {
            // one room for one PC: when a second copy of this program has taken it over, do not fight for it
            case "ROOM_GONE" or "BAD_SECRET": ForgetGoldRoom(); _goldWait = Now - _goldOpened < 60_000 ? 60_000 : 0; problem = ""; break;
            case "GOLD_OFF": ForgetGoldRoom(); (_offer, _offerTag) = (GoldOffer.None, ""); break;
            case "INVALID_LICENSE" or "LICENSE_REVOKED" or "OTHER_DEVICE": ForgetGoldRoom(); _goldWait = 3_600_000; problem = "ไลเซนส์ของเครื่องนี้ใช้ไม่ได้แล้ว รับไลเซนส์ฟรีใหม่ที่หน้า “เกี่ยวกับ” แล้วปิดเปิดเหรียญทองอีกครั้ง"; break;
        }
        _goldAt = Now + _goldWait;
        if (_goldLive && _goldProblem == problem) return;
        _goldProblem = problem;
        SendGold();
    }

    /// <summary>One gift after the other, so that a whole row of them does not become one big noise.</summary>
    private void ShowGold()
    {
        _goldShowAt = Now + 400;
        var e = _goldGifts.Dequeue();
        var g = Gifts.FirstOrDefault(x => x.Id == e.Gift);
        if (g.Id is null) g = Gifts.LastOrDefault(x => x.Price <= e.Coins / e.Count); // the site has a new kind: show one of about the same value
        if (g.Id is null) g = Gifts[0];
        var from = _people.ById(e.From);
        Deliver(g, e.Count, e.Coins, from, from?.Name ?? (e.Name.Length > 0 ? e.Name : "ผู้ชม"), from?.Avatar ?? 0, from?.Id ?? (PlainId().IsMatch(e.Giver) ? "g:" + e.Giver : ""), _people.ById(e.To), true);
        if (e.Room != _gold.Room) return;
        _gold.After = _goldGifts.Count > 0 ? e.Id : _goldSeen;
        TouchGold();
    }

    // ---------------------------------------------------------------- whose account gets the gold

    /// <summary>A code for the person's own phone. Whoever confirms it with an XMAN account gets the gold that is given to this person.</summary>
    private object? LinkGold(Args a)
    {
        Host();
        var p = Known(a.Text("person", 40));
        if (GoldUrl is null || !PlainId().IsMatch(p.Id)) throw new UserError("เปิดรับเหรียญทองก่อนนะคะ");
        var body = new { room = _gold.Room, secret = _gold.Secret, person = p.Id, name = Cut(p.Name, 24) };
        return Task.Run<object?>(async () =>
        {
            var (data, code) = await _site.Gold("link", body);
            if (data is not { } d || !_site.IsOurs(Site.Text(d, "url"))) throw new UserError(code.Length > 0 ? "ตอนนี้ผูกบัญชีไม่ได้ ปิดเปิดเหรียญทองแล้วลองใหม่นะคะ" : "ติดต่อเว็บ XMAN Studio ไม่ได้ รอสักครู่แล้วลองใหม่นะคะ");
            return new { url = Site.Text(d, "url"), seconds = Math.Clamp(Site.Number(d, "expires_in"), 60, 3600) };
        });
    }

    private object? UnlinkGold(Args a)
    {
        Host();
        Unlink(Known(a.Text("person", 40)));
        return null;
    }

    /// <summary>The account no longer gets what is given to this person.</summary>
    private void Unlink(Person p)
    {
        if (p.Account.Length == 0 || _gold.Room.Length == 0) return;
        p.Account = "";
        SendPerson(p);
        var body = new { room = _gold.Room, secret = _gold.Secret, person = p.Id };
        Task.Run(() => _site.Gold("unlink", body));
    }
}

using System.Drawing;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace KaraokeX.App;

/// <summary>Which monitor shows what.</summary>
internal sealed partial class Show
{
    /// <summary>The test port has no windows; these stand in for real monitors.</summary>
    private static readonly MonitorInfo[] TestScreens =
        [new("m1", "จอควบคุม", new Rectangle(0, 0, 1920, 1080), true), new("m2", "ทีวีหน้าเวที", new Rectangle(1920, 0, 1920, 1080), false), new("m3", "ป้ายแนวตั้ง", new Rectangle(3840, 0, 1080, 1920), false)];

    private List<MonitorInfo>? _monitors;
    private List<MonitorInfo> AllScreens() => _monitors ??= Shell?.Screens() ?? (Options.DevPort > 0 ? [.. TestScreens] : []);
    private string OwnScreen() => Shell?.OwnScreen() ?? "m1";

    private ScreenSetup Setup(string id)
    {
        if (_set.Screens.Find(s => s.Id == id) is { } known) return known;
        // television sets come and go; forget the oldest that is not in use
        if (_set.Screens.Count >= 40 && _set.Screens.FindIndex(s => !s.On && s.Id is not ("main" or AirScreen)) is >= 0 and var i) _set.Screens.RemoveAt(i);
        var fresh = new ScreenSetup { Id = id };
        _set.Screens.Add(fresh);
        return fresh;
    }

    private object ScreenList()
    {
        var own = OwnScreen();
        var list = new List<object> { new { id = "main", name = "หน้าต่างนี้", number = 0, width = 0, height = 0, primary = false, own = false, on = true, ui = _set.Screens.Find(s => s.Id == "main")?.Ui ?? [] } };
        var n = 0;
        foreach (var m in AllScreens())
        {
            var s = _set.Screens.Find(x => x.Id == m.Id);
            list.Add(new { id = m.Id, name = m.Name, number = ++n, width = m.Bounds.Width, height = m.Bounds.Height, primary = m.Primary, own = m.Id == own, on = s?.On ?? false, ui = s?.Ui ?? [] });
        }
        var air = AirSize();
        list.Add(new { id = AirScreen, name = "ภาพที่ถ่ายทอดสด", number = 0, width = air.Width, height = air.Height, primary = false, own = false, air = true, on = _air is not null, ui = _set.Screens.Find(s => s.Id == AirScreen)?.Ui ?? [] });
        return list;
    }

    private void SendScreens() => Send(new { type = "screens", screens = ScreenList() });

    /// <summary>Windows says that monitors came, went or turned; also asked for once when the main window is there.</summary>
    public void MonitorsChanged() => Post(() =>
    {
        _monitors = null;
        var own = OwnScreen();
        foreach (var m in AllScreens())
            if (m.Id != own && _set.Screens.Exists(s => s.Id == m.Id && s.On)) Shell?.OpenStage(m.Id);
        SendScreens();
    });

    private void SwitchScreen(string id, bool on)
    {
        _monitors = null;
        if (AllScreens().Find(m => m.Id == id) is not { } monitor) throw new UserError("ไม่พบจอนี้แล้ว ตรวจว่าสายยังต่ออยู่");
        if (on && id == OwnScreen()) throw new UserError("จอนี้มีหน้าต่างควบคุมอยู่ ลากหน้าต่างโปรแกรมไปจออื่นก่อน แล้วค่อยเปิดจอนี้");
        var s = Setup(id);
        s.Name = monitor.Name;
        s.On = on;
        if (on) Shell?.OpenStage(id); else Shell?.CloseStage(id);
        Touch();
        SendScreens();
    }

    private void ChangeScreen(Args a)
    {
        var id = a.Text("screen", 40);
        if (id is not ("main" or AirScreen) && !AllScreens().Exists(m => m.Id == id)) throw new UserError("ไม่พบจอนี้แล้ว ตรวจว่าสายยังต่ออยู่");
        var s = Setup(id);
        if (a.Bool("reset", false)) s.Ui = [];
        Merge(s.Ui, a);
        // the same picture on every other screen for the audience
        if (a.Bool("all", false)) foreach (var m in AllScreens()) if (m.Id != id && m.Id != OwnScreen()) Setup(m.Id).Ui = (JsonObject)s.Ui.DeepClone();
        Touch();
        SendScreens();
    }

    /// <summary>Takes over the settings in "set"; an empty value removes one.</summary>
    private static void Merge(JsonObject into, Args a)
    {
        if (!a.Element.TryGetProperty("set", out var v) || v.ValueKind != JsonValueKind.Object || v.GetRawText().Length > 8000) return;
        foreach (var p in v.EnumerateObject())
            if (p.Value.ValueKind == JsonValueKind.Null) into.Remove(p.Name);
            else if (into.Count < 240 || into.ContainsKey(p.Name)) into[p.Name] = JsonNode.Parse(p.Value.GetRawText());
    }
}

using KaraokeX.App.Audio;
using KaraokeX.Core.Dsp;

namespace KaraokeX.App;

/// <summary>Which microphone is in use, whether it sends anything, and helping the user to find the right one.</summary>
internal sealed partial class Show
{
    private string _micName = "", _micFault = "";
    private MicFinder? _finder;
    private IClient? _finderClient;
    private long _finderAt, _finderEnds;

    private void MicChanged(string state)
    {
        _micState = state;
        var d = state is "on" or "silent" ? _devices.Find(Engine.Mic.DeviceId) : null;
        _micName = d?.Name ?? "";
        _micFault = d is { Muted: true } ? "muted" : d is { Volume: < 0.02f } ? "volume" : "";
        if (d is not null) Log.Write($"mic {state}: {d.Name}{(_micFault.Length > 0 ? ", Windows: " + _micFault : "")}");
        SendState();
    }

    /// <summary>Starts to listen to all inputs for this screen, or stops. The levels follow as messages.</summary>
    private object? FindMic(IClient client, Args a)
    {
        StopFinder();
        if (!a.Bool("on", true)) return null;
        var all = _devices.List(false).Where(d => !d.Loop).ToList();
        _finder = new MicFinder(all.Select(d => d.Id));
        _finderClient = client;
        _finderAt = Now + 100;
        _finderEnds = Now + 180_000;
        var used = _set.MicOn ? Engine.Mic.DeviceId : "";
        return all.Select(d => new { id = d.Id, name = d.Name, standard = d.Default, used = d.Id == used, muted = d.Muted, zero = d.Volume < 0.02f });
    }

    private void StopFinder()
    {
        _finder?.Dispose();
        _finder = null;
        _finderClient = null;
    }

    private void SendInputs()
    {
        if (_finder is null || _finderClient is null) return;
        if (Now > _finderEnds) { _finderClient.Send(Json.Text(new { type = "inputs", over = true })); StopFinder(); return; }
        _finderClient.Send(Json.Text(new { type = "inputs", list = _finder.Levels().Select(x => new { id = x.Id, db = x.Db, state = x.State }) }));
    }

    private object? UseMic(string id)
    {
        if (_devices.Find(id) is null) throw new UserError("ไม่พบไมค์ตัวนี้แล้ว ตรวจสายแล้วลองใหม่นะคะ");
        // the room was measured with another microphone
        if (id != Engine.Mic.DeviceId) ForgetRoom();
        _set.MicDevice = id;
        _set.MicOn = true;
        ApplySettings(); Touch(); SendState();
        return OptionInfo();
    }

    private void ForgetRoom()
    {
        _set.MicFloor = new Settings().MicFloor;
        _set.Mic = _set.Mic with { GateDb = new MicSettings().GateDb };
    }

    /// <summary>The input is muted or at zero in Windows: the user asked to open it.</summary>
    private object? OpenMic(string id)
    {
        if (!_devices.TurnUp(id)) throw new UserError("เปิดเสียงไมค์ตัวนี้ไม่สำเร็จ ลองเปิดที่การตั้งค่าเสียงของ Windows นะคะ");
        if (id == Engine.Mic.DeviceId) MicChanged(_micState);
        return null;
    }
}

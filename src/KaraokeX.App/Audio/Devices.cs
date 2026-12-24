using System.Collections.Concurrent;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace KaraokeX.App.Audio;

/// <param name="Volume">Inputs only: the level set in Windows, 0..1.</param>
/// <param name="Loop">An "input" that only carries what the speakers play.</param>
public sealed record DeviceInfo(string Id, string Name, bool Default, bool Muted = false, float Volume = 1, bool Loop = false);

/// <summary>Lists speakers and microphones, and reports when something is plugged in or out.</summary>
public sealed class Devices : IMMNotificationClient, IDisposable
{
    private readonly MMDeviceEnumerator _all = new();
    /// <summary>True = a speaker changed, false = a microphone.</summary>
    public event Action<bool>? DefaultChanged;
    public event Action? ListChanged;

    /// <summary>Windows needs about 0.1 s for each name, too long for the thread that runs the show.</summary>
    private readonly ConcurrentDictionary<string, string> _names = new();

    public Devices()
    {
        _all.RegisterEndpointNotificationCallback(this);
        Task.Run(() =>
        {
            try { using var all = new MMDeviceEnumerator(); foreach (var d in all.EnumerateAudioEndPoints(DataFlow.All, DeviceState.Active)) using (d) NameOf(d); }
            catch (Exception e) when (e is System.Runtime.InteropServices.COMException) { }
        });
    }

    private string NameOf(MMDevice d)
    {
        if (_names.TryGetValue(d.ID, out var known)) return known;
        try { return _names[d.ID] = d.FriendlyName; }
        catch (System.Runtime.InteropServices.COMException) { return d.DataFlow == DataFlow.Render ? "ลำโพง" : "ไมค์"; }
    }

    public List<DeviceInfo> List(bool render)
    {
        var flow = render ? DataFlow.Render : DataFlow.Capture;
        var standard = "";
        try
        {
            if (_all.HasDefaultAudioEndpoint(flow, render ? Role.Multimedia : Role.Console))
                using (var d = _all.GetDefaultAudioEndpoint(flow, render ? Role.Multimedia : Role.Console)) standard = d.ID;
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException) { }

        var list = new List<DeviceInfo>();
        foreach (var d in _all.EnumerateAudioEndPoints(flow, DeviceState.Active))
            using (d)
            {
                if (render) list.Add(new DeviceInfo(d.ID, NameOf(d), d.ID == standard));
                else list.Add(Input(d, standard));
            }
        return list;
    }

    private static readonly string[] Loops = ["What U Hear", "Stereo Mix", "Wave Out Mix", "What you hear", "สเตอริโอมิกซ์"];

    /// <summary>A microphone by its Windows id; null when it is not there.</summary>
    public DeviceInfo? Find(string id)
    {
        if (id.Length == 0) return null;
        foreach (var d in _all.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active))
            using (d) if (d.ID == id) return Input(d, "");
        return null;
    }

    private DeviceInfo Input(MMDevice d, string standard)
    {
        var name = NameOf(d);
        var (muted, volume) = (false, 1f);
        try { var v = d.AudioEndpointVolume; (muted, volume) = (v.Mute, v.MasterVolumeLevelScalar); }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or InvalidCastException or NotImplementedException) { }
        return new DeviceInfo(d.ID, name, d.ID == standard, muted, volume, Loops.Any(x => name.Contains(x, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>Takes an input off mute and gives it a usable level in Windows.</summary>
    public bool TurnUp(string id)
    {
        foreach (var d in _all.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active))
            using (d)
            {
                if (d.ID != id) continue;
                try
                {
                    var v = d.AudioEndpointVolume;
                    v.Mute = false;
                    if (v.MasterVolumeLevelScalar < 0.1f) v.MasterVolumeLevelScalar = 0.8f;
                    return true;
                }
                catch (Exception e) when (e is System.Runtime.InteropServices.COMException or InvalidCastException or NotImplementedException or UnauthorizedAccessException) { Log.Error("turn up", e); return false; }
            }
        return false;
    }

    void IMMNotificationClient.OnDeviceStateChanged(string id, DeviceState state) => ListChanged?.Invoke();
    void IMMNotificationClient.OnDeviceAdded(string id) => ListChanged?.Invoke();
    void IMMNotificationClient.OnDeviceRemoved(string id) => ListChanged?.Invoke();
    void IMMNotificationClient.OnPropertyValueChanged(string id, PropertyKey key) { if (key.formatId == NameKeys) _names.TryRemove(id, out _); }
    private static readonly Guid NameKeys = new("a45c254e-df1c-4efd-8020-67d146a850e0");
    void IMMNotificationClient.OnDefaultDeviceChanged(DataFlow flow, Role role, string id)
    {
        if (flow == DataFlow.Render && role == Role.Multimedia) DefaultChanged?.Invoke(true);
        if (flow == DataFlow.Capture && role == Role.Console) DefaultChanged?.Invoke(false);
    }

    public void Dispose()
    {
        _all.UnregisterEndpointNotificationCallback(this);
        _all.Dispose();
    }
}

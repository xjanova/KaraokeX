using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace KaraokeX.App.Audio;

public sealed record DeviceInfo(string Id, string Name, bool Default);

/// <summary>Lists speakers and microphones, and reports when something is plugged in or out.</summary>
public sealed class Devices : IMMNotificationClient, IDisposable
{
    private readonly MMDeviceEnumerator _all = new();
    /// <summary>True = a speaker changed, false = a microphone.</summary>
    public event Action<bool>? DefaultChanged;
    public event Action? ListChanged;

    public Devices() => _all.RegisterEndpointNotificationCallback(this);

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
                string name;
                try { name = d.FriendlyName; }
                catch (System.Runtime.InteropServices.COMException) { name = render ? "ลำโพง" : "ไมค์"; }
                list.Add(new DeviceInfo(d.ID, name, d.ID == standard));
            }
        return list;
    }

    void IMMNotificationClient.OnDeviceStateChanged(string id, DeviceState state) => ListChanged?.Invoke();
    void IMMNotificationClient.OnDeviceAdded(string id) => ListChanged?.Invoke();
    void IMMNotificationClient.OnDeviceRemoved(string id) => ListChanged?.Invoke();
    void IMMNotificationClient.OnPropertyValueChanged(string id, PropertyKey key) { }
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

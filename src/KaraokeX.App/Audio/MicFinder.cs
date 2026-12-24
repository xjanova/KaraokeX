using System.Runtime.InteropServices;

namespace KaraokeX.App.Audio;

/// <summary>Listens to every input of the PC at once, only for how loud it is, so that the user can see which one carries the voice.</summary>
internal sealed class MicFinder : IDisposable
{
    private sealed class Ear(string id)
    {
        public readonly string Id = id;
        public volatile float Peak;
        public volatile string State = "opening";
    }

    private readonly Ear[] _ears;
    private volatile bool _stop;

    public MicFinder(IEnumerable<string> ids)
    {
        _ears = [.. ids.Take(16).Select(id => new Ear(id))];
        foreach (var e in _ears)
        {
            var t = new Thread(() => Listen(e)) { IsBackground = true, Name = "find mic" };
            t.SetApartmentState(ApartmentState.MTA);
            t.Start();
        }
    }

    /// <summary>The loudest moment of each input since the last call, in dB; -100 = nothing.</summary>
    public IEnumerable<(string Id, int Db, string State)> Levels()
    {
        foreach (var e in _ears)
        {
            var p = e.Peak;
            e.Peak = 0;
            yield return (e.Id, p <= 1e-5f ? -100 : (int)Math.Round(20 * Math.Log10(p)), e.State);
        }
    }

    private unsafe void Listen(Ear e)
    {
        try
        {
            using var s = WasapiStream.Open(e.Id, false, 480, false);
            WasapiStream.Check("Start", s.Client.Start());
            e.State = "on";
            while (!_stop)
            {
                s.Ready.WaitOne(200);
                while (!_stop)
                {
                    WasapiStream.Check("GetNextPacketSize", s.Capture!.GetNextPacketSize(out var next));
                    if (next == 0) break;
                    WasapiStream.Check("GetBuffer", s.Capture.GetBuffer(out var data, out var frames, out var flags, out _, out _));
                    var x = (float*)data;
                    var peak = e.Peak;
                    if ((flags & 2) == 0)
                        for (var i = 0; i < frames * s.Channels; i++) { var a = MathF.Abs(x[i]); if (a > peak && float.IsFinite(a)) peak = a; }
                    e.Peak = peak;
                    s.Capture.ReleaseBuffer(frames);
                }
            }
        }
        catch (Exception x) when (x is AudioDeviceException or COMException or InvalidCastException)
        {
            e.Peak = 0;
            e.State = MicInput.Fault(x);
        }
    }

    public void Dispose() => _stop = true;
}

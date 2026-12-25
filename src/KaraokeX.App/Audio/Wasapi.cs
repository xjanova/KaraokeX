using System.Runtime.InteropServices;

namespace KaraokeX.App.Audio;

/// <summary>A sound device refused a call. <see cref="Exception.HResult"/> keeps the Windows code.</summary>
internal sealed class AudioDeviceException : Exception
{
    public AudioDeviceException(string what, int hr) : base($"{what} failed (0x{hr:X8})") => HResult = hr;
}

[StructLayout(LayoutKind.Sequential, Pack = 1)]
internal struct WaveFormat
{
    public ushort Tag, Channels;
    public uint Rate, BytesPerSecond;
    public ushort BlockAlign, Bits, ExtraSize, ValidBits;
    public uint ChannelMask;
    public Guid SubFormat;

    private static readonly Guid FloatType = new("00000003-0000-0010-8000-00aa00389b71");

    public static WaveFormat Float(int rate, int channels) => new()
    {
        Tag = 0xFFFE, Channels = (ushort)channels, Rate = (uint)rate, BytesPerSecond = (uint)(rate * channels * 4),
        BlockAlign = (ushort)(channels * 4), Bits = 32, ExtraSize = 22, ValidBits = 32, ChannelMask = channels == 1 ? 4u : 3u, SubFormat = FloatType,
    };

    public readonly bool IsFloat => Bits == 32 && (Tag == 3 || Tag == 0xFFFE && SubFormat == FloatType);
}

[ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IDeviceEnumerator
{
    [PreserveSig] int EnumAudioEndpoints(int flow, int mask, out nint devices);
    [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IDevice device);
    [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IDevice device);
}

[ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IDevice
{
    [PreserveSig] int Activate(in Guid iid, int context, nint parameters, [MarshalAs(UnmanagedType.IUnknown)] out object result);
    [PreserveSig] int OpenPropertyStore(int access, out nint store);
    [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    [PreserveSig] int GetState(out int state);
}

[StructLayout(LayoutKind.Sequential)]
internal struct ClientProperties { public int Size, Offload, Category, Options; }

/// <summary>IAudioClient with the additions of IAudioClient2 and 3, in vtable order.</summary>
[ComImport, Guid("7ED4EE07-8E67-4CD4-8C1A-2B7A5987AD42"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioClient3
{
    [PreserveSig] int Initialize(int shareMode, uint flags, long duration, long period, nint format, nint session);
    [PreserveSig] int GetBufferSize(out uint frames);
    [PreserveSig] int GetStreamLatency(out long latency);
    [PreserveSig] int GetCurrentPadding(out uint frames);
    [PreserveSig] int IsFormatSupported(int shareMode, nint format, nint closest);
    [PreserveSig] int GetMixFormat(out nint format);
    [PreserveSig] int GetDevicePeriod(out long normal, out long shortest);
    [PreserveSig] int Start();
    [PreserveSig] int Stop();
    [PreserveSig] int Reset();
    [PreserveSig] int SetEventHandle(nint handle);
    [PreserveSig] int GetService(in Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    [PreserveSig] int IsOffloadCapable(int category, out int capable);
    [PreserveSig] int SetClientProperties(in ClientProperties properties);
    [PreserveSig] int GetBufferSizeLimits(nint format, int eventDriven, out long shortest, out long longest);
    [PreserveSig] int GetSharedModeEnginePeriod(nint format, out uint normal, out uint step, out uint shortest, out uint longest);
    [PreserveSig] int GetCurrentSharedModeEnginePeriod(out nint format, out uint period);
    [PreserveSig] int InitializeSharedAudioStream(uint flags, uint period, nint format, nint session);
}

[ComImport, Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IRenderClient
{
    [PreserveSig] int GetBuffer(uint frames, out nint data);
    [PreserveSig] int ReleaseBuffer(uint frames, uint flags);
}

[ComImport, Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface ICaptureClient
{
    [PreserveSig] int GetBuffer(out nint data, out uint frames, out uint flags, out ulong devicePosition, out ulong qpc);
    [PreserveSig] int ReleaseBuffer(uint frames);
    [PreserveSig] int GetNextPacketSize(out uint frames);
}

[ComImport, Guid("CD63314F-3FBA-4A1B-812C-EF96358728E7"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioClock
{
    [PreserveSig] int GetFrequency(out ulong frequency);
    [PreserveSig] int GetPosition(out ulong position, out ulong qpc);
    [PreserveSig] int GetCharacteristics(out uint flags);
}

/// <summary>One open shared-mode stream. The engine always works at 48 kHz stereo float; Windows converts when the device differs.</summary>
internal sealed class WasapiStream : IDisposable
{
    private const uint EventCallback = 0x00040000, AutoConvert = 0x80000000, GoodConverter = 0x08000000;
    private static readonly Guid ClientId = new("7ED4EE07-8E67-4CD4-8C1A-2B7A5987AD42");

    public IAudioClient3 Client { get; }
    public IRenderClient? Render { get; }
    public ICaptureClient? Capture { get; }
    public IAudioClock? Clock { get; }
    public ulong ClockFrequency { get; } = 1;
    public AutoResetEvent Ready { get; } = new(false);
    public int Channels { get; }
    public int BufferFrames { get; }
    public int PeriodFrames { get; }
    public string DeviceId { get; }
    /// <summary>Capture only: the effects of the driver are skipped.</summary>
    public bool Raw { get; private init; }
    /// <summary>Opened with the short period of the driver, without conversion.</summary>
    public bool Fast { get; private init; }
    private readonly List<object> _com = [];

    [DllImport("ole32.dll")] private static extern int CoCreateInstance(in Guid type, nint outer, uint context, in Guid iid, out nint result);

    /// <summary>
    /// Windows hands out one shared enumerator per process, which NAudio has already wrapped in its own class.
    /// A wrapper of our own keeps the two from getting in each other's way.
    /// </summary>
    private static IDeviceEnumerator NewEnumerator()
    {
        Check("CoCreateInstance", CoCreateInstance(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E"), 0, 1, new Guid("00000000-0000-0000-C000-000000000046"), out var p));
        try { return (IDeviceEnumerator)Marshal.GetUniqueObjectForIUnknown(p); }
        finally { Marshal.Release(p); }
    }

    private WasapiStream(IAudioClient3 client, string id, int channels, int period, bool render)
    {
        Client = client;
        DeviceId = id;
        Channels = channels;
        PeriodFrames = period;
        _com.Add(client);
        Check("SetEventHandle", client.SetEventHandle(Ready.SafeWaitHandle.DangerousGetHandle()));
        Check("GetBufferSize", client.GetBufferSize(out var frames));
        BufferFrames = (int)frames;
        if (render)
        {
            Render = Service<IRenderClient>();
            Clock = Service<IAudioClock>();
            Check("GetFrequency", Clock.GetFrequency(out var f));
            ClockFrequency = Math.Max(1, f);
        }
        else Capture = Service<ICaptureClient>();
    }

    private T Service<T>() where T : class
    {
        Check("GetService", Client.GetService(typeof(T).GUID, out var o));
        _com.Add(o);
        return (T)o;
    }

    public static void Check(string what, int hr) { if (hr < 0) throw new AudioDeviceException(what, hr); }

    /// <param name="deviceId">Null or empty follows the Windows default device.</param>
    /// <param name="periodFrames">Wanted period at 48 kHz; the driver may only allow 480.</param>
    /// <param name="raw">Capture only: skip the noise suppression meant for calls, it damages singing.</param>
    public static WasapiStream Open(string? deviceId, bool render, int periodFrames, bool raw)
    {
        var devices = NewEnumerator();
        try
        {
            IDevice device;
            if (string.IsNullOrEmpty(deviceId)) Check("GetDefaultAudioEndpoint", devices.GetDefaultAudioEndpoint(render ? 0 : 1, render ? 1 : 0, out device));
            else Check("GetDevice", devices.GetDevice(deviceId, out device));
            try
            {
                Check("GetId", device.GetId(out var id));
                Exception? last = null;
                foreach (var useRaw in raw ? (bool[])[true, false] : [false])
                    foreach (var fast in periodFrames < 480 ? (bool[])[true, false] : [false])
                    {
                        try { return OpenClient(device, id, render, periodFrames, useRaw, fast); }
                        catch (AudioDeviceException e) { last = e; }
                    }
                throw last!;
            }
            finally { Marshal.ReleaseComObject(device); }
        }
        finally { Marshal.ReleaseComObject(devices); }
    }

    private static WasapiStream OpenClient(IDevice device, string id, bool render, int period, bool raw, bool fast)
    {
        Check("Activate", device.Activate(ClientId, 0x17, 0, out var o));
        var client = (IAudioClient3)o;
        nint own = 0, mix = 0;
        try
        {
            var props = new ClientProperties { Size = Marshal.SizeOf<ClientProperties>(), Category = render ? 11 : 0, Options = raw ? 1 : 0 };
            var hr = client.SetClientProperties(props);
            if (raw) Check("SetClientProperties", hr);

            if (fast)
            {
                Check("GetMixFormat", client.GetMixFormat(out mix));
                var f = Marshal.PtrToStructure<WaveFormat>(mix);
                if (f.Rate != 48000 || !f.IsFloat || f.Channels < 1) throw new AudioDeviceException("Low latency format", -1);
                Check("GetSharedModeEnginePeriod", client.GetSharedModeEnginePeriod(mix, out _, out var step, out var shortest, out var longest));
                var frames = (uint)Math.Clamp((period + step - 1) / Math.Max(1, step) * step, shortest, longest);
                Check("InitializeSharedAudioStream", client.InitializeSharedAudioStream(EventCallback, frames, mix, 0));
                return new WasapiStream(client, id, f.Channels, (int)frames, render) { Raw = raw, Fast = true };
            }

            var format = WaveFormat.Float(48000, 2);
            own = Marshal.AllocCoTaskMem(Marshal.SizeOf<WaveFormat>());
            Marshal.StructureToPtr(format, own, false);
            Check("GetDevicePeriod", client.GetDevicePeriod(out var normal, out _));
            Check("Initialize", client.Initialize(0, EventCallback | AutoConvert | GoodConverter, !render ? 400_000 : period >= 480 ? 600_000 : 200_000, 0, own, 0));
            return new WasapiStream(client, id, 2, (int)(normal * 48000 / 10_000_000), render) { Raw = raw };
        }
        catch
        {
            Marshal.ReleaseComObject(client);
            throw;
        }
        finally
        {
            if (own != 0) Marshal.FreeCoTaskMem(own);
            if (mix != 0) Marshal.FreeCoTaskMem(mix);
        }
    }

    public void Dispose()
    {
        try { Client.Stop(); } catch (InvalidComObjectException) { }
        for (var i = _com.Count - 1; i >= 0; i--) Marshal.ReleaseComObject(_com[i]);
        _com.Clear();
        Ready.Dispose();
    }
}

/// <summary>Tells Windows that this thread carries sound and must run on time.</summary>
internal readonly struct ProAudioThread : IDisposable
{
    [DllImport("avrt.dll", CharSet = CharSet.Unicode)] private static extern nint AvSetMmThreadCharacteristicsW(string task, ref uint index);
    [DllImport("avrt.dll")] private static extern bool AvRevertMmThreadCharacteristics(nint handle);
    private readonly nint _handle;

    public ProAudioThread(string task) { uint i = 0; _handle = AvSetMmThreadCharacteristicsW(task, ref i); }
    public void Dispose() { if (_handle != 0) AvRevertMmThreadCharacteristics(_handle); }
}

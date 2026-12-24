using System.Drawing;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Forms;

namespace KaraokeX.App;

/// <summary>One monitor, television or projector of this PC. The id stays the same when the cables stay the same.</summary>
internal sealed record MonitorInfo(string Id, string Name, Rectangle Bounds, bool Primary);

internal static unsafe class Monitors
{
    [DllImport("user32.dll")] private static extern int GetDisplayConfigBufferSizes(uint flags, out uint paths, out uint modes);
    [DllImport("user32.dll")] private static extern int QueryDisplayConfig(uint flags, ref uint paths, byte* path, ref uint modes, byte* mode, nint topology);
    [DllImport("user32.dll")] private static extern int DisplayConfigGetDeviceInfo(byte* request);

    private const uint OnlyActive = 2;
    private const int PathSize = 72, ModeSize = 64, SourceName = 1, TargetName = 2;

    public static List<MonitorInfo> All()
    {
        var names = Names();
        var list = new List<MonitorInfo>();
        foreach (var s in Screen.AllScreens)
        {
            var (name, path) = names.GetValueOrDefault(s.DeviceName);
            var id = "m" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(path is { Length: > 0 } ? path : s.DeviceName)))[..10];
            if (list.Exists(m => m.Id == id)) id += list.Count;
            list.Add(new MonitorInfo(id, name ?? "", s.Bounds, s.Primary));
        }
        return list;
    }

    /// <summary>What the monitors call themselves ("LG TV") and where they are plugged in, by their Windows name.</summary>
    private static Dictionary<string, (string Name, string Path)> Names()
    {
        var found = new Dictionary<string, (string, string)>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (GetDisplayConfigBufferSizes(OnlyActive, out var paths, out var modes) != 0) return found;
            var path = new byte[Math.Max(1, paths) * PathSize];
            var mode = new byte[Math.Max(1, modes) * ModeSize];
            fixed (byte* p = path) fixed (byte* m = mode)
            {
                if (QueryDisplayConfig(OnlyActive, ref paths, p, ref modes, m, 0) != 0) return found;
                for (var i = 0; i < paths; i++)
                {
                    // a path is a source (adapter 8 bytes, number 4, …) and a target (the same, 20 bytes later)
                    var one = p + i * PathSize;
                    var source = Ask(SourceName, 84, one, *(uint*)(one + 8));
                    var target = Ask(TargetName, 420, one + 20, *(uint*)(one + 28));
                    if (source is null || target is null) continue;
                    found.TryAdd(Text(source, 20, 32), (Text(target, 36, 64), Text(target, 164, 128)));
                }
            }
        }
        catch (Exception e) when (e is EntryPointNotFoundException or DllNotFoundException) { Log.Write("monitor names: " + e.Message); }
        return found;
    }

    private static byte[]? Ask(int type, int size, byte* adapter, uint number)
    {
        var b = new byte[size];
        fixed (byte* r = b)
        {
            *(int*)r = type;
            *(int*)(r + 4) = size;
            *(long*)(r + 8) = *(long*)adapter;
            *(uint*)(r + 16) = number;
            return DisplayConfigGetDeviceInfo(r) == 0 ? b : null;
        }
    }

    private static string Text(byte[] b, int at, int length)
    {
        var s = Encoding.Unicode.GetString(b, at, length * 2);
        var end = s.IndexOf('\0');
        return (end < 0 ? s : s[..end]).Trim();
    }
}

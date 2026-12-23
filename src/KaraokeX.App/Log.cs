using System.Text;

namespace KaraokeX.App;

/// <summary>A small log file for finding faults. Holds no personal data; starts again when it reaches 1 MB.</summary>
internal static class Log
{
    private static readonly Lock Gate = new();
    private static string? _path;

    public static void Open(string folder)
    {
        try { Directory.CreateDirectory(folder); _path = Path.Combine(folder, "app.log"); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _path = null; }
    }

    public static void Write(string text)
    {
        if (_path is null) return;
        try
        {
            lock (Gate)
            {
                var f = new FileInfo(_path);
                if (f.Exists && f.Length > 1 << 20) File.Move(_path, _path + ".old", true);
                File.AppendAllText(_path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {text}{Environment.NewLine}", Encoding.UTF8);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    public static void Error(string where, Exception e) => Write($"ERROR {where}: {e.GetType().Name}: {e.Message}{Environment.NewLine}{e.StackTrace}");
}

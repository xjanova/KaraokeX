namespace KaraokeX.Core.Library;

/// <summary>Writes a file so that a power cut leaves either the old content or the new one, never half of it.</summary>
public static class SafeFile
{
    private static readonly Lock Gate = new();

    public static void Write(string path, ReadOnlySpan<byte> data)
    {
        lock (Gate)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var tmp = path + ".tmp";
            using (var f = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                f.Write(data);
                f.Flush(true);
            }
            if (File.Exists(path)) File.Replace(tmp, path, path + ".bak", true);
            else File.Move(tmp, path);
        }
    }

    /// <summary>Reads the file, or its backup when the file is missing or <paramref name="parse"/> rejects it.</summary>
    public static T? Read<T>(string path, Func<byte[], T?> parse) where T : class
    {
        foreach (var p in (string[])[path, path + ".bak"])
        {
            try
            {
                if (File.Exists(p) && parse(File.ReadAllBytes(p)) is { } value) return value;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or FormatException) { }
        }
        return null;
    }
}

using System.IO.Compression;
using KaraokeX.Core.Formats;

namespace KaraokeX.Core.Library;

/// <summary>Copies songs the user chose, single files or zip archives, into the program's own song folder.</summary>
public sealed class SongImport(string target, Action<int, int> progress, CancellationToken stop)
{
    private const int LargestFile = 16 << 20;

    public int Added { get; private set; }
    public int Already { get; private set; }
    public int Broken { get; private set; }
    /// <summary>Files of a kind that holds no songs, or words without their music.</summary>
    public int Other { get; private set; }
    private int _done, _all;

    public static bool IsArchive(string file) => Path.GetExtension(file).Equals(".zip", StringComparison.OrdinalIgnoreCase);

    /// <exception cref="IOException">The disk is full or gone; what was copied before stays.</exception>
    public void Run(IReadOnlyCollection<string> files)
    {
        Directory.CreateDirectory(target);
        var loose = new Dictionary<string, Func<byte[]>>(StringComparer.OrdinalIgnoreCase);
        void Take(string f) => loose[f] = () => new FileInfo(f).Length <= LargestFile ? File.ReadAllBytes(f) : throw new InvalidDataException("Too large.");
        foreach (var f in files.Where(f => !IsArchive(f)))
        {
            if (!SongFiles.IsPart(f)) { Other++; continue; }
            Take(f);
            if (SongData.IsMidiName(f)) foreach (var part in SongFiles.WithWords(f).Split(SongData.Join)) Take(part);
        }
        Import(loose, target);

        foreach (var f in files.Where(IsArchive))
        {
            if (stop.IsCancellationRequested) return;
            try
            {
                using var zip = new ZipArchive(File.OpenRead(f), ZipArchiveMode.Read, false, SongData.Thai);
                var parts = new Dictionary<string, Func<byte[]>>(StringComparer.OrdinalIgnoreCase);
                foreach (var e in zip.Entries)
                    if (SongFiles.IsPart(e.Name)) parts[e.FullName.Replace('/', '\\')] = () => Unzip(e); else if (e.Name.Length > 0) Other++;
                Import(parts, Path.Combine(target, Safe(Path.GetFileNameWithoutExtension(f))));
            }
            catch (InvalidDataException) { Broken++; }
        }
    }

    /// <summary>The size in the archive's list may be a lie, so the limit is applied to what really comes out.</summary>
    private static byte[] Unzip(ZipArchiveEntry e)
    {
        using var from = e.Open();
        using var to = new MemoryStream();
        var buffer = new byte[1 << 16];
        for (int n; (n = from.Read(buffer)) > 0;)
        {
            to.Write(buffer, 0, n);
            if (to.Length > LargestFile) throw new InvalidDataException("Too large.");
        }
        return to.ToArray();
    }

    private void Import(Dictionary<string, Func<byte[]>> parts, string folder)
    {
        var songs = SongFiles.Group(parts.Keys);
        _all += songs.Count;
        var used = songs.SelectMany(s => s.Split(SongData.Join)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Other += parts.Keys.Count(k => !used.Contains(k));
        foreach (var song in songs)
        {
            if (stop.IsCancellationRequested) return;
            var names = song.Split(SongData.Join);
            try
            {
                byte[][] bytes = [.. names.Select(n => parts[n]())];
                var data = SongData.Read(names[0], [.. bytes.Select(b => (byte[])b.Clone())]);
                if (MidiSong.Parse(data.Midi).Duration <= 0) throw new InvalidDataException("No notes.");
                if (Store(folder, Safe(Path.GetFileNameWithoutExtension(names[0])), [.. names.Select(Path.GetExtension)!], bytes)) Added++; else Already++;
            }
            catch (InvalidDataException) { Broken++; }
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException or UnauthorizedAccessException && !Directory.Exists(folder)) { Broken++; }
            if (++_done % 20 == 0 || _done == _all) progress(_done, _all);
        }
    }

    /// <returns>False when the very same song is already there.</returns>
    private static bool Store(string folder, string name, string[] kinds, byte[][] bytes)
    {
        Directory.CreateDirectory(folder);
        for (var n = 1; ; n++)
        {
            string[] paths = [.. kinds.Select(k => Path.Combine(folder, (n == 1 ? name : $"{name} ({n})") + k))];
            if (paths.Any(File.Exists))
            {
                if (Enumerable.Range(0, paths.Length).All(i => new FileInfo(paths[i]) is { Exists: true } f && f.Length == bytes[i].Length && File.ReadAllBytes(paths[i]).AsSpan().SequenceEqual(bytes[i]))) return false;
                if (n < 1000) continue;
                throw new InvalidDataException("Too many songs with one name.");
            }
            for (var i = 0; i < paths.Length; i++)
            {
                File.WriteAllBytes(paths[i] + ".part", bytes[i]);
                File.Move(paths[i] + ".part", paths[i]);
            }
            return true;
        }
    }

    /// <summary>A file name from an archive may contain anything, even a way out of the folder.</summary>
    private static string Safe(string name)
    {
        var bad = Path.GetInvalidFileNameChars();
        var clean = string.Concat(name.Select(c => bad.Contains(c) || c == SongData.Join ? '_' : c)).Trim(' ', '.');
        if (clean.Length > 90) clean = clean[..90].TrimEnd(' ', '.');
        return clean.Length == 0 || clean.ToUpperInvariant() is "CON" or "PRN" or "AUX" or "NUL" || clean.Length == 4 && clean[..3].ToUpperInvariant() is "COM" or "LPT" ? "_" + clean : clean;
    }
}

using System.Text;

namespace KaraokeX.Core.Library;

/// <summary>Turns Thai and English text into a plain form for searching.</summary>
public static class ThaiText
{
    /// <summary>Lower case, no spaces or punctuation, and one spelling for characters that can be typed two ways.</summary>
    public static string Normalize(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var raw in s)
        {
            var c = raw;
            if (c is '\u200B' or '\u200C' or '\u200D' or '\uFEFF' or '\u0E3A' or '\u0E4E') continue;
            if (c < 128)
            {
                if (char.IsAsciiLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
                continue;
            }
            // sara e typed twice looks exactly like sara ae
            if (c == '\u0E40' && sb.Length > 0 && sb[^1] == '\u0E40') { sb[^1] = '\u0E41'; continue; }
            // nikhahit + sara aa looks exactly like sara am (a tone mark may sit between them)
            if (c == '\u0E32' && sb.Length > 0)
            {
                if (sb[^1] == '\u0E4D') { sb[^1] = '\u0E33'; continue; }
                if (sb.Length > 1 && IsTone(sb[^1]) && sb[^2] == '\u0E4D')
                {
                    sb[^2] = sb[^1]; sb[^1] = '\u0E33'; continue;
                }
            }
            if (char.IsLetterOrDigit(c) || c is >= '\u0E31' and <= '\u0E4E') sb.Append(char.ToLowerInvariant(c));
        }
        return sb.ToString();
    }

    /// <summary>Also drops tone marks and the silent mark, so "รักน่ะ" still finds "รักนะ".</summary>
    public static string Loose(string normalized)
    {
        var hit = false;
        foreach (var c in normalized) if (IsTone(c) || c is '\u0E4C' or '\u0E47') { hit = true; break; }
        if (!hit) return normalized;
        var sb = new StringBuilder(normalized.Length);
        foreach (var c in normalized) if (!IsTone(c) && c is not ('\u0E4C' or '\u0E47')) sb.Append(c);
        return sb.ToString();
    }

    private static bool IsTone(char c) => c is >= '\u0E48' and <= '\u0E4B';

    /// <summary>Characters that sit above, below or behind the previous one and never stand alone.</summary>
    public static bool IsCombining(char c) => c is '\u0E31' or (>= '\u0E34' and <= '\u0E3A') or (>= '\u0E47' and <= '\u0E4E');

    private static readonly string[] VersionWords = ["cover", "live", "ver", "version", "remix", "คาราโอเกะ", "แสดงสด", "เวอร์ชั่น", "เวอร์ชัน"];

    /// <summary>The title without version notes, so that all recordings of one song share a key.</summary>
    public static string SongKey(string title, string artist)
    {
        var cut = title.AsSpan();
        var p = cut.IndexOfAny('(', '[');
        if (p > 0) cut = cut[..p];
        var t = Normalize(cut.ToString());
        while (t.Length > 3 && char.IsAsciiDigit(t[^1])) t = t[..^1];
        if (t.Length > 3 && t[^1] == 'v') t = t[..^1];
        foreach (var w in VersionWords)
            if (t.Length > w.Length + 2 && t.EndsWith(w, StringComparison.Ordinal)) t = t[..^w.Length];
        return Loose(t) + "|" + Loose(Normalize(artist));
    }
}

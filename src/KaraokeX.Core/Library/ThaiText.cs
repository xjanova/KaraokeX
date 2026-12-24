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

    // the same keys on the US and on the Thai (Kedmanee) keyboard, without and with shift
    private const string Latin = "`1234567890-=qwertyuiop[]\\asdfghjkl;'zxcvbnm,./" + "~!@#$%^&*()_+QWERTYUIOP{}|ASDFGHJKL:\"ZXCVBNM<>?";
    private const string Thai =
        "_\u0E45/-\u0E20\u0E16\u0E38\u0E36\u0E04\u0E15\u0E08\u0E02\u0E0A" +
        "\u0E46\u0E44\u0E33\u0E1E\u0E30\u0E31\u0E35\u0E23\u0E19\u0E22\u0E1A\u0E25\u0E03" +
        "\u0E1F\u0E2B\u0E01\u0E14\u0E40\u0E49\u0E48\u0E32\u0E2A\u0E27\u0E07" +
        "\u0E1C\u0E1B\u0E41\u0E2D\u0E34\u0E37\u0E17\u0E21\u0E43\u0E1D" +
        "%+\u0E51\u0E52\u0E53\u0E54\u0E39\u0E3F\u0E55\u0E56\u0E57\u0E58\u0E59" +
        "\u0E50\"\u0E0E\u0E11\u0E18\u0E4D\u0E4A\u0E13\u0E2F\u0E0D\u0E10,\u0E05" +
        "\u0E24\u0E06\u0E0F\u0E42\u0E0C\u0E47\u0E4B\u0E29\u0E28\u0E0B." +
        "()\u0E09\u0E2E\u0E3A\u0E4C?\u0E12\u0E2C\u0E26";

    /// <summary>What the same keys would have written with the keyboard switched to the other language: "8bf57'" is "คิดถึง".</summary>
    public static string OtherKeyboard(string typed)
    {
        var (from, to) = typed.Any(c => c is >= '\u0E01' and <= '\u0E5B') ? (Thai, Latin) : (Latin, Thai);
        return string.Concat(typed.Select(c => from.IndexOf(c) is >= 0 and var i ? to[i] : c));
    }

    /// <summary>One letter for all that sound alike and are easily confused in writing.</summary>
    public static char Sound(char c) => c switch
    {
        '\u0E28' or '\u0E29' => '\u0E2A', '\u0E13' => '\u0E19', '\u0E18' or '\u0E11' or '\u0E12' => '\u0E17', '\u0E10' => '\u0E16', '\u0E0F' => '\u0E15', '\u0E0E' => '\u0E14',
        '\u0E0D' => '\u0E22', '\u0E2C' => '\u0E25', '\u0E06' or '\u0E05' => '\u0E04', '\u0E03' => '\u0E02', '\u0E43' => '\u0E44', '\u0E20' => '\u0E1E', '\u0E0C' => '\u0E0A', _ => c,
    };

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
